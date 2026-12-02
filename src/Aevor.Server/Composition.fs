namespace Aevor.Server

open System
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Session

/// Input bounds (AV-062).
type Limits =
    { DisplayName: int
      RoomName: int
      SeatsPerRoom: int
      RequestBytes: int64
      /// Recovery files carry a whole room's history.
      RecoveryFileBytes: int64
      PageSize: int }

/// Portable recovery files (AV-130); PostgreSQL deployments only.
type RecoveryPort =
    { Export: RoomId -> string -> Async<Result<string, string>>
      /// Imports a file as the given new room.
      Import: RoomId -> string -> string -> Async<Result<RoomId, string>> }

/// Forks and the privileged purge (AV-065, AV-149, AV-150); PostgreSQL only.
type RoomFamilyPort =
    { Lineage: RoomId -> Async<Aevor.Persistence.Lineage option>
      /// The root room and every descendant, as of now (DF-AEVOR-2026-0019 item 5).
      Members: RoomId -> Async<Aevor.Persistence.FamilyMember list>
      Fork: Aevor.Persistence.Lineage -> string -> Aevor.Table.TableState -> Async<unit>
      Scope: RoomId -> Async<Map<string, int64>>
      /// None when no purge connection is configured.
      Purge: (RoomId -> SeatId -> Async<Result<Map<string, int64>, string>>) option }

/// The designated reviewer of research free text (DF-AEVOR-2026-0019 item 3):
/// the name the participant statement gives, and the bearer token the review
/// endpoints need. The reviewer is never a seat.
type ReviewerConfig = { Name: string; Token: string }

/// What the export custodian has recorded about where exports are kept
/// (DF-AEVOR-2026-0019 item 8). Real participant export stays off until the
/// storage destination, the backup lifecycle and the register file are all
/// recorded; `Token` is the custodian's bearer token for the register.
type CustodyConfig =
    { Destination: string option
      BackupLifecycle: string option
      RegisterPath: string option
      Token: string option }

/// Everything the HTTP layer needs, composed once at startup.
type SessionHost =
    { Pipeline: Pipeline.Dependencies
      Recovery: RecoveryPort option
      Family: RoomFamilyPort option
      /// The rules revisions this host can play (forks and imports check it).
      Available: PackageRevision -> bool
      /// The packages themselves, as the decider reads them: what a room's
      /// seats are served at GET /api/rooms/{room}/rules (AV-008, WI-0060).
      Packages: PackageRevision -> RulesPackage option
      Monitor: Monitor
      Access: AccessStore
      Limits: Limits
      /// Secret salt for research-export pseudonyms (AV-069), from
      /// `Aevor:Research:ExportSalt`. None until a deployment sets one: the
      /// export is refused rather than hashed with a value anyone could guess.
      ResearchSalt: string option
      /// Set only by the mock table (`Aevor:Mock`, WI-0210): the host says so
      /// at GET /api/version, and the page shows a mock-environment banner.
      Mock: string option
      /// The operator's bearer token for /api/metrics, from
      /// `Aevor:Operations:MetricsToken`. None leaves the endpoint off (404).
      MetricsToken: string option
      /// The designated reviewer, from `Aevor:Research:Reviewer` and
      /// `Aevor:Research:ReviewerToken`. None: no passage can be reviewed, so no
      /// free text can leave in an export.
      Reviewer: ReviewerConfig option
      /// Where the custodian keeps exports and for how long backups last; None
      /// until recorded, which keeps real export disabled.
      Custody: CustodyConfig option
      /// The host-only key of the operational correlation id, from
      /// `Aevor:Operations:CorrelationKey`. None: no room correlation is recorded.
      CorrelationKey: CorrelationKey option
      /// Where faults are recorded when the host runs on PostgreSQL. None for
      /// local practice, where nothing is stored.
      FaultLog: FaultWriter option
      NewId: unit -> string }

