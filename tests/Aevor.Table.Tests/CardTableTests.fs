module Aevor.Table.Tests.CardTableTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private dealt seats = step (started seats) gm (TriggerDraws(OpeningDeal, "o"))
let private firstCard events seat = TableState.hand seat (state events) |> List.head
let private zone events card = snd (state events).Cards[card]

[<Fact>]
let ``a player plays a card from their hand into play (AV-026, AV-027)`` () =
    let events = dealt [ ada; ben ]
    let card = firstCard events ada
    let played = step events ada (PlayCard card)
    Assert.Equal(InPlay, zone played card)
    Assert.Equal(Table, (List.last played).Audience)

[<Fact>]
let ``playing from another hand, from play or a missing card is refused with the reason`` () =
    let events = dealt [ ada; ben ]
    let card = firstCard events ada
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run events ben (PlayCard card)))
    let played = step events ada (PlayCard card)
    Assert.Equal(RejectionCode.wrongSourceZone, refusalCode (run played ada (PlayCard card)))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (PlayCard(CardCopyId "ghost"))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step events gm PauseSession) ada (PlayCard card)))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events (SeatId "stranger") (PlayCard card)))

[<Fact>]
let ``a discard goes to the copy's own discard pile, face public as the package allows (AV-028)`` () =
    let events = dealt [ ada ]
    let card = firstCard events ada
    let discarded = step events ada (DiscardCard card)
    Assert.Equal(InPile(PileId "personal:ada/discard"), zone discarded card)
    Assert.Equal<CardCopyId list>([ card ], TableState.order (PileId "personal:ada/discard") (state discarded))
    Assert.Equal(Table, (List.last discarded).Audience)

[<Fact>]
let ``a discard from the pile or from play by a player is refused, a GM may discard a card in play`` () =
    let events = dealt [ ada; ben ]
    let card = firstCard events ada
    let inPile = TableState.order (PileId "personal:ada") (state events) |> List.head
    Assert.Equal(RejectionCode.wrongSourceZone, refusalCode (run events gm (DiscardCard inPile)))
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run events ben (DiscardCard card)))
    let played = step events ada (PlayCard card)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run played ada (DiscardCard card)))
    Assert.Equal(InPile(PileId "personal:ada/discard"), zone (step played gm (DiscardCard card)) card)

[<Fact>]
let ``the GM reveals the encounter card and a new reveal replaces it (AV-029)`` () =
    let events = step (started [ ada ]) gm (StartEncounter "Ambush")
    let encounter = (state events).ActiveEncounter.Value
    let first = (state events).Encounters[encounter].Card.Value
    Assert.Equal(InPlay, zone events first.Id)
    let second = step events gm (RevealEncounterCard(PileId "encounter"))
    let next = (state second).Encounters[encounter].Card.Value
    Assert.NotEqual(first.Id, next.Id)
    Assert.Equal(InPlay, zone second next.Id)
    Assert.Equal(InPile(PileId "encounter/discard"), zone second first.Id)

[<Fact>]
let ``revealing is the GM's, needs an encounter and the encounter deck`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RevealEncounterCard(PileId "encounter"))))
    let encounter = step events gm (StartEncounter "Ambush")
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run encounter ada (RevealEncounterCard(PileId "encounter"))))
    Assert.Equal(RejectionCode.wrongSourceZone, refusalCode (run (dealt [ ada ] |> fun e -> step e gm (StartEncounter "x")) gm (RevealEncounterCard(PileId "personal:ada"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run encounter gm (RevealEncounterCard(PileId "ghost"))))

[<Fact>]
let ``offers are not part of the pilot`` () =
    let events = started [ ada ]
    Assert.Equal("AEVOR.NOT_IMPLEMENTED", refusalCode (run events gm (KeepOffered(OfferId "o", []))))
