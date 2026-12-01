module Aevor.Table.Tests.ItemDropTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private lantern = CardDefinitionId "universal-1" // undroppable
let private rope = CardDefinitionId "universal-2" // untransferable, named conditions
let private key = CardDefinitionId "universal-3" // only a game master recovers it
let private coin = CardDefinitionId "universal-4" // unrestricted

let private charactersOf events =
    let s = state events
    let by seat = s.Characters.Values |> Seq.find (fun c -> c.Owner = Some seat) |> _.Id
    by ada, by ben

/// Two players with a character each, a scene location and an active session.
let private table () =
    let events = startedOn itemful.Revision [ ada; ben ]
    let events = step events gm (AddCharacter("Mara", Some ada))
    let events = step events gm (AddCharacter("Tomas", Some ben))
    let events = step events gm (UpdateScene(Location, "The ferry landing"))
    let a, b = charactersOf events
    events, a, b

let private grant events entity card quantity =
    let after = step events gm (GrantPossession(entity, card, quantity, None))

    let id =
        (added events after |> List.pick (fun e -> match e.Event with PossessionGranted(f, _) -> Some f.Item | _ -> None))

    after, id

let private held events entity id = ItemLedger.heldBy entity (state events).Items[id]
let private inScene events id = ItemLedger.units (state events).Items[id] InScene

[<Fact>]
let ``a game master grants a stack with a quantity and a condition the package names (AV-042)`` () =
    let events, a, _ = table ()
    let after = step events gm (GrantPossession(a, rope, 5, Some "worn"))
    let granted = added events after |> List.exactlyOne
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), granted.Audience)
    Assert.Equal<CardDefinitionId list>([ rope ], (state after).Characters[a].Possessions)
    for command, why in
        [ GrantPossession(a, rope, 1, Some "burning"), "a condition the package does not name"
          GrantPossession(a, rope, 0, None), "no units"
          GrantPossession(a, CardDefinitionId "nothing", 1, None), "an undefined card"
          GrantPossession(EntityId "ghost", rope, 1, None), "no such character" ] do
        Assert.True((run events gm command |> Result.isError), why)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (GrantPossession(a, coin, 1, None))))

[<Fact>]
let ``a partial stack drop moves only the units named into the scene and every unit is accounted for (AV-042)`` () =
    let events, a, _ = table ()
    let stacked, id = grant events a coin 5
    let after = step stacked ada (DropPossession(id, a, 2))
    Assert.Equal(3, held after a id)
    Assert.Equal(2, inScene after id)
    accounted after [ id, 5 ]
    // The item keeps its identity and gains a history entry; it is the same stack.
    let record = (state after).Items[id]
    Assert.Equal<string list>([ "granted"; "dropped" ], record.History |> List.map _.Kind)
    Assert.Equal<CardDefinitionId list>([ coin ], (state after).Characters[a].Possessions)
    // Dropping the rest leaves the character without it.
    let rest = step after ada (DropPossession(id, a, 3))
    Assert.Equal<CardDefinitionId list>([], (state rest).Characters[a].Possessions)
    Assert.Equal(5, inScene rest id)
    accounted rest [ id, 5 ]

[<Fact>]
let ``the destination is the current scene and the event says where (AV-042, AV-144)`` () =
    let events, a, _ = table ()
    let stacked, id = grant events a coin 1
    let after = step stacked ada (DropPossession(id, a, 1))
    match (added stacked after |> List.exactlyOne).Event with
    | PossessionDropped(fact, from, by, scene) ->
        Assert.Equal(id, fact.Item)
        Assert.Equal(coin, fact.Definition)
        Assert.Equal(a, from)
        Assert.Equal(ada, by)
        Assert.Equal(Some "The ferry landing", scene)
    | other -> failwith $"{other}"

[<Fact>]
let ``a dropped item is visible to whoever can see the scene, a held one only to its owner and the game masters (AV-042, AV-061, AV-144)`` () =
    let events, a, _ = table ()
    let stacked, id = grant events a coin 1
    let granted = added events stacked |> List.exactlyOne
    Assert.False(Audience.admits { Seat = ben; Roles = set [ Player ] } granted.Audience)
    let dropped = step stacked ada (DropPossession(id, a, 1))
    let drop = added stacked dropped |> List.exactlyOne
    // The scene is a Table event (UpdateScene), so a drop reaches players, observers and game masters alike.
    Assert.Equal(Table, drop.Audience)
    for roles in [ [ Player ]; [ Observer ]; [ GameMaster ] ] do
        Assert.True(Audience.admits { Seat = ben; Roles = set roles } drop.Audience)

[<Fact>]
let ``another player's item cannot be dropped, and nothing is said about it (AV-060)`` () =
    let events, a, b = table ()
    let stacked, id = grant events a coin 3
    // Ben names Ada's character, or his own character with Ada's item: both refused, nothing moves.
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run stacked ben (DropPossession(id, a, 1))))
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run stacked ben (DropPossession(id, b, 1))))
    // A game master does not drop for a player either.
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run stacked gm (DropPossession(id, a, 1))))
    accounted stacked [ id, 3 ]