[<RequireQualifiedAccess>]
module Composition =
    let limits =
        { DisplayName = 40
          RoomName = 120
          SeatsPerRoom = 16
          RequestBytes = 64L * 1024L
          RecoveryFileBytes = 16L * 1024L * 1024L
          PageSize = 200 }

    /// Limits are data (AV-082): `Aevor:Limits:<Name>` overrides a default,
    /// so a deployment tunes them from measured capacity without a release.
    let limitsFrom (setting: string -> string) : Limits =
        let number (name: string) (fallback: int64) =
            match Int64.TryParse(setting $"Aevor:Limits:{name}") with
            | true, value when value > 0L -> value
            | _ -> fallback

        { DisplayName = int (number "DisplayName" (int64 limits.DisplayName))
          RoomName = int (number "RoomName" (int64 limits.RoomName))
          SeatsPerRoom = int (number "SeatsPerRoom" (int64 limits.SeatsPerRoom))
          RequestBytes = number "RequestBytes" limits.RequestBytes
          RecoveryFileBytes = number "RecoveryFileBytes" limits.RecoveryFileBytes
          PageSize = int (number "PageSize" (int64 limits.PageSize)) }

    let newId () = Guid.NewGuid().ToString "N"

    /// Production decisions: the table domain, server time, ids and
    /// cryptographic randomness (AV-077).
    let context (now: unit -> DateTimeOffset) () : DecisionContext =
        { Now = now ()
          Random = HostRandom.cryptographic
          NewId = newId
          DiceLimits = DiceRules.defaultLimits }

    let host
        (store: EventStore)
        (checkpoints: CheckpointStore)
        (access: AccessStore)
        (decide: Pipeline.Decide)
        (context: unit -> DecisionContext)
        (aegis: Aegis.AegisConfig)
        : SessionHost =
        { Pipeline =
            { Store = store
              Checkpoints = checkpoints
              Credentials = Access.check access
              // Pilot delivery is polling (DF-AEVOR-2026-0003): the cursor
              // is the notification, so there is nothing to push.
              Notify = fun _ _ -> async { return () }
              Context = context
              Decide = decide
              Gate = RoomGate()
              Aegis = aegis
              MaxConflictRetries = 3
              CheckpointEvery = 100L }
          Recovery = None
          Family = None
          Available = Aevor.Rules.Presets.find >> Option.isSome
          Packages = Aevor.Rules.Presets.find
          Monitor = Monitor()
          Access = access
          Limits = limits
          ResearchSalt = None
          Mock = None
          MetricsToken = None
          Reviewer = None
          Custody = None
          CorrelationKey = None
          FaultLog = None
          NewId = newId }

    /// A research salt is usable only when it is long enough not to be guessed.
    let researchSaltFrom (value: string) : string option =
        if String.IsNullOrWhiteSpace value || value.Trim().Length < 16 then
            None
        else
            Some(value.Trim())

    /// The shortest metrics token the host accepts (Settings refuses less).
    [<Literal>]
    let MinimumMetricsTokenLength = 32

    /// A metrics token is usable only when it is long enough not to be guessed.
    let metricsTokenFrom (value: string) : string option =
        if String.IsNullOrWhiteSpace value || value.Trim().Length < MinimumMetricsTokenLength then
            None
        else
            Some(value.Trim())

    /// A reviewer needs a name and a token long enough not to be guessed.
    let reviewerFrom (name: string) (token: string) : ReviewerConfig option =
        if String.IsNullOrWhiteSpace name || (metricsTokenFrom token).IsNone then
            None
        else
            Some { Name = name.Trim(); Token = token.Trim() }

    /// The custodian's recorded details; None when nothing was recorded.
    let custodyFrom (destination: string) (lifecycle: string) (registerPath: string) (token: string) : CustodyConfig option =
        let some (v: string) = if String.IsNullOrWhiteSpace v then None else Some(v.Trim())

        match some destination, some lifecycle, some registerPath, metricsTokenFrom token with
        | None, None, None, None -> None
        | d, l, r, t -> Some { Destination = d; BackupLifecycle = l; RegisterPath = r; Token = t }

    /// What is still unrecorded before real export may run, named by setting.
    let custodyMissing (custody: CustodyConfig option) : string list =
        let c = custody |> Option.defaultValue { Destination = None; BackupLifecycle = None; RegisterPath = None; Token = None }

        [ if c.Destination.IsNone then "Aevor:Research:ExportDestination"
          if c.BackupLifecycle.IsNone then "Aevor:Research:BackupLifecycle"
          if c.RegisterPath.IsNone then "Aevor:Research:RegisterPath" ]

    let production store checkpoints access aegis =
        host store checkpoints access Decider.decide (context (fun () -> DateTimeOffset.UtcNow)) aegis

/// The operational correlation id of a room under the host's key, or None.
[<RequireQualifiedAccess>]
module Correlation =
    let ofRoom (key: CorrelationKey option) (RoomId room) : string option =
        key |> Option.map (fun k -> OperationalCorrelation.ofRoom k room)

/// The room-family port over PostgreSQL.
[<RequireQualifiedAccess>]
module Family =
    let port (source: Npgsql.NpgsqlDataSource) (purger: Npgsql.NpgsqlDataSource option) (correlate: RoomId -> string option) : RoomFamilyPort =
        { Lineage = Aevor.Persistence.Lineage.ofRoom source
          Members = Aevor.Persistence.Lineage.family source
          Fork = Aevor.Persistence.Lineage.create source
          Scope = Aevor.Persistence.Purge.scope source correlate
          Purge = purger |> Option.map (fun p -> Aevor.Persistence.Purge.run p correlate) }

/// The recovery-file port over PostgreSQL (AV-130).
[<RequireQualifiedAccess>]
module Recovery =
    let port (source: Npgsql.NpgsqlDataSource) (available: PackageRevision -> bool) : RecoveryPort =
        { Export = fun room passphrase -> Aevor.Persistence.RecoveryFile.export source room passphrase
          Import =
            fun room passphrase file -> Aevor.Persistence.RecoveryFile.import source available room passphrase file }
