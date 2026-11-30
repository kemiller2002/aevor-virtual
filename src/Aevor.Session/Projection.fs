namespace Aevor.Session

open Aevor.Contracts

/// Per-seat visibility projection (AV-060, AV-061). The single function every
/// read path uses: live delivery, catch-up, snapshot assembly, history and
/// export. A viewer outside the event's audience still learns that the
/// sequence advanced, but nothing of the content.
[<RequireQualifiedAccess>]
module Projection =
    let project (viewer: Viewer) (envelope: EventEnvelope) : ProjectedEvent =
        let visible = Audience.admits viewer envelope.Audience

        { Sequence = envelope.Sequence
          CausedBy = envelope.CausedBy
          Event = if visible then Some envelope.Event else None
          Audience = if visible then Some envelope.Audience else None
          Issuer = if visible then Some envelope.Issuer else None }

    /// Catch-up from a cursor (AV-045, AV-048, AV-127).
    let catchUp (viewer: Viewer) (cursor: Cursor) (limit: int) (events: EventEnvelope list) : CatchUpResponse =
        let page =
            events
            |> List.filter (fun e -> Sequence.value e.Sequence > Sequence.value cursor.After)
            |> List.sortBy (fun e -> Sequence.value e.Sequence)
            |> List.truncate (max 1 limit)

        let next =
            match List.tryLast page with
            | Some last -> { cursor with After = last.Sequence }
            | None -> cursor

        { Events = page |> List.map (project viewer)
          Next = next
          SnapshotRequired = false }
