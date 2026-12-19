/// "The order of the decks is seen by nobody, not even the game masters"
/// (docs/privacy/participant-statement.md; AV-026, AV-061, AV-077). The order
/// itself travels only in `ServerOnly` events, so these tests look at what
/// else a seat receives: the order of the events that announce a recycle must
/// say nothing about the order the recycled cards will be drawn in.
module Aevor.Table.Tests.DeckOrderSecrecyTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private viewerOf events seat = Guards.viewer (state events) seat |> Option.get

/// The copies a seat is told were recycled from `discard` into `pile`, in the
/// order the events reach it.
let private recycledAsSeenBy (events: EventEnvelope list) (delivered: EventEnvelope list) (seat: SeatId) (pile: PileId) =
    let viewer = viewerOf events seat
    let discard = TableState.discardOf pile

    delivered
    |> List.filter (fun e -> Audience.admits viewer e.Audience)
    |> List.choose (fun e ->
        match e.Event with
        | CardMoved(copy, InPile from, InPile target) when from = discard && target = pile -> Some copy.Id
        | _ -> None)

/// The order the server recorded for the recycled copies (never delivered).
let private recordedOrder (delivered: EventEnvelope list) (pile: PileId) =
    delivered
    |> List.pick (fun e ->
        match e.Event with
        | PileOrderSet(p, order) when p = pile ->
            Assert.Equal(ServerOnly, e.Audience)
            Some order
        | _ -> None)

let private encounterOf events =
    (state events).ActiveEncounter |> Option.get

/// Plays exchanges on the starter package, the seat discarding its whole hand
/// each time, until the start-of-exchange refill has to recycle the seat's
/// discards. Returns the events before and after that exchange.
let rec private untilRecycle (events: EventEnvelope list) (seat: SeatId) (pile: PileId) (left: int) =
    let discarded = TableState.hand seat (state events) |> List.fold (fun e card -> step e seat (DiscardCard card)) events
    let advanced = step discarded gm (AdvanceExchange(encounterOf discarded))

    if not (recycledAsSeenBy advanced (added discarded advanced) gm pile).IsEmpty then discarded, advanced
    elif left = 0 then failwith "the deck never recycled"
    else untilRecycle advanced seat pile (left - 1)

[<Fact>]
let ``a recycled personal deck is announced in an order that says nothing about the draw order (AV-026, AV-061)`` () =
    let pile = PileId "personal:ada"
    let dealt = step (started [ ada; ben ]) gm (TriggerDraws(OpeningDeal, "opening"))
    let inEncounter = step dealt gm (StartEncounter "The river door")
    let before, after = untilRecycle inEncounter ada pile 12
    let delivered = added before after
    let hidden = recordedOrder delivered pile
    let recycled = hidden |> List.skip (TableState.order pile (state before)).Length

    // The fixture is only a test if the shuffle did not happen to sort them.
    Assert.NotEqual<CardCopyId list>(List.sort recycled, recycled)

    for seat in [ ben; gm; ada ] do
        let seen = recycledAsSeenBy after delivered seat pile
        Assert.Equal<CardCopyId list>(List.sort recycled, List.sort seen)
        // What the seat receives is the same whatever the shuffle produced.
        Assert.Equal<CardCopyId list>(List.sort seen, seen)
        Assert.NotEqual<CardCopyId list>(recycled, seen)

[<Fact>]
let ``a recycled encounter deck does not show the table the order of future encounters (AV-061)`` () =
    let pile = PileId "encounter"
    let first = step (started [ ada; ben ]) gm (StartEncounter "One")
    // Three more reveals put three encounter cards in the discard pile.
    let revealed = [ 1..3 ] |> List.fold (fun e _ -> step e gm (RevealEncounterCard pile)) first
    Assert.Empty(TableState.order pile (state revealed))
    // The test context seeds its shuffle from the length of the history, and a
    // shuffle of three sometimes comes out sorted, which would prove nothing.
    // Rulings lengthen the history until the recorded order is not sorted.
    let recycleAfter (rulings: int) =
        let ruled = [ 1..rulings ] |> List.fold (fun e n -> step e gm (RecordRuling $"Ruling {n}.")) revealed
        let ended = step ruled gm (EndEncounter(encounterOf ruled, "Done"))
        let second = step ended gm (StartEncounter "Two")
        let delivered = added ended second
        let hidden = recordedOrder delivered pile
        if List.sort hidden = hidden then None else Some(hidden, recycledAsSeenBy second delivered ben pile)

    let hidden, seen = [ 0..9 ] |> List.pick recycleAfter
    Assert.Equal(3, seen.Length)
    Assert.Equal<CardCopyId list>(List.sort hidden, List.sort seen)
    Assert.Equal<CardCopyId list>(List.sort seen, seen)

[<Fact>]
let ``an offer that recycles does not show its recipient or the game masters the new draw order (AV-026, AV-116)`` () =
    let pile = PileId "personal:ada"
    let events = startedOn offeringRecycled.Revision [ ada ]
    let dealt = step events gm (TriggerDraws(OpeningDeal, "opening"))

    // Draw the pile out one card at a time, discarding as it goes.
    let rec drain (e: EventEnvelope list) =
        let emptied = TableState.hand ada (state e) |> List.fold (fun acc card -> step acc ada (DiscardCard card)) e

        if (TableState.order pile (state emptied)).IsEmpty then emptied
        else drain (step emptied ada (DrawCards(None, PileId "personal", 1)))

    let drained = drain dealt
    Assert.Empty(TableState.order pile (state drained))
    let offered = step drained gm (OfferCards("offer-1", "reward", ada))
    let delivered = added drained offered
    let hidden = recordedOrder delivered pile

    for seat in [ ada; gm ] do
        let seen = recycledAsSeenBy offered delivered seat pile
        Assert.Equal<CardCopyId list>(List.sort hidden, List.sort seen)
        Assert.Equal<CardCopyId list>(List.sort seen, seen)
        Assert.NotEqual<CardCopyId list>(hidden, seen)
