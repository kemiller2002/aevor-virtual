module Aevor.Table.Tests.OfferPhysicalTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private offered events seat =
    (state events).Offers.Values |> Seq.find (fun o -> o.Recipient = seat)

let private offer events recipient award = step events gm (OfferCards(award, "reward", recipient))

let private setup () = startedOn offering.Revision [ ada; ben ]

[<Fact>]
let ``an offer reserves three copies in order and shows them only to the recipient and GM (AV-116)`` () =
    let events = setup ()
    let after = offer events ada "r1"
    let o = offered after ada
    Assert.Equal(3, o.Offered.Length)
    Assert.Equal(1, o.Keep)
    Assert.True(o.Open)
    Assert.All(o.Offered, fun c -> Assert.Equal(Offered o.Id, snd (state after).Cards[c]))
    let delivered = added events after
    Assert.All(delivered |> List.filter (fun e -> match e.Event with CardMoved(_, _, Offered _) | OfferMade _ -> true | _ -> false), fun e -> Assert.Equal(SeatsAndGameMasters(set [ ada ]), e.Audience))
    // Reserved copies are not in the draw pile or the hand.
    Assert.Equal(0, (TableState.hand ada (state after)).Length)
    Assert.Empty(TableState.order (PileId "personal:ada") (state after) |> List.filter (fun c -> List.contains c o.Offered))

[<Fact>]
let ``keeping one sends the other two to the bottom in displayed order (AV-116)`` () =
    let after = offer (setup ()) ada "r1"
    let o = offered after ada
    let keep = o.Offered[1]
    let before = TableState.order (PileId "personal:ada") (state after)
    let chosen = step after ada (KeepOffered(o.Id, [ keep ]))
    let s = state chosen
    Assert.Equal(InHand ada, snd s.Cards[keep])
    Assert.Equal<CardCopyId list>(before @ [ o.Offered[0]; o.Offered[2] ], TableState.order (PileId "personal:ada") s)
    Assert.False(s.Offers[o.Id].Open)

[<Fact>]
let ``a pause leaves the same reserved offer to choose from, and it is chosen once (AV-116, AV-123)`` () =
    let after = offer (setup ()) ada "r1"
    let o = offered after ada
    let paused = step after gm PauseSession
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run paused ada (KeepOffered(o.Id, [ o.Offered[0] ]))))
    let resumed = step paused gm ResumeSession
    // A restart is a fold of the stored events: the offer and its order survive.
    let rebuilt = Decider.fold resumed
    Assert.Equal<CardCopyId list>(o.Offered, rebuilt.Offers[o.Id].Offered)
    let chosen = step resumed ada (KeepOffered(o.Id, [ o.Offered[0] ]))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run chosen ada (KeepOffered(o.Id, [ o.Offered[1] ]))))

[<Fact>]
let ``an offer is refused to a non-GM, twice under one award id, or while another is waiting`` () =
    let events = setup ()
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (OfferCards("r1", "reward", ada))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (OfferCards("r1", "deal", ada))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (OfferCards("r1", "reward", SeatId "ghost"))))
    let after = offer events ada "r1"
    Assert.Equal("AEVOR.DRAW.ALREADY_AWARDED", refusalCode (run after gm (OfferCards("r1", "reward", ada))))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run after gm (OfferCards("r2", "reward", ada))))
    Assert.True((run after gm (OfferCards("r2", "reward", ben))).IsOk)

