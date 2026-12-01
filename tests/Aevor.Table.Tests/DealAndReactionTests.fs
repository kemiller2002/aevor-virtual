/// Named evidence for the pilot draw, deal and card-reaction requirements
/// (AV-030, AV-031, AV-113): package settings decide what a draw does, an
/// unavailable draw or play says why, a card reacts to an unresolved action
/// only where the package permits and its effect is recorded, and a deal goes
/// in a stable order and resumes where it stopped.
module Aevor.Table.Tests.DealAndReactionTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private handOf events seat = TableState.hand seat (state events)
let private handSize events seat = (handOf events seat).Length
let private personal = PileId "personal"

let private explanation =
    function
    | Error(r: Refusal) -> r.Explanation
    | Ok _ -> failwith "accepted"

let private shorts before after =
    added before after
    |> List.choose (fun e ->
        match e.Event with
        | DrawShort(seat, requested, granted, reason) -> Some(e.Audience, seat, requested, granted, reason)
        | _ -> None)

[<Fact>]
let ``package settings decide the starting draw, hand limit, empty deck and reshuffle (AV-030)`` () =
    // Starting draw and hand limit: the starter deals three and caps a hand at five.
    let events = step (started [ ada ]) gm (TriggerDraws(OpeningDeal, "o"))
    Assert.Equal(3, handSize events ada)
    let full = step (step events ada (DrawCards(None, personal, 1))) ada (DrawCards(None, personal, 1))
    Assert.Equal(5, handSize full ada)
    let declined = step full ada (DrawCards(None, personal, 1))
    Assert.Equal(5, handSize declined ada)
    let audience, _, _, granted, reason = shorts full declined |> List.exactlyOne
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), audience)
    Assert.Equal(0, granted)
    Assert.Contains("hand limit", reason)

    // An empty shared deck without recycling grants nothing and says so.
    let shared = startedOn lastCard.Revision [ ada; ben ]
    let first = step shared ada (DrawCards(None, PileId "shared", 1))
    let empty = step first ben (DrawCards(None, PileId "shared", 1))
    let _, seat, requested, granted, reason = shorts first empty |> List.exactlyOne
    Assert.Equal((ben, 1, 0), (seat, requested, granted))
    Assert.Contains("available", reason)

    // A reshuffle policy turns the discards into a new draw pile instead.
    let recycled = step (startedOn recycling.Revision [ ada ]) gm (TriggerDraws(OpeningDeal, "o"))
    let discarded = handOf recycled ada |> List.fold (fun e card -> step e ada (DiscardCard card)) recycled
    let drawn = step discarded ada (DrawCards(None, personal, 1))
    Assert.Equal(1, handSize drawn ada)
    Assert.Empty(shorts discarded drawn)

[<Fact>]
let ``an unavailable draw or play is refused with an explanation the interface shows (AV-030)`` () =
    let events = step (started [ ada; ben ]) gm (TriggerDraws(OpeningDeal, "o"))
    let card = handOf events ada |> List.head

    let refusals =
        [ run events ada (DrawCards(None, PileId "personal:ben", 1))
          run events ben (PlayCard card)
          run (step events ada (PlayCard card)) ada (PlayCard card)
          run (step events gm PauseSession) ada (DrawCards(None, personal, 1))
          run (step events gm PauseSession) ada (PlayCard card) ]

    let codes = refusals |> List.map refusalCode

    Assert.Equal<string list>(
        [ RejectionCode.wrongOwner; RejectionCode.wrongOwner; RejectionCode.wrongSourceZone; RejectionCode.roomPaused; RejectionCode.roomPaused ],
        codes
    )

    // Every refusal carries a sentence for the participant, not just a code.
    for refusal in refusals do
        let text = explanation refusal
        Assert.False(System.String.IsNullOrWhiteSpace text)
        Assert.DoesNotContain("AEVOR.", text)

    Assert.Contains("another", explanation refusals[0])
    Assert.Contains("another participant's hand", explanation refusals[1])

[<Fact>]
let ``a card played against an unresolved action is recorded when played and with what it changed (AV-031)`` () =
    let events = step (started [ ada; ben ]) gm (TriggerDraws(OpeningDeal, "o"))
    let events = step events ada (roll Table)
    let subject = (state events).Rolls.Keys |> Seq.head
    // The action is unresolved: its outcome awaits a decision.
    let events = step events gm (RaiseChoice(UnresolvedOutcome, "Does the door hold?", Some subject, None))
    let events = step events gm (OpenReactionWindow subject)
    let window = (state events).ReactionWindows.Keys |> Seq.head
    let card = handOf events ben |> List.head

    let played = step events ben (SubmitReaction(window, PlayCardReaction card))
    let submitted = added events played |> List.exactlyOne
    Assert.Equal(ReactionSubmitted(window, ben, PlayCardReaction card), submitted.Event)
    Assert.Equal(ben, submitted.Issuer)
    Assert.Equal(Table, submitted.Audience)
    // Nothing has changed yet: the card waits in Ben's hand for resolution.
    Assert.Equal(InHand ben, snd (state played).Cards[card])

    let closed = step played gm (CloseReactionWindow(window, None))
    let resolved = step closed gm (ResolveReactionWindow window)

    match added closed resolved |> List.map _.Event with
    | [ CardMoved(copy, InHand seat, InPlay); ReactionWindowResolved w ] ->
        Assert.Equal(card, copy.Id)
        Assert.Equal(ben, seat)
        Assert.Equal(window, w)
    | other -> failwith $"unexpected {other}"

    let moved = added closed resolved |> List.head
    Assert.True(Sequence.value moved.Sequence > Sequence.value submitted.Sequence)
    Assert.Equal(InPlay, snd (state resolved).Cards[card])
    // The unresolved action stays open for the GM to decide after the card.
    Assert.True((state resolved).Choices.Values |> Seq.forall (fun c -> c.Resolution.IsNone))

