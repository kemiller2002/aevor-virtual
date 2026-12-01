namespace Aevor.Contracts

open System

/// Opaque identifiers (docs/architecture/command-event-model.md). Each is a
/// single-case union so a seat id can never be passed where a room id is
/// expected. Server-assigned ids are created by the session host; client
/// command ids are created by the submitting device and are the idempotency
/// key for retries (AV-019, AV-043, AV-115).
type RoomId = RoomId of string
type SeatId = SeatId of string
type ParticipantId = ParticipantId of string
type CommandId = CommandId of Guid
type EventId = EventId of Guid
type PackageId = PackageId of string
type CardDefinitionId = CardDefinitionId of string
type CardCopyId = CardCopyId of string
type PileId = PileId of string
type EncounterId = EncounterId of string
type ExchangeId = ExchangeId of string
type RollId = RollId of string
type ReactionWindowId = ReactionWindowId of string
type OfferId = OfferId of string
type RulingId = RulingId of string
type HandoutId = HandoutId of string
type EntityId = EntityId of string
type ChoiceId = ChoiceId of string
type EntryId = EntryId of string

/// A player's advancement waiting for a game master (AV-148).
type AdvancementRequestId = AdvancementRequestId of string
type FlagId = FlagId of string

/// The per-room, gap-free, strictly increasing position of an accepted event.
/// Allocated by the session host inside the committing transaction (AV-043,
/// AV-158). 0 means "before the first event".
type Sequence = Sequence of int64

/// An immutable rules package revision. A room pins exactly one (AV-008).
type PackageRevision =
    { Package: PackageId
      Revision: int }

/// A client's position in a room's event stream: the last sequence it has
/// applied. Catch-up resumes strictly after it (AV-045, AV-076).
type Cursor =
    { Room: RoomId
      After: Sequence }

[<RequireQualifiedAccess>]
module Sequence =
    let zero = Sequence 0L
    let value (Sequence s) = s
    let next (Sequence s) = Sequence(s + 1L)

[<RequireQualifiedAccess>]
module Cursor =
    let start room = { Room = room; After = Sequence.zero }
