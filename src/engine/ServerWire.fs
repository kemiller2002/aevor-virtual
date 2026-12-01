namespace Aevor.Engine

open Aevor.Contracts

/// The shapes the session server (Aevor.Server, `Wire.fs`) reads and writes,
/// as the client sees them. The JSON is the one `Codec` encoding of the
/// contracts. The records mirror the server's field names; the end-to-end
/// browser spec runs them against the real host.
module ServerWire =
    /// `DisplayName` is the creating GM's name for their seat; None keeps the
    /// server's label "Game master" (AV-001, WI-0061).
    type CreateRoomBody =
        { Name: string
          Rules: PackageRevision
          DisplayName: string option }

    type RoomCreatedBody =
        { Room: RoomId
          Seat: SeatId
          Credential: string
          InviteId: string
          Invite: string
          Outcome: CommandOutcome }

    type JoinBody =
        { CommandId: CommandId
          Invite: string
          DisplayName: string }

    type JoinedBody =
        { Room: RoomId
          Seat: SeatId option
          Credential: string option
          Outcome: CommandOutcome }

    type SubmitBody =
        { CommandId: CommandId
          BasedOn: Sequence
          Command: RoomCommand }

    type ProblemBody = { Code: string; Message: string }

    /// The room's pinned rules package as this seat may read it
    /// (GET /api/rooms/{room}/rules, AV-008, WI-0060). `Complete` is true for a
    /// game master; for other seats GM-held decks and unshown cards are left out.
    type RoomRules = { Package: RulesPackage; Complete: bool }

    /// The participant statement the host serves at GET /api/privacy
    /// (Aevor.Server.Privacy, AV-064): what is saved, who sees it, how long
    /// it is kept and how deletion works. The client shows it as sent.
    type PrivacySection =
        { Id: string
          Title: string
          Points: string list }

    type PrivacyStatement =
        { Version: int
          Title: string
          Sections: PrivacySection list }

    /// What the client reads of GET /api/version: only whether the host is the
    /// mock table (WI-0210). The other versions are the host's business.
    type HostVersion = { Mock: string option }

    /// The package revision a new room pins: the starter package the server
    /// ships (Aevor.Rules.Presets.starterRevision).
    let starter: PackageRevision = { Package = PackageId "aevor-starter"; Revision = 1 }

    let api = "/api"

    let seatKey (RoomId room) = $"aevor.seat.{room}"