[<Fact>]
let ``a card affects a completed roll only when the package permits (AV-031)`` () =
    let events = step (startedOn gmReactions.Revision [ ada; ben ]) gm (TriggerDraws(OpeningDeal, "o"))
    let events = step events ada (roll Table)
    let events = step events gm (OpenReactionWindow((state events).Rolls.Keys |> Seq.head))
    let window = (state events).ReactionWindows.Keys |> Seq.head
    let card = handOf events ben |> List.head
    let refused = run events ben (SubmitReaction(window, PlayCardReaction card))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode refused)
    Assert.Contains("package", explanation refused)

    // Once the outcome is final, a late card receives the decision instead.
    let starter = step (started [ ada; ben ]) gm (TriggerDraws(OpeningDeal, "o"))
    let starter = step starter ada (roll Table)
    let starter = step starter gm (OpenReactionWindow((state starter).Rolls.Keys |> Seq.head))
    let w = (state starter).ReactionWindows.Keys |> Seq.head
    let final = step (step starter gm (CloseReactionWindow(w, None))) gm (ResolveReactionWindow w)
    let late = run final ben (SubmitReaction(w, PlayCardReaction(handOf final ben |> List.head)))
    Assert.Equal(RejectionCode.windowClosed, refusalCode late)
    Assert.Contains("final", explanation late)

let private dealtTo before after =
    added before after
    |> List.choose (fun e ->
        match e.Event with
        | CardMoved(_, InPile(PileId "supply"), InHand seat) -> Some seat
        | _ -> None)

[<Fact>]
let ``a deal in rounds gives one card per recipient in stable seat order and allocates a shortage (AV-113)`` () =
    // Seats are claimed out of id order; the deal follows the stable ids.
    let seats = [ cy; ben; ada ]
    let rounds = startedOn (sharedDeal OneCardPerRound).Revision seats
    let dealt = step rounds gm (TriggerDraws(OpeningDeal, "o"))
    Assert.Equal<SeatId list>([ ada; ben; cy ], dealtTo rounds dealt)
    // Three cards for three recipients wanting two each: one each, and each is told.
    Assert.Equal<(SeatId * int * int) list>(
        [ ada, 2, 1; ben, 2, 1; cy, 2, 1 ],
        shorts rounds dealt |> List.map (fun (_, s, r, g, _) -> s, r, g) |> List.sortBy (fun (s, _, _) -> s)
    )

    let hands = startedOn (sharedDeal CompleteEachHand).Revision seats
    let completed = step hands gm (TriggerDraws(OpeningDeal, "o"))
    Assert.Equal<SeatId list>([ ada; ada; ben ], dealtTo hands completed)

    Assert.Equal<(SeatId * int * int) list>(
        [ ben, 2, 1; cy, 2, 0 ],
        shorts hands completed |> List.map (fun (_, s, r, g, _) -> s, r, g) |> List.sortBy (fun (s, _, _) -> s)
    )

[<Fact>]
let ``an unfinished deal resumes for the recipients it has not reached, and never deals twice (AV-113, AV-115)`` () =
    // The opening deal reaches Ada; Ben arrives after it under a package that
    // does not deal on joining, so the occurrence is unfinished for him.
    let events = step (startedOn manualJoin.Revision [ ada ]) gm (TriggerDraws(OpeningDeal, "opening"))
    let adaHand = handOf events ada |> List.sort
    Assert.Equal(3, adaHand.Length)
    let events = step events ben (ClaimSeat "ben")
    Assert.Equal(0, handSize events ben)

    // A pause and resume in between: the deal resumes from the folded log.
    let restored = step (step events gm PauseSession) gm ResumeSession
    let resumed = step restored gm (TriggerDraws(OpeningDeal, "opening"))
    Assert.Equal(3, handSize resumed ben)
    Assert.Equal<CardCopyId list>(adaHand, handOf resumed ada |> List.sort)

    Assert.DoesNotContain(
        added restored resumed,
        fun e ->
            match e.Event with
            | CardMoved(_, _, InHand seat) -> seat = ada
            | DrawRecorded(_, seat, _, _, _) -> seat = ada
            | _ -> false
    )

    // The occurrence is now complete: a further trigger awards nothing.
    Assert.Equal("AEVOR.DRAW.ALREADY_AWARDED", refusalCode (run resumed gm (TriggerDraws(OpeningDeal, "opening"))))
