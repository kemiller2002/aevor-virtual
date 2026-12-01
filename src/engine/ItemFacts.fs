namespace Aevor.Engine

open Aevor.Contracts

/// What a seat knows about items, from the events it was sent (AV-042): the
/// same `ItemLedger` the table folds, over the events this seat may read, and
/// the sentence the history shows for each item event.
[<RequireQualifiedAccess>]
module ItemFacts =
    /// Folds one delivered event into the seat's items.
    let fold (line: ProjectedEvent) (event: RoomEvent) (items: Map<ItemId, ItemRecord>) =
        ItemLedger.apply
            { Room = RoomId ""
              Sequence = line.Sequence
              EventId = EventId System.Guid.Empty
              CausedBy = line.CausedBy
              Issuer = defaultArg line.Issuer (SeatId "")
              RecordedAt = System.DateTimeOffset.MinValue
              Audience = defaultArg line.Audience Table
              Event = event }
            items

    /// "2 x Rope", by the name the pinned package gives the card.
    let text (cards: CardDefinitionId -> CardDefinition option) (fact: ItemFact) =
        let name = cards fact.Definition |> Option.map _.Name |> Option.defaultValue "an item"
        $"{fact.Quantity} x {name}"

    /// The events `describe` has a sentence for.
    let handles (event: RoomEvent) =
        match event with
        | PossessionGranted _ | PossessionDropped _ | PossessionRecovered _ | PossessionTransferred _ -> true
        | _ -> false

    let describe (cards: CardDefinitionId -> CardDefinition option) (label: EntityId -> string) (event: RoomEvent) : string option =
        match event with
        | PossessionGranted(fact, entity) -> Some $"{label entity} now has {text cards fact}."
        | PossessionDropped(fact, entity, _, scene) ->
            let where = scene |> Option.map (fun s -> " (" + s + ")") |> Option.defaultValue ""
            Some $"{label entity} dropped {text cards fact} into the scene{where}."
        | PossessionRecovered(fact, entity, _) -> Some $"{label entity} took {text cards fact} from the scene."
        | PossessionTransferred(fact, from, target, _) -> Some $"{label from} gave {text cards fact} to {label target}."
        | _ -> None
