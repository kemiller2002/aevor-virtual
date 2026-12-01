namespace Aevor.Research

open System
open Aevor.Contracts

/// Where a player-deck card ended up, for "never drawn" against "held but
/// unused" (AV-070).
type CardStatus =
    | NeverDrawn
    | HeldUnused
    | PlayedOnce
    | Otherwise

/// What counts as Resolve and as an injury: package data, not code (AV-070).
type CountDefinitions =
    { ResolveResource: string
      /// A condition whose id contains one of these (any case) is an injury.
      InjuryMarkers: string list }

type SeatCounts =
    { Seat: SeatId
      Drawn: int
      /// Reaction windows opened while this seat held at least one card.
      Opportunities: int
      Played: int }

type SessionCounts =
    { Seats: SeatCounts list
      Drawn: int
      Opportunities: int
      Played: int
      ResolveSpent: int
      ResolveGained: int
      /// The latest value of each character's Resolve.
      ResolveAvailable: (EntityId * int) list
      Injuries: int
      Rulings: int
      Corrections: int
      NeverDrawn: int
      HeldUnused: int
      PlayedCards: int }

/// Aggregate counts of a room's events. Computed from the whole stream on the
/// host, but each number is an aggregate: no deck order, hand content or
/// text leaves it. An opportunity is a count of seat and reaction window, not
/// a judgement that the card could usefully have been played.
[<RequireQualifiedAccess>]
module Counts =
    let defaults =
        { ResolveResource = "resolve"
          InjuryMarkers = [ "injur"; "wound" ] }

    let private playerPile (setup: PileSetup) =
        match setup.Pile.Kind with
        | PersonalDeck _
        | SharedDeck -> true
        | _ -> false

    let private isInjury (defs: CountDefinitions) (condition: string) =
        defs.InjuryMarkers
        |> List.exists (fun m -> condition.Contains(m, System.StringComparison.OrdinalIgnoreCase))

    let statusOf (events: EventEnvelope list) : Map<CardCopyId, CardStatus> =
        events
        |> List.fold
            (fun (m: Map<CardCopyId, CardStatus>) e ->
                match e.Event with
                | DecksPrepared setups ->
                    setups
                    |> List.filter playerPile
                    |> List.collect _.Order
                    |> List.fold (fun acc c -> acc.Add(c.Id, NeverDrawn)) m
                // A deck change adds copies nobody has drawn and retires others
                // for good, so a retired copy counts as neither held nor unused.
                | DeckChangeApplied(_, _, _, _, created, retired, _, _) ->
                    let withNew = created |> List.fold (fun (acc: Map<CardCopyId, CardStatus>) c -> acc.Add(c.Copy.Id, NeverDrawn)) m
                    retired |> List.fold (fun (acc: Map<CardCopyId, CardStatus>) r -> if acc.ContainsKey r.Copy.Id then acc.Add(r.Copy.Id, Otherwise) else acc) withNew
                | CardMoved(copy, _, toZone) when m.ContainsKey copy.Id ->
                    let status =
                        match toZone, m[copy.Id] with
                        | InPlay, _ -> PlayedOnce
                        | _, PlayedOnce -> PlayedOnce
                        | (InHand _ | Offered _), _ -> HeldUnused
                        | InPile _, NeverDrawn -> NeverDrawn
                        | InPile _, _ -> HeldUnused
                        | RemovedFromPlay, previous -> if previous = NeverDrawn then Otherwise else previous

                    m.Add(copy.Id, status)
                | _ -> m)
            Map.empty

    let private enter seat card (hands: Map<SeatId, Set<CardCopyId>>) =
        hands.Add(seat, (hands |> Map.tryFind seat |> Option.defaultValue Set.empty).Add card)

    let private leave seat card (hands: Map<SeatId, Set<CardCopyId>>) =
        hands |> Map.change seat (Option.map (Set.remove card))

    let private seatOfIn (m: Map<SeatId, SeatCounts>) s =
        m |> Map.tryFind s |> Option.defaultValue { Seat = s; Drawn = 0; Opportunities = 0; Played = 0 }

    let build (defs: CountDefinitions) (events: EventEnvelope list) : SessionCounts =
        let statuses = statusOf events |> Map.values |> List.ofSeq
        let count s = statuses |> List.filter ((=) s) |> List.length

        // Fold hands, per-seat tallies and Resolve in one pass.
        let _, seats, resolve =
            events
            |> List.fold
                (fun (hands: Map<SeatId, Set<CardCopyId>>, seats: Map<SeatId, SeatCounts>, resolve: Map<EntityId, int>) e ->
                    let seatOf = seatOfIn seats

                    match e.Event with
                    | CardMoved(copy, from, toZone) ->
                        let hands =
                            match from, toZone with
                            | InHand a, InHand b -> hands |> leave a copy.Id |> enter b copy.Id
                            | InHand a, _ -> hands |> leave a copy.Id
                            | _, InHand b -> hands |> enter b copy.Id
                            | _ -> hands

                        let seats =
                            match from, toZone with
                            | InPile _, InHand s -> seats.Add(s, { seatOf s with Drawn = (seatOf s).Drawn + 1 })
                            | InHand s, InPlay -> seats.Add(s, { seatOf s with Played = (seatOf s).Played + 1 })
                            | _ -> seats

                        hands, seats, resolve
                    | ReactionWindowOpened _ ->
                        let seats =
                            hands
                            |> Map.filter (fun _ h -> not h.IsEmpty)
                            |> Map.fold (fun (acc: Map<SeatId, SeatCounts>) s _ -> acc.Add(s, { (seatOfIn acc s) with Opportunities = (seatOfIn acc s).Opportunities + 1 })) seats

                        hands, seats, resolve
                    | ResourceAdjusted(entity, r, _, after) when r = defs.ResolveResource -> hands, seats, resolve.Add(entity, after)
                    | _ -> hands, seats, resolve)
                (Map.empty, Map.empty, Map.empty)

        let delta pick =
            events
            |> List.sumBy (fun e ->
                match e.Event with
                | ResourceAdjusted(_, r, before, after) when r = defs.ResolveResource -> pick (after - before)
                | _ -> 0)

        let seatList = seats |> Map.values |> List.ofSeq
        let sum f = seatList |> List.sumBy f

        { Seats = seatList
          Drawn = sum _.Drawn
          Opportunities = sum _.Opportunities
          Played = sum _.Played
          ResolveSpent = delta (fun d -> if d < 0 then -d else 0)
          ResolveGained = delta (fun d -> if d > 0 then d else 0)
          ResolveAvailable = resolve |> Map.toList
          Injuries =
            events
            |> List.sumBy (fun e ->
                match e.Event with
                | ConditionChanged(_, condition, true, _) when isInjury defs condition -> 1
                | _ -> 0)
          Rulings = events |> List.sumBy (fun e -> match e.Event with RulingRecorded _ -> 1 | _ -> 0)
          Corrections = events |> List.sumBy (fun e -> match e.Event with EventCorrected _ -> 1 | _ -> 0)
          NeverDrawn = count NeverDrawn
          HeldUnused = count HeldUnused
          PlayedCards = count PlayedOnce }

    /// The cards whose status depends on a seat that did not agree: cards from its
    /// personal deck, and any card that ever passed through its hand.
    /// "Did not agree" is judged per event: a seat that had not agreed when the
    /// card was dealt or moved, or that withdrew afterwards, hides that card
    /// (DF-AEVOR-2026-0019 item 5: a grant is prospective, a withdrawal reaches back).
    let private hiddenCards (eligible: SeatId -> DateTimeOffset -> bool) (events: EventEnvelope list) : Set<CardCopyId> =
        let ownedByDeclined =
            events
            |> List.collect (fun e ->
                let declined seat = not (eligible seat e.RecordedAt)

                match e.Event with
                | DecksPrepared setups ->
                    setups
                    |> List.filter (fun setup -> match setup.Pile.Kind with PersonalDeck owner -> declined owner | _ -> false)
                    |> List.collect (fun setup -> setup.Order |> List.map _.Id)
                | _ -> [])

        let touchedDeclined =
            events
            |> List.choose (fun e ->
                let declined seat = not (eligible seat e.RecordedAt)

                match e.Event with
                | CardMoved(copy, from, toZone) ->
                    let touches =
                        match from, toZone with
                        | InHand a, _ when declined a -> true
                        | _, InHand b when declined b -> true
                        | _ -> false

                    if touches then Some copy.Id else None
                | _ -> None)

        Set.ofList (ownedByDeclined @ touchedDeclined)


    /// How much of the player decks the counts could use: cards observed through
    /// seats that agreed, and cards omitted because they depend on a seat that did
    /// not. An omitted card is missing coverage, never a zero (DF-AEVOR-2026-0019
    /// item 7).
    type Coverage = { Observed: int; Missing: int }

    let coverageEligible (eligible: SeatId -> DateTimeOffset -> bool) (events: EventEnvelope list) : Coverage =
        let tracked = statusOf events |> Map.keys |> Set.ofSeq
        let hidden = hiddenCards eligible events |> Set.intersect tracked
        { Observed = tracked.Count - hidden.Count; Missing = hidden.Count }

    let coverage (sharing: Set<SeatId>) (events: EventEnvelope list) : Coverage =
        coverageEligible (fun seat _ -> sharing.Contains seat) events

    /// The counts for the seats that share in the export (AV-068, DF-AEVOR-2026-0019 E3).
    /// A seat that did not agree contributes nothing seat-attributed: its draws,
    /// plays, reaction opportunities, and the status of every card from its
    /// personal deck or that ever passed through its hand. Table-wide public
    /// facts (Resolve, injuries, rulings, corrections) are counted for all, since
    /// they happen openly at the table and say nothing about any seat's consent.
    /// Without this, a session total less the shared per-seat rows would give
    /// the declining seat's own numbers.
    let buildEligible (defs: CountDefinitions) (sharing: Set<SeatId>) (eligible: SeatId -> DateTimeOffset -> bool) (events: EventEnvelope list) : SessionCounts =
        let hidden = hiddenCards eligible events

        let kept =
            events
            |> List.map (fun e ->
                match e.Event with
                | DecksPrepared setups ->
                    { e with
                        Event =
                            DecksPrepared(
                                setups |> List.map (fun setup -> { setup with Order = setup.Order |> List.filter (fun c -> not (hidden.Contains c.Id)) })
                            ) }
                | _ -> e)
            |> List.filter (fun e ->
                match e.Event with
                | CardMoved(copy, _, _) -> not (hidden.Contains copy.Id)
                | _ -> true)

        let counts = build defs kept
        { counts with Seats = counts.Seats |> List.filter (fun s -> sharing.Contains s.Seat) }

    /// The counts when a seat's agreement is the same at every moment.
    let buildFor (defs: CountDefinitions) (sharing: Set<SeatId>) (events: EventEnvelope list) : SessionCounts =
        buildEligible defs sharing (fun seat _ -> sharing.Contains seat) events
