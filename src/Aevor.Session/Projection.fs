namespace Aevor.Session

open Aevor.Contracts

/// Per-seat visibility projection (AV-060, AV-061). The single function every
/// read path uses: live delivery, catch-up, snapshot assembly, history and
/// export. A viewer outside the event's audience still learns that the
/// sequence advanced, but nothing of the content.
[<RequireQualifiedAccess>]
module Projection =
    /// A creature stored with its capabilities before they became the game
    /// master's knowledge (`CreatureAdded`, DF-AEVOR-2026-0020) reaches anyone
    /// else without them.
    let private withheld (viewer: Viewer) (event: RoomEvent) =
        match event with
        | CreatureAdded(id, name, _) when not (Role.isGameMaster viewer.Roles) -> CreatureAdded(id, name, [])
        | other -> other

    let project (viewer: Viewer) (envelope: EventEnvelope) : ProjectedEvent =
        let visible = Audience.admits viewer envelope.Audience

        // A private break request is seen by everyone, but who asked is known
        // only to the requester (AV-136, DF-AEVOR-2026-0004 point 5): not to
        // other players, and not to game masters.
        let issuerKnown =
            match envelope.Event with
            | BreakRequested -> viewer.Seat = envelope.Issuer
            | _ -> true

        { Sequence = envelope.Sequence
          CausedBy = envelope.CausedBy
          Event = if visible then Some(withheld viewer envelope.Event) else None
          Audience = if visible then Some envelope.Audience else None
          Issuer = if visible && issuerKnown then Some envelope.Issuer else None
          EventId = if visible then Some envelope.EventId else None }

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
