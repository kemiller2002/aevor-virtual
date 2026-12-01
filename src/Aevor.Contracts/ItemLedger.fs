namespace Aevor.Contracts

/// The pure item ledger: how every item event moves units between holders
/// (DF-AEVOR-2026-0017). The table folds it over the whole log; a client folds
/// it over the events its seat may see, so a record may start from a move
/// (its grant was never delivered) and then holds what that move shows.
/// Units are conserved: for every record the units across holders equal
/// `Issued` (checked by `audit`).
[<RequireQualifiedAccess>]
module ItemLedger =
    let units (record: ItemRecord) (holder: ItemHolder) =
        record.Holdings |> Map.tryFind holder |> Option.defaultValue 0

    let total (record: ItemRecord) = record.Holdings |> Map.values |> Seq.sum

    let heldBy (entity: EntityId) (record: ItemRecord) = units record (HeldBy entity)

    let private put holder n (holdings: Map<ItemHolder, int>) =
        if n <= 0 then holdings
        else holdings |> Map.change holder (fun current -> Some(defaultArg current 0 + n))

    let private remove holder n (holdings: Map<ItemHolder, int>) =
        match holdings |> Map.tryFind holder with
        | Some current when current > n -> holdings.Add(holder, current - n)
        | Some _ -> holdings.Remove holder
        | None -> holdings

    let private blank (fact: ItemFact) =
        { Id = fact.Item
          Definition = fact.Definition
          Condition = fact.Condition
          Visibility = OwnerAndGameMasters
          Origin = GrantedInRoom
          Issued = 0
          Holdings = Map.empty
          History = [] }

    let private record (fact: ItemFact) (items: Map<ItemId, ItemRecord>) =
        items |> Map.tryFind fact.Item |> Option.defaultWith (fun () -> blank fact)

    /// Brings `units` new units to `holder` (a grant or a carried item).
    let private issue (at: Sequence) (by: SeatId option) (kind: string) (origin: ItemOrigin) (visibility: ItemVisibility) (fact: ItemFact) (holder: ItemHolder) (items: Map<ItemId, ItemRecord>) =
        let existing = record fact items
        let first = existing.History.IsEmpty

        let move =
            { At = at; Kind = kind; Quantity = fact.Quantity; From = None; To = Some holder; By = by }

        items.Add(
            fact.Item,
            { existing with
                Origin = if first then origin else existing.Origin
                Visibility = if first then visibility else existing.Visibility
                Issued = existing.Issued + fact.Quantity
                Holdings = put holder fact.Quantity existing.Holdings
                History = existing.History @ [ move ] }
        )

    /// Moves `n` units between holders. Units the view never saw arrive are
    /// issued on the spot (a client whose seat missed the grant); on the
    /// table, the deciders have already checked, so this never happens there.
    let private relocate (at: Sequence) (by: SeatId option) (kind: string) (fact: ItemFact) (n: int) (from: ItemHolder) (target: ItemHolder) (items: Map<ItemId, ItemRecord>) =
        let existing = record fact items
        let short = max 0 (n - units existing from)

        let move =
            { At = at; Kind = kind; Quantity = n; From = Some from; To = Some target; By = by }

        items.Add(
            fact.Item,
            { existing with
                Issued = existing.Issued + short
                Holdings = existing.Holdings |> put from short |> remove from n |> put target n
                History = existing.History @ [ move ] }
        )

    let private legacyPrefix (entity: EntityId) (CardDefinitionId card) =
        let (EntityId e) = entity
        $"legacy:{e}:{card}:"

    /// Folds one event into the ledger; events that are not about items leave
    /// it as they were. `PossessionChanged` keeps its meaning (a character
    /// gains or loses one possession of a card) as a grant of one unit under
    /// a stable id derived from the character, the card and its ordinal, or
    /// the retirement of every unit of that card the character holds (a game
    /// master taking a possession away).
    let apply (envelope: EventEnvelope) (items: Map<ItemId, ItemRecord>) : Map<ItemId, ItemRecord> =
        let at = envelope.Sequence
        let by = Some envelope.Issuer

        match envelope.Event with
        | PossessionChanged(entity, card, true) ->
            let prefix = legacyPrefix entity card
            let ordinal = items |> Map.keys |> Seq.filter (fun (ItemId id) -> id.StartsWith prefix) |> Seq.length
            let fact = { Item = ItemId $"{prefix}{ordinal + 1}"; Definition = card; Quantity = 1; Condition = None }
            issue at by "granted" GrantedInRoom OwnerAndGameMasters fact (HeldBy entity) items
        | PossessionChanged(entity, card, false) ->
            items
            |> Map.fold
                (fun (acc: Map<ItemId, ItemRecord>) id r ->
                    let n = heldBy entity r

                    if r.Definition = card && n > 0 then
                        relocate at by "retired" { Item = id; Definition = card; Quantity = n; Condition = r.Condition } n (HeldBy entity) Retired acc
                    else
                        acc)
                items
        | PossessionGranted(fact, holder) -> issue at by "granted" GrantedInRoom OwnerAndGameMasters fact (HeldBy holder) items
        | PossessionDropped(fact, from, _, _) -> relocate at by "dropped" fact fact.Quantity (HeldBy from) InScene items
        | PossessionRecovered(fact, target, _) -> relocate at by "recovered" fact fact.Quantity InScene (HeldBy target) items
        | PossessionTransferred(fact, from, target, _) ->
            relocate at by "transferred" fact fact.Quantity (HeldBy from) (HeldBy target) items
        | HeldPossessionRuled(id, ruling, _) ->
            match items |> Map.tryFind id with
            | None -> items
            | Some r ->
                r.Holdings
                |> Map.toList
                |> List.fold
                    (fun (acc: Map<ItemId, ItemRecord>) (holder, n) ->
                        match holder, ruling with
                        | AwaitingRuling _, RetireHeldItem _ ->
                            relocate at by "retired" { Item = id; Definition = r.Definition; Quantity = n; Condition = r.Condition } n holder Retired acc
                        | AwaitingRuling former, SubstituteHeldItem(card, _) ->
                            let moved = relocate at by "substituted" { Item = id; Definition = card; Quantity = n; Condition = r.Condition } n holder (HeldBy former) acc
                            moved.Add(id, { moved[id] with Definition = card })
                        | _ -> acc)
                    items
        | RoomInitializedFromHandoff init ->
            let carried = CarriedFrom init.Handoff

            let placed =
                init.Characters
                |> List.fold
                    (fun acc c ->
                        c.Items
                        |> List.fold (fun a i -> issue at by "carried" carried i.Visibility i.Fact (HeldBy c.Character) a) acc)
                    items

            init.Withheld
            |> List.fold (fun a w -> issue at by "withheld" carried w.Item.Visibility w.Item.Fact (AwaitingRuling w.Character) a) placed
        | _ -> items

    /// The units a character holds, by item, in the order the items arrived.
    let held (entity: EntityId) (items: Map<ItemId, ItemRecord>) : ItemRecord list =
        items
        |> Map.values
        |> Seq.filter (fun r -> heldBy entity r > 0)
        |> Seq.sortBy (fun r -> r.History |> List.tryHead |> Option.map (fun m -> Sequence.value m.At) |> Option.defaultValue 0L)
        |> List.ofSeq

    /// The card definitions a character holds, in the order first gained.
    let definitions (entity: EntityId) (items: Map<ItemId, ItemRecord>) : CardDefinitionId list =
        held entity items |> List.map _.Definition |> List.distinct

    /// Units in the scene, by item.
    let inScene (items: Map<ItemId, ItemRecord>) : ItemRecord list =
        items |> Map.values |> Seq.filter (fun r -> units r InScene > 0) |> List.ofSeq

    /// The conservation check: every record's units across holders (characters,
    /// scene, retired, awaiting a ruling) equal what was issued, and none is
    /// negative. Empty means every unit is accounted for.
    let audit (items: Map<ItemId, ItemRecord>) : string list =
        [ for r in Map.values items do
              let (ItemId id) = r.Id

              if r.Holdings |> Map.exists (fun _ n -> n <= 0) then
                  yield $"{id}: a holder has no units or fewer than none"

              if total r <> r.Issued then
                  yield $"{id}: {total r} units across holders, {r.Issued} issued" ]
