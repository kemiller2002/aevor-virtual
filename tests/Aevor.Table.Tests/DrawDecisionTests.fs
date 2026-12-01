module Aevor.Table.Tests.DrawDecisionTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private handOf events seat = TableState.hand seat (state events)
let private handSize events seat = (handOf events seat).Length
let private deal events occurrence = step events gm (TriggerDraws(OpeningDeal, occurrence))
let private personal = PileId "personal"

let private events' (events: EventEnvelope list) = events |> List.map _.Event

[<Fact>]
let ``starting the session prepares the shared piles server-side only (AV-025, AV-026)`` () =
    let events = started [ ada ]
    let prepared = events |> List.filter (fun e -> match e.Event with DecksPrepared _ -> true | _ -> false)
    let one = List.exactlyOne prepared
    Assert.Equal(ServerOnly, one.Audience)
    let s = state events
    Assert.Equal(4, TableState.order (PileId "encounter") s |> List.length)
    Assert.True(s.Piles.ContainsKey(PileId "encounter/discard"))
    Assert.False(s.Piles.ContainsKey(PileId "personal:ada"))

[<Fact>]
let ``an opening deal gives each player three private cards, one zone per copy (AV-107, AV-027)`` () =
    let events = started [ ada; ben ]
    let dealt = deal events "opening-1"
    Assert.Equal(3, handSize dealt ada)
    Assert.Equal(3, handSize dealt ben)

    let moves = added events dealt |> List.filter (fun e -> match e.Event with CardMoved(_, _, InHand _) -> true | _ -> false)
    Assert.Equal(6, moves.Length)
    // Faces go to the recipient and the GM only; counts are public (AV-028).
    Assert.All(moves, fun m -> Assert.True(m.Audience = SeatsAndGameMasters(set [ ada ]) || m.Audience = SeatsAndGameMasters(set [ ben ])))
    let records = added events dealt |> List.choose (fun e -> match e.Event with DrawRecorded(_, s, _, req, got) -> Some(e.Audience, s, req, got) | _ -> None)
    Assert.Equal<(Audience * SeatId * int * int) list>([ Table, ada, 3, 3; Table, ben, 3, 3 ], records)

    let s = state dealt
    let copies = s.Cards |> Map.toList |> List.map fst
    Assert.Equal(copies.Length, copies |> List.distinct |> List.length)

[<Fact>]
let ``a repeated trigger does not deal twice (AV-115)`` () =
    let events = started [ ada; ben ]
    let dealt = deal events "opening-1"
    Assert.Equal("AEVOR.DRAW.ALREADY_AWARDED", refusalCode (run dealt gm (TriggerDraws(OpeningDeal, "opening-1"))))
    Assert.Equal(3, handSize dealt ada)

[<Fact>]
let ``a late joiner is dealt the opening hand on joining by the package's policy (AV-109)`` () =
    let dealt = deal (started [ ada; ben ]) "opening-1"
    let late = step dealt cy (ClaimSeat "Cy")
    Assert.Equal(3, handSize late cy)
    Assert.Equal(3, handSize late ada)
    Assert.Equal("AEVOR.DRAW.ALREADY_AWARDED", refusalCode (run late gm (TriggerDraws(OpeningDeal, "opening-1"))))

[<Fact>]
let ``with no late-join deal the joiner waits for the GM, who deals only that seat (AV-109)`` () =
    let dealt = deal (startedOn manualJoin.Revision [ ada; ben ]) "opening-1"
    let late = step dealt cy (ClaimSeat "Cy")
    Assert.Equal(0, handSize late cy)
    let again = deal late "opening-1"
    Assert.Equal(3, handSize again cy)
    Assert.Equal(3, handSize again ada)

[<Fact>]
let ``a seat joining before any deal waits for the opening deal`` () =
    let events = started [ ada ]
    Assert.Equal(0, handSize (step events ben (ClaimSeat "Ben")) ben)

[<Fact>]
let ``reclaiming a seat retains its hand by default (AV-109)`` () =
    let dealt = deal (started [ ada ]) "o"
    let hand = handOf dealt ada |> List.sort
    let recovered = step dealt gm (RecoverSeat ada)
    Assert.Equal<CardCopyId list>(hand, handOf recovered ada |> List.sort)

[<Fact>]
let ``a redeal policy returns the old hand to the discard pile and deals afresh (AV-109)`` () =
    let dealt = deal (startedOn redeal.Revision [ ada ]) "o"
    let hand = handOf dealt ada |> List.sort
    let recovered = step dealt gm (RecoverSeat ada)
    let fresh = handOf recovered ada
    Assert.Equal(3, fresh.Length)
    Assert.Empty(fresh |> List.filter (fun c -> List.contains c hand))
    Assert.Equal(3, TableState.order (PileId "personal:ada/discard") (state recovered) |> List.length)

