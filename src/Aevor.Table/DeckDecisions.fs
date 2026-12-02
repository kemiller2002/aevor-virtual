namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// A character's deck and the changes an advancement makes to it (AV-148,
/// DF-AEVOR-2026-0016). A change either waits for the next session
/// (`DeckChangeScheduled`, nothing moves) or, under the package's explicit
/// in-session rule, applies now as one recorded action (`DeckChangeApplied`).
[<RequireQualifiedAccess>]
module DeckDecisions =
    let private seatPiles (state: TableState) (seat: SeatId) =
        state.Piles |> Map.filter (fun _ pile -> pile.Kind = PersonalDeck seat) |> Map.keys |> Set.ofSeq

    /// The cards a seat's personal decks hold, every definition with its
    /// copies, wherever they are now: composition only, never order or zone.
    /// A retired copy has no home pile, so it is not counted.
    let deckList (state: TableState) (owner: SeatId option) : DeckEntry list =
        match owner with
        | None -> []
        | Some seat ->
            let personal = seatPiles state seat

            state.Homes
            |> Map.toList
            |> List.filter (fun (_, home) -> personal.Contains home)
            |> List.choose (fun (copy, _) -> state.Cards |> Map.tryFind copy |> Option.map (fun (c, _) -> c.Definition))
            |> List.countBy id
            |> List.sortBy fst
            |> List.map (fun (card, copies) -> { Card = card; Copies = copies })

    /// The deck as it will be once every pending change has taken effect.
    let effective (state: TableState) (owner: SeatId option) : DeckEntry list =
        state.PendingDeck
        |> List.filter (fun p -> state.Characters |> Map.tryFind p.Entity |> Option.exists (fun c -> c.Owner = owner))
        |> List.fold
            (fun deck p -> DeckRules.apply deck { Additions = p.Additions; Removals = p.Removals } |> Result.defaultValue deck)
            (deckList state owner)

    /// Where this character's additions go: its starting deck's draw pile, or,
    /// for a character with no occupation (a pregenerated one), the seat's one
    /// personal draw pile.
    let private targetPile (package: RulesPackage) (state: TableState) (character: Character) (seat: SeatId) : Result<PileId, string> =
        let viaOccupation =
            character.Occupation
            |> Option.bind (fun o -> package.Occupations |> List.tryFind (fun x -> x.Id = o))
            |> Option.bind _.StartingDeck
            |> Option.bind (fun id -> package.Decks |> List.tryFind (fun d -> d.Id = id))
            |> Option.map (fun deck -> Decks.pileFor deck (Some seat))

        let pile =
            match viaOccupation with
            | Some pile -> Ok pile
            | None ->
                match seatPiles state seat |> Set.toList with
                | [ only ] -> Ok only
                | _ -> Error "This character has no starting deck to change."

        pile
        |> Result.bind (fun pile ->
            match state.Piles |> Map.tryFind pile with
            | None -> Error "This character's deck has not been prepared."
            | Some { Custody = Physical _ } -> Error "A physical deck is kept at the table and cannot be changed here."
            | Some _ -> Ok pile)

    /// The copies a removal may take, best first: the draw pile from the
    /// bottom, then its discard pile; under the in-session rule also other
    /// piles, hands, play and removed cards. Never a copy in an offer.
    let private candidates (state: TableState) (seat: SeatId) (card: CardDefinitionId) (immediate: bool) : (CardCopy * Zone) list =
        let draws = seatPiles state seat
        let discards = draws |> Set.map TableState.discardOf

        let rank zone =
            match zone with
            | InPile p when draws.Contains p -> Some 0
            | InPile p when discards.Contains p -> Some 1
            | _ when not immediate -> None
            | InPile _ -> Some 2
            | InHand _ -> Some 3
            | InPlay -> Some 4
            | RemovedFromPlay -> Some 5
            | Offered _ -> None

        state.Homes
        |> Map.toList
        |> List.filter (fun (_, home) -> draws.Contains home)
        |> List.choose (fun (id, _) ->
            state.Cards
            |> Map.tryFind id
            |> Option.filter (fun (c, _) -> c.Definition = card && not (state.Retired.ContainsKey id))
            |> Option.bind (fun (c, zone) ->
                rank zone
                |> Option.map (fun r ->
                    let position = match zone with InPile p -> TableState.order p state |> List.tryFindIndex ((=) id) |> Option.defaultValue 0 | _ -> 0
                    (r, -position, id), (c, zone))))
        |> List.sortBy fst
        |> List.map snd

    /// The copies to retire for the removals and what could not be met.
    let private retire (state: TableState) (seat: SeatId) (removals: DeckEntry list) (immediate: bool) : DeckCopyRetired list * DeckEntry list =
        removals
        |> List.fold
            (fun (retired, outstanding) r ->
                let taken = candidates state seat r.Card immediate |> List.truncate r.Copies
                let short = r.Copies - taken.Length

                retired @ [ for (copy, zone) in taken -> { Copy = copy; From = zone } ],
                (if short > 0 then outstanding @ [ { Card = r.Card; Copies = short } ] else outstanding))
            ([], [])

    /// Applies a change now: creates the added copies at the bottom of the
    /// owner's draw pile, retires the removed ones, reshuffles the pile, and
    /// records every copy. Returns the events and the removals not yet met.
    let private realise
        (context: DecisionContext)
        (package: RulesPackage)
        (state: TableState)
        (change: PendingDeckChange)
        (session: int)
        (timing: DeckChangeTiming)
        : Result<Decided list * DeckEntry list, string> =
        match state.Characters |> Map.tryFind change.Entity |> Option.bind (fun c -> c.Owner |> Option.map (fun s -> c, s)) with
        | None -> Error "That character has no deck."
        | Some(character, seat) ->
            targetPile package state character seat
            |> Result.map (fun pile ->
                let retired, outstanding = retire state seat change.Removals (timing = ApplyImmediately)

                let created =
                    [ for e in change.Additions do
                          for _ in 1 .. e.Copies ->
                              { Copy = { Id = CardCopyId $"{let (PileId p) = pile in p}#{context.NewId ()}"; Definition = e.Card }
                                Pile = pile } ]

                let applied =
                    Guards.decided (SeatsAndGameMasters(set [ seat ])) (DeckChangeApplied(change.Entity, change.Advancement, session, timing, created, retired, outstanding, package.Revision))

                let reorder =
                    if created.IsEmpty then
                        []
                    else
                        let order = Evolve.speculate seat state [ applied ] |> TableState.order pile
                        [ Guards.decided ServerOnly (PileOrderSet(pile, RandomSource.shuffle context.Random order)) ]

                applied :: reorder, outstanding)

    /// The deck check of an advancement: the chosen change against the rule,
    /// the prerequisites and the size limits, then either its scheduling or
    /// its immediate application. Returns the deck lists before and after, the
    /// effective session and the events, or one refusal.
    let plan
        (context: DecisionContext)
        (package: RulesPackage)
        (state: TableState)
        (character: Character)
        (advancement: Advancement)
        (choice: DeckChoice)
        : Result<DeckEntry list * DeckEntry list * int * Decided list, Refusal> =
        let before = effective state character.Owner

        if DeckRules.isEmpty choice then
            Ok(before, before, state.Sessions, [])
        else
            match advancement.Deck, character.Owner with
            | None, _ -> Error(Guards.invalid "This advancement does not change a deck.")
            | _, None -> Error(Guards.invalid "That character has no deck.")
            | Some rule, Some seat ->
                DeckRules.resolve rule choice
                |> Result.mapError (String.concat " ")
                |> Result.bind (fun change -> DeckRules.apply before change |> Result.map (fun after -> change, after))
                |> Result.bind (fun (change, after) ->
                    match DeckRules.check rule character.Advancements before after with
                    | [] -> Ok(change, after)
                    | problems -> Error(String.concat " " problems))
                |> Result.bind (fun (change, after) ->
                    targetPile package state character seat |> Result.map (fun _ -> change, after))
                |> Result.mapError Guards.invalid
                |> Result.bind (fun (change, after) ->
                    let pending =
                        { Entity = character.Id
                          Advancement = advancement.Id
                          Effective = state.Sessions + 1
                          Additions = change.Additions
                          Removals = change.Removals }

                    match rule.Timing with
                    | NextSession ->
                        Ok(
                            before,
                            after,
                            pending.Effective,
                            [ Guards.decided (SeatsAndGameMasters(set [ seat ])) (DeckChangeScheduled(character.Id, advancement.Id, pending.Effective, change.Additions, change.Removals, package.Revision)) ]
                        )
                    | ApplyImmediately ->
                        realise context package state pending state.Sessions ApplyImmediately
                        |> Result.mapError Guards.invalid
                        |> Result.bind (fun (events, outstanding) ->
                            if outstanding.IsEmpty then
                                Ok(before, after, state.Sessions, events)
                            else
                                Error(Guards.invalid "Some of the cards to remove are in an outstanding offer or cannot be found.")))

    /// The pending changes whose session is `session`, applied at the start of
    /// that session. Removals whose copies are in a hand, in play or in an
    /// offer stay pending for the next session; nothing active is touched.
    let applyDue (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (session: int) : Decided list =
        match Guards.package catalog state with
        | Error _ -> []
        | Ok package ->
            state.PendingDeck
            |> List.filter (fun p -> p.Effective <= session)
            |> List.fold
                (fun (s, acc) p ->
                    match realise context package s p session NextSession with
                    | Ok(events, outstanding) ->
                        // A removal left over waits for the next session.
                        Evolve.speculate issuer s events, acc @ events
                    | Error _ -> s, acc)
                (state, [])
            |> snd
