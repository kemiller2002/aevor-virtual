namespace Aevor.Engine

open Aevor.Contracts

/// What a game master knows about campaign handoffs, from the events the
/// seat was sent (AV-042, DF-AEVOR-2026-0017): the ones confirmed here and
/// whether a room claimed each, and the sentence the history shows.
[<RequireQualifiedAccess>]
module HandoffFacts =
    let fold (event: RoomEvent) (handoffs: Map<HandoffId, CommittedHandoff>) =
        match event with
        | HandoffCommitted handoff -> handoffs.Add(handoff.Id, { Handoff = handoff; ClaimedBy = None })
        | HandoffClaimed(id, target) -> handoffs |> Map.change id (Option.map (fun h -> { h with ClaimedBy = Some target }))
        | _ -> handoffs

    /// The events `describe` has a sentence for.
    let handles (event: RoomEvent) =
        match event with
        | HandoffCommitted _ | HandoffClaimed _ | RoomInitializedFromHandoff _ | HeldPossessionRuled _ -> true
        | _ -> false

    let describe (event: RoomEvent) : string option =
        match event with
        | HandoffCommitted handoff ->
            let names = handoff.Characters |> List.map _.Name |> String.concat ", "
            Some $"A handoff to the next session was confirmed for {names}."
        | HandoffClaimed _ -> Some "The next session was started from the handoff."
        | RoomInitializedFromHandoff init ->
            let held = init.Characters |> List.sumBy (fun c -> c.Items.Length)
            let waiting = init.Withheld.Length
            let ruling = if waiting = 0 then "" else $" {waiting} carried items are held for your ruling."
            Some $"This session continues a campaign: {init.Characters.Length} characters and {held} items were carried in.{ruling}"
        | HeldPossessionRuled(ItemId item, _, _) -> Some $"A ruling was recorded on the carried item {item}."
        | _ -> None
