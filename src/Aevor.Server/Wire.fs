namespace Aevor.Server

open Aevor.Contracts
open Aevor.Session

/// HTTP request and response bodies, encoded with Aevor.Session.Codec
/// (DF-AEVOR-2026-0010). Secrets travel only in bodies and the Authorization
/// header, never in a URL (AV-063, AV-154).
module Wire =
    type CreateRoom = { Name: string; Rules: PackageRevision }

    type RoomCreated =
        { Room: RoomId
          Seat: SeatId
          Credential: string
          InviteId: InviteId
          Invite: string
          Outcome: CommandOutcome }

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

    type Resumable = { Credentials: string list }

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
          RecoveryFile: int }

    /// An operational fault: the code only, never the cause (AV-157).
    type Problem = { Code: string; Message: string }
