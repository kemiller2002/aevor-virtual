namespace Aevor.Table

open Aevor.Contracts

/// Folds the item and handoff events into the table state (AV-042,
/// DF-AEVOR-2026-0017). The ledger of units is `ItemLedger`, shared with the
/// client; this adds what only the table keeps: each character's list of held
/// definitions, the committed handoffs and the room's campaign.
[<RequireQualifiedAccess>]
module ItemEvolve =
    /// The events this module folds.
    let handles (event: RoomEvent) =
        match event with
        | PossessionChanged _
        | PossessionGranted _
        | PossessionDropped _
        | PossessionRecovered _
        | PossessionTransferred _
        | HeldPossessionRuled _
        | PossessionsDisclosed _
        | HandoffEffectsRecorded _
        | HandoffEffectsApplied _
        | HandoffCommitted _
        | HandoffClaimed _
        | RoomInitializedFromHandoff _ -> true
        | _ -> false

    let private character (c: HandoffCharacter) : Character =
        { Id = c.Character
          Name = c.Name
          Owner = None
          Resources = Map.empty
          Conditions = Map.empty
          Abilities = []
          Advancements = []
          Occupation = None
          Capabilities = []
          Group = None
          Possessions = [] }

    let apply (state: TableState) (envelope: EventEnvelope) : TableState =
        let withItems = { state with Items = ItemLedger.apply envelope state.Items }

        let next =
            match envelope.Event with
            | HandoffCommitted handoff ->
                { withItems with
                    Handoffs = withItems.Handoffs.Add(handoff.Id, { Handoff = handoff; ClaimedBy = None }) }
            | HandoffEffectsRecorded effects -> { withItems with HandoffEffects = withItems.HandoffEffects.Add(effects.Handoff, effects) }
            | HandoffEffectsApplied effects ->
                { withItems with
                    EffectsApplied = Some effects.Handoff
                    CarriedInjuries =
                        effects.Characters
                        |> List.collect (fun c -> c.Injuries |> List.choose (fun i -> i.Becomes |> Option.map (fun name -> i.Injury.Id, (c.Character, name))))
                        |> List.fold (fun m (k, v) -> Map.add k v m) withItems.CarriedInjuries }
            | HandoffClaimed(id, target) ->
                { withItems with
                    Handoffs = withItems.Handoffs |> Map.change id (Option.map (fun h -> { h with ClaimedBy = Some target })) }
            | RoomInitializedFromHandoff init ->
                let carried = init.Characters |> List.map character

                let withheld =
                    init.Withheld
                    |> List.filter (fun w -> not (init.Characters |> List.exists (fun c -> c.Character = w.Character)))

                { withItems with
                    Campaign = Some init.Campaign
                    InitializedFrom = Some(init.Handoff, init.Source)
                    Characters =
                        carried
                        |> List.fold (fun cs c -> if cs |> Map.containsKey c.Id then cs else cs.Add(c.Id, c)) withItems.Characters }
            | _ -> withItems

        // What each character holds, as the list of definitions in the order
        // gained: the shape the rest of the table already reads.
        { next with
            Characters = next.Characters |> Map.map (fun id c -> { c with Possessions = ItemLedger.definitions id next.Items }) }
