namespace Aevor.Server

open Aevor.Contracts
open Aevor.Session

/// HTTP request and response bodies, encoded with Aevor.Session.Codec
/// (DF-AEVOR-2026-0010). Secrets travel only in bodies and the Authorization
/// header, never in a URL (AV-063, AV-154).
module Wire =
    /// `DisplayName` is the creating GM's name for their seat; omitted or
    /// null, the seat keeps the label "Game master" (AV-001, WI-0061).
    /// `Rules` is the revision the GM chose; omitted or null, the server
    /// resolves its default and records the result in the room
    /// (DF-AEVOR-2026-0014).
    type CreateRoom =
        { Name: string
          Rules: PackageRevision option
          DisplayName: string option }

    /// Reads the body of a create-room request. The codec requires every
    /// record field, so each optional property is read when present: a body
    /// that names its revision (every client before DF-AEVOR-2026-0014) and a
    /// body without `DisplayName` (before WI-0061) both decode as before.
    let decodeCreateRoom (text: string) : Result<CreateRoom, string> =
        try
            use document = System.Text.Json.JsonDocument.Parse text
            let root = document.RootElement

            let optional (name: string) (read: string -> Result<'T, string>) : Result<'T option, string> =
                match root.TryGetProperty name with
                | true, v when v.ValueKind <> System.Text.Json.JsonValueKind.Null -> read (v.GetRawText()) |> Result.map Some
                | _ -> Ok None

            if root.ValueKind <> System.Text.Json.JsonValueKind.Object then
                Error "The document does not match CreateRoom at $."
            else
                match optional "Name" Codec.decode<string>, optional "Rules" Codec.decode<PackageRevision>, optional "DisplayName" Codec.decode<string> with
                | Ok(Some name), Ok rules, Ok display -> Ok { Name = name; Rules = rules; DisplayName = display }
                | Ok None, _, _ -> Error "The document does not match CreateRoom at $.Name."
                | Error problem, _, _
                | _, Error problem, _
                | _, _, Error problem -> Error problem
        with :? System.Text.Json.JsonException as ex ->
            Error $"The document does not match CreateRoom at {ex.Path}."

    /// A starter revision a game master may choose when creating a room.
    type StarterChoice = { Revision: PackageRevision; Label: string }

    /// What the create page offers: the revisions this host can serve and the
    /// configured default (None if it cannot be validated). A game master who
    /// picks none sends no revision and gets the default (decision 14).
    type StarterRevisions =
        { Default: PackageRevision option
          Revisions: StarterChoice list }

    type RoomCreated =
        { Room: RoomId
          Seat: SeatId
          Credential: string
          InviteId: InviteId
          Invite: string
          Outcome: CommandOutcome }

    /// The room started from a campaign handoff (DF-AEVOR-2026-0017). A retry
    /// returns the same room with a new credential and invitation.
    type RoomFromHandoff =
        { Room: RoomId
          Seat: SeatId
          Credential: string
          InviteId: InviteId
          Invite: string
          Handoff: HandoffId
          Campaign: CampaignId
          Retried: bool }

    type Join =
        { CommandId: CommandId
          Invite: string
          DisplayName: string }

    /// `Credential` is present only for the call that created the seat: a
    /// retried join returns the outcome, and the credential exists only as a
    /// hash by then.
    type Joined =
        { Room: RoomId
          Seat: SeatId option
          Credential: string option
          Outcome: CommandOutcome }

    type Submit =
        { CommandId: CommandId
          BasedOn: Sequence
          Command: RoomCommand }

    type InviteIssued = { InviteId: InviteId; Invite: string }

    type RecoveryIssued =
        { Seat: SeatId
          Code: string option
          Outcome: CommandOutcome }

    type Recover = { Code: string }

    type Recovered =
        { Room: RoomId
          Seat: SeatId
          Credential: string }

    /// The tables the presented credentials can resume, optionally narrowed by
    /// a name search; ended (archived) tables are listed with their state.
    type Resumable =
        { Credentials: string list
          Query: string option }

    /// A GM hands the room to another seat (AV-081). The former owner stays
    /// at the table as an ordinary seat, or as a co-GM when asked.
    type Transfer = { To: SeatId; KeepAsCoGm: bool }

    type Transferred = { From: SeatId; To: SeatId; Outcomes: CommandOutcome list }

    /// A seat's authorized export of a room (AV-081): its own projection of
    /// the whole history, never wider than what the seat could already read.
    type CampaignExport =
        { Version: int
          Exported: System.DateTimeOffset
          Status: RoomStatus
          Events: ProjectedEvent list }

    type RecoveryFileRequest = { Passphrase: string }
    type RecoveryFile = { File: string }
    type ImportRecoveryFile = { File: string; Passphrase: string }

    /// A room recreated from a recovery file: a fresh GM credential and a
    /// fresh invitation; players return through GM-authorized recovery.
    type RoomRecovered =
        { Room: RoomId
          SourceRoom: string
          Seat: SeatId
          Credential: string
          InviteId: InviteId
          Invite: string }

    /// A fork of this room at a sequence, with the experimental change it
    /// tries (AV-149).
    type Fork =
        { At: Sequence
          Change: string
          /// A later revision of the same package to try in the fork. The
          /// existing migration checks run first; a refusal creates nothing.
          Rules: PackageRevision option }

    type RoomForked =
        { Room: RoomId
          Parent: RoomId
          Boundary: Sequence
          Seat: SeatId
          Credential: string
          InviteId: InviteId
          Invite: string }

    /// A room's place in its family, for exports and analysis (AV-150).
    type LineageView =
        { Room: RoomId
          Parent: RoomId option
          Boundary: Sequence option
          Change: string option
          /// Events this room stores itself; shared history is counted once,
          /// in the parent.
          OwnEvents: int64 }

    /// What deleting the room removes (AV-065), shown before execution and
    /// sent back unchanged to confirm.
    type DeletionScope =
        { Counts: Map<string, int64>
          Notes: string list }

    type ConfirmDeletion = { Counts: Map<string, int64> }

    /// The versions this server speaks (AV-080). A client sends its wire
    /// version in the `X-Aevor-Wire` header; another version is refused with
    /// 426 and `AEVOR.CLIENT.INCOMPATIBLE`, never misread.
    [<Literal>]
    let WireVersion = 1

    [<Literal>]
    let WireHeader = "X-Aevor-Wire"

    type Versions =
        { Wire: int
          EventSchema: int
          Snapshot: int
          RecoveryFile: int
          /// "mock" when the host is the mock table (WI-0210); absent otherwise.
          Mock: string option }

    /// The room's pinned rules package as this seat may read it (AV-008,
    /// WI-0060). `Complete` is true for a game master, who reads all of it;
    /// for other seats GM-held decks and cards not yet shown are left out.
    type RoomRules = { Package: RulesPackage; Complete: bool }

    /// An operational fault: the code only, never the cause (AV-157).
    type Problem = { Code: string; Message: string }