[<Fact>]
let ``only the recipient chooses, and only from the offer, exactly the allowed number`` () =
    let after = offer (setup ()) ada "r1"
    let o = offered after ada
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run after ben (KeepOffered(o.Id, [ o.Offered[0] ]))))
    Assert.Equal(RejectionCode.wrongSourceZone, refusalCode (run after ada (KeepOffered(o.Id, [ CardCopyId "elsewhere" ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run after ada (KeepOffered(o.Id, []))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run after ada (KeepOffered(o.Id, [ o.Offered[0]; o.Offered[1] ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run after ada (KeepOffered(OfferId "ghost", [ o.Offered[0] ]))))

[<Fact>]
let ``a kept card must fit the hand limit`` () =
    let events = startedOn offering.Revision [ ada ]
    let events = step events gm (TriggerDraws(OpeningDeal, "o"))
    let events = step (step events ada (DrawCards(None, PileId "personal", 1))) ada (DrawCards(None, PileId "personal", 1))
    Assert.Equal(5, (TableState.hand ada (state events)).Length)
    let after = offer events ada "r1"
    let o = offered after ada
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run after ada (KeepOffered(o.Id, [ o.Offered[0] ]))))

let private physicalRoom () = startedOn physical.Revision [ ada; ben ]
let private pileId = PileId "table"

[<Fact>]
let ``a physical pile is marked unknown from the start and refuses digital dealing (AV-134, AV-135)`` () =
    let events = physicalRoom ()
    let s = state events
    Assert.True(s.UnknownOrder.Contains pileId)
    Assert.Equal(Physical gm, s.Piles[pileId].Custody)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (DrawCards(None, pileId, 1))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (Shuffle pileId)))

[<Fact>]
let ``the operator records each physical draw once (AV-134)`` () =
    let events = physicalRoom ()
    let card = TableState.order pileId (state events) |> List.head
    let recorded = step events gm (RecordPhysicalDraw(pileId, ada, card))
    Assert.Equal(InHand ada, snd (state recorded).Cards[card])
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), (List.last recorded).Audience)
    // The same action again, even under a new command id, changes nothing.
    Assert.Equal(RejectionCode.wrongSourceZone, refusalCode (run recorded gm (RecordPhysicalDraw(pileId, ada, card))))

[<Fact>]
let ``only the operator records physical actions and only into a seated player's hand`` () =
    let events = physicalRoom ()
    let card = TableState.order pileId (state events) |> List.head
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (RecordPhysicalDraw(pileId, ada, card))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RecordPhysicalDraw(pileId, SeatId "ghost", card))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RecordPhysicalDraw(PileId "ghost", ada, card))))

[<Fact>]
let ``a pause marks the physical pile unknown again and the operator confirms it (AV-135)`` () =
    let events = physicalRoom ()
    let order = TableState.order pileId (state events)
    let confirmed = step events gm (ConfirmPhysicalPile(pileId, List.rev order))
    Assert.False((state confirmed).UnknownOrder.Contains pileId)
    Assert.Equal<CardCopyId list>(List.rev order, TableState.order pileId (state confirmed))
    let paused = step confirmed gm PauseSession
    Assert.True((state paused).UnknownOrder.Contains pileId)
    Assert.Contains(added confirmed paused, fun (e: EventEnvelope) -> e.Event = PhysicalOrderUnknown pileId)
    // A break marks it too, without naming the requester.
    let broken = step confirmed ada RequestBreak
    Assert.True((state broken).UnknownOrder.Contains pileId)

[<Fact>]
let ``confirmation must account for every card that left the pile`` () =
    let events = physicalRoom ()
    let order = TableState.order pileId (state events)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (ConfirmPhysicalPile(pileId, List.tail order))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (ConfirmPhysicalPile(pileId, order @ order))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (ConfirmPhysicalPile(pileId, order))))
    let drawn = step events gm (RecordPhysicalDraw(pileId, ada, order.Head))
    Assert.True((run drawn gm (ConfirmPhysicalPile(pileId, List.tail order))).IsOk)

[<Fact>]
let ``the starter preset carries a GM offer rule, and its offer is seen only by the recipient and the GM (AV-116)`` () =
    // The offer rule is in revisions 2 and 3; revision 1 is as first published, without it (decision 12).
    let events = startedOn Presets.starterR3.Revision [ ada; ben ]
    let after = step events gm (OfferCards("s1", "offer", ada))
    let o = offered after ada
    Assert.Equal(3, o.Offered.Length)
    Assert.Equal(1, o.Keep)
    let delivered = added events after |> List.filter (fun e -> match e.Event with CardMoved(_, _, Offered _) | OfferMade _ -> true | _ -> false)
    Assert.NotEmpty delivered
    Assert.All(delivered, fun e -> Assert.Equal(SeatsAndGameMasters(set [ ada ]), e.Audience))
    Assert.All(delivered, fun e -> Assert.False(Audience.admits { Seat = ben; Roles = set [ Player ] } e.Audience))
    // A player still cannot make an offer, and an unknown rule is still refused.
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (OfferCards("s2", "offer", ada))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (OfferCards("s2", "nope", ada))))
    let chosen = step after ada (KeepOffered(o.Id, [ o.Offered[0] ]))
    Assert.Equal(InHand ada, snd (state chosen).Cards[o.Offered[0]])