[<Fact>]
let ``a restricted item is refused with its own code and stays where it is (AV-042, AV-008)`` () =
    let events, a, _ = table ()
    let stacked, id = grant events a lantern 1
    Assert.Equal(RejectionCode.itemRestricted, refusalCode (run stacked ada (DropPossession(id, a, 1))))
    Assert.Equal(1, held stacked a id)
    accounted stacked [ id, 1 ]

[<Fact>]
let ``quantity is validated and a repeat finds the units gone (AV-042)`` () =
    let events, a, _ = table ()
    let stacked, id = grant events a coin 2
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run stacked ada (DropPossession(id, a, 0))))
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run stacked ada (DropPossession(id, a, 3))))
    let once = step stacked ada (DropPossession(id, a, 2))
    // The same request again (a double tap that got a new command id) drops nothing.
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run once ada (DropPossession(id, a, 2))))
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run once ada (DropPossession(ItemId "nothing", a, 1))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step stacked gm PauseSession) ada (DropPossession(id, a, 1))))
    accounted once [ id, 2 ]

[<Fact>]
let ``a transfer and a drop of the same units: whichever is decided first wins, the other is refused, no unit is lost or made (AV-042)`` () =
    let events, a, b = table ()
    let stacked, id = grant events a coin 3
    let drop = DropPossession(id, a, 3)
    let transfer = TransferPossession(id, a, b, 3)

    let dropFirst = step stacked ada drop
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run dropFirst ada transfer))
    Assert.Equal(3, inScene dropFirst id)
    accounted dropFirst [ id, 3 ]

    let transferFirst = step stacked ada transfer
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run transferFirst ada drop))
    Assert.Equal(3, held transferFirst b id)
    accounted transferFirst [ id, 3 ]

[<Fact>]
let ``transfers move units between characters, honour the package, and reach only the two owners and the game masters (AV-042, AV-061)`` () =
    let events, a, b = table ()
    let stacked, id = grant events a coin 4
    let moved = step stacked ada (TransferPossession(id, a, b, 1))
    Assert.Equal(3, held moved a id)
    Assert.Equal(1, held moved b id)
    Assert.Equal(SeatsAndGameMasters(set [ ada; ben ]), (added stacked moved |> List.exactlyOne).Audience)
    accounted moved [ id, 4 ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run moved ben (TransferPossession(id, a, b, 1))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run moved ada (TransferPossession(id, a, a, 1))))
    let bound, ropeId = grant moved a rope 1
    Assert.Equal(RejectionCode.itemRestricted, refusalCode (run bound ada (TransferPossession(ropeId, a, b, 1))))
    accounted bound [ id, 4; ropeId, 1 ]

[<Fact>]
let ``a dropped item can be recovered where the package allows; until then it stays out of a character's hands (AV-042)`` () =
    let events, a, b = table ()
    let stacked, id = grant events a coin 2
    let dropped = step stacked ada (DropPossession(id, a, 2))
    Assert.Empty((state dropped).Characters[a].Possessions)
    // Another player takes it only into their own character; recovery is not theft from the scene.
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run dropped ben (RecoverPossession(id, 1, a))))
    let taken = step dropped ben (RecoverPossession(id, 1, b))
    Assert.Equal(1, held taken b id)
    Assert.Equal(1, inScene taken id)
    Assert.Equal(Table, (added dropped taken |> List.exactlyOne).Audience)
    Assert.Equal(RejectionCode.itemUnavailable, refusalCode (run taken ben (RecoverPossession(id, 2, b))))
    accounted taken [ id, 2 ]
    // A game master may put units into any character's hands.
    let given = step taken gm (RecoverPossession(id, 1, a))
    Assert.Equal(0, inScene given id)
    accounted given [ id, 2 ]

[<Fact>]
let ``a package can leave recovery to the game master (AV-042, AV-008)`` () =
    let events, a, _ = table ()
    let stacked, id = grant events a key 1
    let dropped = step stacked ada (DropPossession(id, a, 1))
    Assert.Equal(RejectionCode.itemRestricted, refusalCode (run dropped ada (RecoverPossession(id, 1, a))))
    let back = step dropped gm (RecoverPossession(id, 1, a))
    Assert.Equal(1, held back a id)
    accounted back [ id, 1 ]

[<Fact>]
let ``a character's item left in the scene is not in what the carry-over lists, only what it holds is (AV-042)`` () =
    let events, a, _ = table ()
    let stacked, id = grant events a coin 2
    let dropped = step stacked ada (DropPossession(id, a, 2))
    Assert.Empty((state dropped).Characters[a].Possessions)
    let recovered = step dropped gm (RecoverPossession(id, 1, a))
    Assert.Equal<CardDefinitionId list>([ coin ], (state recovered).Characters[a].Possessions)
    accounted recovered [ id, 2 ]

[<Fact>]
let ``a legacy grant and a stack grant live side by side and a take-away retires every unit held (AV-042, AV-080)`` () =
    let events, a, _ = table ()
    let stacked, id = grant events a coin 3
    let taken = step stacked gm (ChangePossession(a, coin, false))
    Assert.Equal(3, ItemLedger.units (state taken).Items[id] Retired)
    Assert.Empty((state taken).Characters[a].Possessions)
    accounted taken [ id, 3 ]
