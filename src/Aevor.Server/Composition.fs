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

/// Everything the HTTP layer needs, composed once at startup.
type SessionHost =
    { Pipeline: Pipeline.Dependencies
      Recovery: RecoveryPort option
      Monitor: Monitor
      Access: AccessStore
      Limits: Limits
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
          Monitor = Monitor()
          Access = access
          Limits = limits
          NewId = newId }

    let production store checkpoints access aegis =
        host store checkpoints access Decider.decide (context (fun () -> DateTimeOffset.UtcNow)) aegis

/// The recovery-file port over PostgreSQL (AV-130).
[<RequireQualifiedAccess>]
module Recovery =
    let port (source: Npgsql.NpgsqlDataSource) (available: PackageRevision -> bool) : RecoveryPort =
        { Export = fun room passphrase -> Aevor.Persistence.RecoveryFile.export source room passphrase
          Import =
            fun room passphrase file -> Aevor.Persistence.RecoveryFile.import source available room passphrase file }
