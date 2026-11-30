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
      OutcomeOf: CommandId -> Async<CommandOutcome option> }

/// Seat credentials are verified before a command or read is evaluated
/// (AV-003, AV-060, AV-063). The token itself never reaches the pipeline.
type CredentialCheck = RoomId -> SeatId -> int -> Async<bool>

/// Post-commit notification (AV-045): tells connected clients that a room's
/// sequence advanced. It carries no gameplay content; clients fetch their
/// projection through catch-up.
type Notifier = RoomId -> Sequence -> Async<unit>