[<Fact>]
let ``a per-exchange allowance limits player draws until the exchange advances (AV-110)`` () =
    let events = step (startedOn limited.Revision [ ada ]) gm (StartEncounter "Ambush")
    let encounter = (state events).ActiveEncounter.Value
    let exchange = step events gm (AdvanceExchange encounter)
    let once = step exchange ada (DrawCards(None, personal, 1))
    Assert.Equal(4, handSize once ada)
    Assert.Equal("AEVOR.DRAW.ALLOWANCE_USED", refusalCode (run once ada (DrawCards(None, personal, 1))))
    let next = step once gm (AdvanceExchange encounter)
    Assert.True((run next ada (DrawCards(None, personal, 1))).IsOk)

[<Fact>]
let ``allowances are per seat and survive a fold (AV-110, AV-121)`` () =
    let events = step (startedOn limited.Revision [ ada; ben ]) ada (DrawCards(None, personal, 1))
    Assert.True((run events ben (DrawCards(None, personal, 1))).IsOk)
    let rebuilt = Decider.fold events
    Assert.Equal(1, rebuilt.DrawLog |> List.filter (fun e -> e.Seat = ada && e.Rule = "player-draw") |> List.length)
    Assert.Equal("AEVOR.DRAW.ALLOWANCE_USED", refusalCode (run events ada (DrawCards(None, personal, 1))))

[<Fact>]
let ``triggering draws is the GM's, needs a running session and a rule for the occasion`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (TriggerDraws(OpeningDeal, "o"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (TriggerDraws(EndOfExchange, "o"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (TriggerDraws(OpeningDeal, " "))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step events gm PauseSession) gm (TriggerDraws(OpeningDeal, "o"))))
    let fresh = step [] gm (CreateRoom("n", Presets.starterRevision, None))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run fresh gm (TriggerDraws(OpeningDeal, "o"))))

/// docs/requirements.md: refill eligible personal hands to three; hand sizes
/// one, three and four receive two, zero and zero cards (AV-108).
[<Fact>]
let ``refill to three through the decider: hand sizes 1, 3, 4 receive 2, 0, 0`` () =
    let events = startedOn refill.Revision [ ada; ben; cy ]
    let dealt = deal events "opening-1"
    let first = handOf dealt ada
    let discarded = first |> List.take 2 |> List.fold (fun e card -> step e ada (DiscardCard card)) dealt
    let four = step discarded gm (AwardCards("bonus-1", "bonus", cy, 1))
    Assert.Equal<int list>([ 1; 3; 4 ], [ ada; ben; cy ] |> List.map (handSize four))
    let refilled = step four gm (TriggerDraws(StartOfExchange, "ex-1"))
    Assert.Equal<int list>([ 3; 3; 4 ], [ ada; ben; cy ] |> List.map (handSize refilled))

    let counts =
        added four refilled
        |> List.choose (fun e -> match e.Event with DrawRecorded(_, s, _, req, got) -> Some(s, req, got) | _ -> None)

    Assert.Equal<(SeatId * int * int) list>([ ada, 2, 2; ben, 0, 0; cy, 0, 0 ], counts)

[<Fact>]
let ``a player draws from their own deck once per request and a repeated tap is the pipeline's retry`` () =
    let events = started [ ada ]
    let drawn = step events ada (DrawCards(None, personal, 1))
    Assert.Equal(1, handSize drawn ada)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (DrawCards(None, personal, 2))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (DrawCards(None, PileId "nowhere", 1))))

[<Fact>]
let ``drawing from another player's deck is refused (AV-027)`` () =
    let events = started [ ada; ben ]
    let dealt = deal events "o"
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run dealt ada (DrawCards(None, PileId "personal:ben", 1))))

[<Fact>]
let ``an observer cannot draw and a paused room refuses a draw`` () =
    let events = step (started [ ada; ben ]) gm (RevokeRole(ben, Player))
    let events = step events gm (GrantRole(ben, Observer))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ben (DrawCards(None, personal, 1))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step events gm PauseSession) ada (DrawCards(None, personal, 1))))

[<Fact>]
let ``a draw that would exceed the hand limit is declined whole, with the reason to its owner (AV-111, AV-114)`` () =
    let events = started [ ada ]
    let full = step (step events gm (TriggerDraws(OpeningDeal, "o"))) ada (DrawCards(None, personal, 1))
    let full = step full ada (DrawCards(None, personal, 1))
    Assert.Equal(5, handSize full ada)
    let declined = step full ada (DrawCards(None, personal, 1))
    Assert.Equal(5, handSize declined ada)
    let short = added full declined |> List.choose (fun e -> match e.Event with DrawShort(s, r, g, why) -> Some(e.Audience, s, r, g, why) | _ -> None) |> List.exactlyOne
    let (audience, seat, requested, granted, reason) = short
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), audience)
    Assert.Equal((ada, 1, 0), (seat, requested, granted))
    Assert.Contains("hand limit", reason)

