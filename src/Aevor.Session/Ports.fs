namespace Aevor.Session

open Aevor.Contracts

/// The result of an append attempt. `Conflict` is optimistic concurrency: the
/// room advanced since the state was loaded, so the host re-decides against
/// the newer state (AV-047). `Duplicate` means the command id was already
/// committed; the original outcome is returned (AV-019, AV-115).
type AppendResult =
    | Committed of EventEnvelope list
    | Conflict of current: Sequence
    | Duplicate of CommandOutcome

/// A decided command's durable receipt: its room, the seat that issued it and
/// its outcome. An outcome is disclosed only to the seat that issued the
/// command (AV-046, AV-060): command ids are visible to every viewer as
/// `CausedBy`, so the id alone must not reveal another seat's result.
type Receipt =
    { Room: RoomId
      Issuer: SeatId
      Outcome: CommandOutcome }

/// The durable event store port. The PostgreSQL implementation
/// (Aevor.Persistence, schema in db/) allocates sequences inside the same
/// transaction that inserts the events and the command receipt, so an
/// acknowledgement can only follow a durable commit (AV-045, AV-158).
type EventStore =
    { /// Every event of a room after the given sequence, in order.
      ReadAfter: RoomId -> Sequence -> Async<EventEnvelope list>
      /// Appends the decided (audience, event) pairs atomically if the room is
      /// still at the expected sequence (the second argument).
      Append: RoomId -> Sequence -> CommandEnvelope -> (Audience * RoomEvent) list -> Async<AppendResult>
      /// The recorded outcome of a command id, if it was ever decided
      /// (AV-046: a client checks an interrupted submission).
      OutcomeOf: CommandId -> Async<CommandOutcome option>
      /// Records the refusal of an authenticated command against an existing
      /// room, so a retry or an outcome query returns the same refusal instead
      /// of deciding again (AV-019, AV-046, AV-115). Returns the recorded
      /// outcome: the original one if the id was already decided.
      RecordRejection: CommandEnvelope -> Rejection -> Async<CommandOutcome>
      /// The receipt of a command id with its room and issuer.
      ReceiptOf: CommandId -> Async<Receipt option> }

/// Seat credentials are verified before a command or read is evaluated
/// (AV-003, AV-060, AV-063). The token itself never reaches the pipeline.
type CredentialCheck = RoomId -> SeatId -> int -> Async<bool>

/// Post-commit notification (AV-045): tells connected clients that a room's
/// sequence advanced. It carries no gameplay content; clients fetch their
/// projection through catch-up.
type Notifier = RoomId -> Sequence -> Async<unit>
