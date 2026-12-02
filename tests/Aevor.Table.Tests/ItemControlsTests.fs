module Aevor.Table.Tests.ItemControlsTests

// Item controls and the handoff, with every unit accounted for and its
// condition preserved (AV-042, DF-AEVOR-2026-0017 v1.1.0).

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private coin = CardDefinitionId "universal-4"
let private rope = CardDefinitionId "universal-2" // untransferable, conditions new/worn
let private key = CardDefinitionId "universal-3" // only a game master recovers it

let private table () =
    let events = startedOn carrying.Revision [ ada; ben; cy ]
    let events = step events gm (AddCharacter("Mara", Some ada))
    let events = step events gm (AddCharacter("Tomas", Some ben))
    let events = step events gm (AddCharacter("Iris", Some cy))
    let s = state events
    let by seat = s.Characters.Values |> Seq.find (fun c -> c.Owner = Some seat) |> _.Id
    events, by ada, by ben, by cy

let private grant events entity card quantity condition =
    let after = step events gm (GrantPossession(entity, card, quantity, condition))
    after, (added events after |> List.pick (fun e -> match e.Event with PossessionGranted(f, _) -> Some f.Item | _ -> None))

let private held events entity id = ItemLedger.heldBy entity (state events).Items[id]
let private condition events id = (state events).Items[id].Condition

[<Fact>]
let ``a partial stack transfer moves both ends together, keeps the condition and loses no unit (AV-042)`` () =
    let events, a, b, _ = table ()
    let stacked, id = grant events a coin 5 (Some "worn") |> fun (e, i) -> e, i
    let moved = step stacked ada (TransferPossession(id, a, b, 2))
    Assert.Equal(3, held moved a id)
    Assert.Equal(2, held moved b id)
    Assert.Equal(Some "worn", condition moved id)
    // One event moves both ends: there is never a state between them.
    Assert.Equal(1, added stacked moved |> List.length)
    accounted moved [ id, 5 ]
    // The receiver can pass it on, and the condition still holds.
    let onward = step moved ben (TransferPossession(id, b, a, 1))
    Assert.Equal(Some "worn", condition onward id)
    accounted onward [ id, 5 ]

[<Fact>]
let ``a dropped item is recovered by another character, with its identity and condition (AV-042)`` () =
    let events, a, b, _ = table ()
    let stacked, id = grant events a coin 3 (Some "worn")
    let dropped = step stacked ada (DropPossession(id, a, 3))
    let taken = step dropped ben (RecoverPossession(id, 2, b))
    Assert.Equal(2, held taken b id)
    Assert.Equal(1, ItemLedger.units (state taken).Items[id] InScene)
    Assert.Equal(Some "worn", condition taken id)
    accounted taken [ id, 3 ]
    // The item's history names who did what, in order.
    Assert.Equal<string list>([ "granted"; "dropped"; "recovered" ], (state taken).Items[id].History |> List.map _.Kind)

[<Fact>]
let ``a contested pickup is decided by committed order: one character gets the unit, the other is refused (AV-042)`` () =
    let events, a, b, c = table ()
    let stacked, id = grant events a coin 1 None
    let dropped = step stacked ada (DropPossession(id, a, 1))
    // Both Ben and Iris reach for the single unit on the same base state.
    let first = step dropped ben (RecoverPossession(id, 1, b))
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run first cy (RecoverPossession(id, 1, c))))
    Assert.Equal(1, held first b id)
    Assert.Equal(0, held first c id)
    accounted first [ id, 1 ]
    // In the other order, the other wins.
    let second = step dropped cy (RecoverPossession(id, 1, c))
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run second ben (RecoverPossession(id, 1, b))))
    accounted second [ id, 1 ]

[<Fact>]
let ``package permissions, custody and availability are checked before a unit moves (AV-042)`` () =
    let events, a, b, _ = table ()
    let stacked, rid = grant events a rope 1 (Some "new")
    // The rope may not be given away; a stranger may not move another's items; the unit must exist.
    Assert.Equal(RejectionCode.itemRestricted, refusalCode (run stacked ada (TransferPossession(rid, a, b, 1))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run stacked ben (TransferPossession(rid, a, b, 1))))
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run stacked ada (TransferPossession(rid, a, b, 2))))
    // The key may only come back to hands through a game master.
    let withKey, kid = grant events a key 1 None
    let dropped = step withKey ada (DropPossession(kid, a, 1))
    Assert.Equal(RejectionCode.itemRestricted, refusalCode (run dropped ben (RecoverPossession(kid, 1, b))))
    let back = step dropped gm (RecoverPossession(kid, 1, b))
    Assert.Equal(1, held back b kid)
    accounted back [ rid, 1; kid, 1 ]

[<Fact>]
let ``the game master grants a quantity in a condition the package names, and no other (AV-042)`` () =
    let events, a, _, _ = table ()
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (GrantPossession(a, rope, 2, Some "burning"))))
    let granted, id = grant events a rope 4 (Some "worn")
    Assert.Equal(4, held granted a id)
    Assert.Equal(Some "worn", condition granted id)
    accounted granted [ id, 4 ]

[<Fact>]
let ``a retried handoff finds the room already started and grants nothing twice, with the carried condition intact (AV-042)`` () =
    let events, a, _, _ = table ()
    let stacked, id = grant events a coin 4 (Some "worn")
    let after = step stacked gm (CommitHandoff [ a ])
    let handoff = (state after).Handoffs.Values |> Seq.exactlyOne |> _.Handoff
    let effects = (state after).HandoffEffects |> Map.toList |> List.map snd |> List.exactlyOne
    let created = step [] gm (CreateRoom("Night two", carrying.Revision, None))
    let started = step (step created gm (InitializeFromHandoff handoff)) gm (ApplyHandoffEffects effects)
    Assert.Equal(4, held started a id)
    Assert.Equal(Some "worn", condition started id)
    // The same initialization and application again, as a retry would send them, change nothing.
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run started gm (InitializeFromHandoff handoff)))
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run started gm (ApplyHandoffEffects effects)))
    accounted started [ id, 4 ]