[<Fact>]
let ``concurrent last draw: exactly one recipient receives the final copy (AV-114)`` () =
    let events = startedOn lastCard.Revision [ ada; ben ]
    let first = step events ada (DrawCards(None, PileId "shared", 1))
    let second = step first ben (DrawCards(None, PileId "shared", 1))
    Assert.Equal<int list>([ 1; 0 ], [ ada; ben ] |> List.map (handSize second))
    let granted = added first second |> List.choose (fun e -> match e.Event with DrawRecorded(_, _, _, _, g) -> Some g | _ -> None)
    Assert.Equal<int list>([ 0 ], granted)
    Assert.Contains(added first second, fun e -> match e.Event with DrawShort(s, 1, 0, _) -> s = ben | _ -> false)
    // The copy sits in exactly one zone.
    Assert.Equal(1, (state second).Cards |> Map.filter (fun _ (_, z) -> match z with InHand _ -> true | _ -> false) |> Map.count)

[<Fact>]
let ``a duplicate award id does not duplicate the award (AV-115)`` () =
    let events = startedOn recycling.Revision [ ada ]
    let dealt = deal events "o"
    let awarded = step (step dealt ada (DiscardCard(handOf dealt ada |> List.head))) gm (AwardCards("award-1", "bonus", ada, 1))
    let size = handSize awarded ada
    Assert.Equal("AEVOR.DRAW.ALREADY_AWARDED", refusalCode (run awarded gm (AwardCards("award-1", "bonus", ada, 1))))
    Assert.Equal(size, handSize awarded ada)
    Assert.True((run awarded gm (AwardCards("award-2", "bonus", ada, 1))).IsOk)

[<Fact>]
let ``awards are the GM's, for a seated player, under a GM award rule`` () =
    let events = startedOn recycling.Revision [ ada ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (AwardCards("a", "bonus", ada, 1))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (AwardCards("a", "deal", ada, 1))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (AwardCards("a", "bonus", SeatId "ghost", 1))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (AwardCards("a", "bonus", ada, 0))))

[<Fact>]
let ``an empty draw pile recycles its discards and continues (AV-112)`` () =
    let events = startedOn recycling.Revision [ ada ]
    let dealt = deal events "o"
    Assert.Equal(2, handSize dealt ada)
    let discarded = handOf dealt ada |> List.fold (fun e card -> step e ada (DiscardCard card)) dealt
    Assert.Equal(0, handSize discarded ada)
    Assert.Empty(TableState.order (PileId "personal:ada") (state discarded))
    let drawn = step discarded ada (DrawCards(None, personal, 1))
    Assert.Equal(1, handSize drawn ada)
    let s = state drawn
    Assert.Equal(1, TableState.order (PileId "personal:ada") s |> List.length)
    Assert.Empty(TableState.order (PileId "personal:ada/discard") s)
    let orderEvents = added discarded drawn |> List.filter (fun e -> match e.Event with PileOrderSet _ -> true | _ -> false)
    Assert.Equal(ServerOnly, (List.exactlyOne orderEvents).Audience)

[<Fact>]
let ``shuffling records the new order server-side only (AV-026)`` () =
    let events = started [ ada; ben ]
    let encounter = PileId "encounter"
    let shuffled = step events gm (Shuffle encounter)
    let delivered = added events shuffled
    Assert.Contains(delivered, fun e -> e.Event = PileShuffled encounter && e.Audience = Table)
    let order = delivered |> List.pick (fun e -> match e.Event with PileOrderSet(_, o) -> (Assert.Equal(ServerOnly, e.Audience); Some o) | _ -> None)
    Assert.Equal<CardCopyId list>(TableState.order encounter (state events) |> List.sort, order |> List.sort)
    Assert.Equal<CardCopyId list>(order, TableState.order encounter (state shuffled))

[<Fact>]
let ``only the owner or a GM shuffles a deck`` () =
    let events = deal (started [ ada; ben ]) "o"
    Assert.True((run events ada (Shuffle(PileId "personal:ada"))).IsOk)
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run events ben (Shuffle(PileId "personal:ada"))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (Shuffle(PileId "encounter"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (Shuffle(PileId "personal:ada/discard"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (Shuffle(PileId "ghost"))))

[<Fact>]
let ``a checkpoint plus later events rebuild the same state, hidden order included (AV-121)`` () =
    let events = deal (started [ ada; ben ]) "o"
    let events = step events gm (Shuffle(PileId "encounter"))
    let prefix, suffix = events |> List.splitAt (events.Length / 2)
    let checkpoint = Decider.fold prefix
    Assert.Equal(Decider.fold events, List.fold Decider.evolve checkpoint suffix)
