namespace Aevor.Contracts

open System

/// How committed events reach clients (docs/architecture/delivery-and-sync.md,
/// DF-AEVOR-2026-0003). Both modes read the same cursor; push is an
/// optimisation over polling, never a different source of truth (AV-076).
type DeliveryMode =
    | IncrementalPolling of interval: TimeSpan
    | Push

/// An event as one viewer may see it: hidden values are already redacted by
/// the server (AV-061). `Event` is `None` when the viewer may only learn that
/// the sequence advanced (keeps sequences gap-free per viewer without leaking
/// content).
type ProjectedEvent =
    { Sequence: Sequence
      CausedBy: CommandId
      Event: RoomEvent option
      /// Who the event was addressed to, present exactly when `Event` is: a
      /// viewer who may see an event may also see its audience, so the client
      /// can label a roll, reveal or private result beside it without
      /// guessing (AV-092, AV-061). `None` with `Event = None`: a hidden
      /// event's audience is as hidden as its content.
      Audience: Audience option
      /// The seat that issued the command, present exactly when `Event` is, so
      /// history and results can name their owner as text (AV-054, AV-058).
      Issuer: SeatId option
      /// The id of the stored event, present exactly when `Event` is, so a
      /// client can name the event it means to correct with `CorrectEvent`
      /// and recognise the `EventCorrected` that answers it (decision 15).
      /// The one field added to the wire shape: every other field is written
      /// exactly as before, and a hidden event's `EventId` is null like its
      /// `Event`, `Audience` and `Issuer`.
      EventId: EventId option }

type CatchUpRequest =
    { Cursor: Cursor
      Limit: int }

type CatchUpResponse =
    { Events: ProjectedEvent list
      /// The cursor after applying `Events`.
      Next: Cursor
      /// True when the server will not replay from this cursor (for example
      /// after a revocation or a compaction boundary); the client must fetch a
      /// fresh authorized snapshot (AV-127).
      SnapshotRequired: bool }

/// A versioned, viewer-authorized snapshot and the cursor it is consistent
/// with. The offline store saves both together (AV-124).
type Snapshot<'View> =
    { SchemaVersion: int
      Cursor: Cursor
      View: 'View }
