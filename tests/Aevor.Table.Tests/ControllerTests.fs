module Aevor.Table.Tests.ControllerTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private room revision =
    let events = startedOn revision [ ada; ben ]
    let events = step events gm (TriggerDraws(OpeningDeal, "o"))
    let events = step events gm (AddCharacter("Mara", Some ada))
    events, (state events).Characters.Keys |> Seq.head

let private hand events seat = TableState.hand seat (state events) |> List.sort

[<Fact>]
let ``a GM hands a character to another seat and the new controller keeps their hand by default (AV-109)`` () =
    let events, c = room Presets.starterRevision
    let before = hand events ben
    let changed = step events gm (ChangeController(c, ben))
    Assert.Equal(Some ben, (state changed).Characters[c].Owner)
    Assert.Contains(added events changed, fun (e: EventEnvelope) -> e.Event = ControllerChanged(c, Some ada, ben))
    Assert.Equal<CardCopyId list>(before, hand changed ben)

[<Fact>]
let ``a redeal policy returns the new controller's hand and deals the opening hand afresh (AV-109)`` () =
    let events, c = room redealController.Revision
    let old = hand events ben
    let changed = step events gm (ChangeController(c, ben))
    let fresh = hand changed ben
    Assert.Equal(3, fresh.Length)
    Assert.Empty(fresh |> List.filter (fun x -> List.contains x old))
    Assert.Equal(3, TableState.order (PileId "personal:ben/discard") (state changed) |> List.length)

[<Fact>]
let ``redealing twice in a row stays unique and deals each time`` () =
    let events, c = room redealController.Revision
    let once = step events gm (ChangeController(c, ben))
    let back = step once gm (ChangeController(c, ada))
    Assert.Equal(3, (hand back ada).Length)
    Assert.Equal(Some ada, (state back).Characters[c].Owner)

[<Fact>]
let ``changing controller is the GM's, for a seated player, to someone else`` () =
    let events, c = room Presets.starterRevision
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (ChangeController(c, ben))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (ChangeController(c, ada))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (ChangeController(c, SeatId "ghost"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (ChangeController(c, gm))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (ChangeController(EntityId "ghost", ben))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step events gm PauseSession) gm (ChangeController(c, ben))))

[<Fact>]
let ``the new controller can operate the character and the old one cannot`` () =
    let events, c = room Presets.starterRevision
    let changed = step events gm (ChangeController(c, ben))
    Assert.True((run changed ben (AdjustResource(c, "resolve", -1))).IsOk)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run changed ada (AdjustResource(c, "resolve", -1))))
