namespace Aevor.Contracts

/// A refusal is an expected domain outcome, never an exception (AV-157). The
/// code is stable and machine-readable; the explanation is plain text for the
/// participant (AV-030, AV-047, AV-057).
type Rejection =
    { Code: string
      Explanation: string
      /// The room's sequence when the command was refused, so the client can
      /// catch up before retrying (AV-047).
      Current: Sequence }

/// Issued only after the events are durably committed (AV-045, AV-119).
type Acknowledgement =
    { CommandId: CommandId
      First: Sequence
      Last: Sequence }

type CommandOutcome =
    | Accepted of Acknowledgement
    | Rejected of Rejection

/// What the client shows for a submission (AV-046). `Unknown` is the state
/// after a lost response: the client resolves it by asking for the outcome of
/// the original command id, never by resubmitting a new id (AV-126, AV-157).
type SubmissionStatus =
    | Pending
    | Confirmed of Acknowledgement
    | Refused of Rejection
    | Disconnected
    | Unknown

[<RequireQualifiedAccess>]
module RejectionCode =
    let illegalTransition = "AEVOR.LIFECYCLE.ILLEGAL_TRANSITION"
    let notAuthorized = "AEVOR.ACCESS.NOT_AUTHORIZED"
    let staleCredential = "AEVOR.ACCESS.STALE_CREDENTIAL"
    let wrongOwner = "AEVOR.CARD.WRONG_OWNER"
    let wrongSourceZone = "AEVOR.CARD.WRONG_SOURCE_ZONE"
    let windowClosed = "AEVOR.REACTION.WINDOW_CLOSED"
    let roomPaused = "AEVOR.ROOM.PAUSED"
    let lastGameMaster = "AEVOR.SEAT.LAST_GAME_MASTER"
    let invalidInput = "AEVOR.INPUT.INVALID"
    /// The units asked for are not where the command expects (not held, not
    /// enough, already dropped or transferred).
    let itemUnavailable = "AEVOR.ITEM.UNAVAILABLE"
    /// The package restricts what the command asks for.
    let itemRestricted = "AEVOR.ITEM.RESTRICTED"
    /// The handoff is not available to this room (unknown, already consumed
    /// by another room, or from another campaign).
    let handoffUnavailable = "AEVOR.HANDOFF.UNAVAILABLE"
    /// A final debrief arrives before the session has ended (DF-AEVOR-2026-0018).
    let sessionNotEnded = "AEVOR.RESEARCH.SESSION_NOT_ENDED"
    /// A seat that already has a recorded debrief sends another with a new
    /// command id: its first submission stands (DF-AEVOR-2026-0018).
    let debriefAlreadySubmitted = "AEVOR.RESEARCH.DEBRIEF_ALREADY_SUBMITTED"
    /// A review names a version of a text that is no longer the current one:
    /// the author revised it, so the reviewer must read the new version
    /// (DF-AEVOR-2026-0019 item 3).
    let textVersionStale = "AEVOR.RESEARCH.TEXT_VERSION_STALE"
