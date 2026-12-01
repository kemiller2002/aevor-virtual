module Aevor.Session.Tests.ItemPipelineTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Session
open Aevor.Session.Tests.Fixture
open Aevor.Tests

let private coin = CardDefinitionId "universal-4"

let private itemful = { TestRules.package with Revision = { TestRules.revision with Revision = 7 }; Items = [] }

let private withItems (h: Harness) =
    let catalog r = if r = itemful.Revision then Some itemful else TestRules.catalog r
    { h with Deps = { h.Deps with Decide = Decider.decideWith catalog } }

/// A started room under the item package with a GM, Ada and Bo, each of the
/// players holding a character; Ada's holds `quantity` coins.
let private table (quantity: int) =
    let h = harness () |> withItems

    for e in
        [ envelope gm (CreateRoom("Night", itemful.Revision, None))
          envelope ada (ClaimSeat "Ada")
          envelope bo (ClaimSeat "Bo") ] do
        admit h e |> ignore

    submit h (envelope gm StartSession) |> ignore
    let a = character h ada
    let b = character h bo
    submit h (envelope gm (GrantPossession(a, coin, quantity, None))) |> ignore

    let id =
        events h |> List.pick (fun e -> match e.Event with PossessionGranted(f, _) -> Some f.Item | _ -> None)

    h, a, b, id

let private units (h: Harness) id holder =
    ItemLedger.units (Decider.fold (events h)).Items[id] holder

let private accounted (h: Harness) id issued =
    let items = (Decider.fold (events h)).Items
    Assert.Empty(ItemLedger.audit items)
    Assert.Equal(issued, items[id].Issued)

[<Fact>]
let ``a retried drop returns the original outcome and drops once (AV-019, AV-042)`` () =
    let h, a, _, id = table 5
    let drop = envelope ada (DropPossession(id, a, 2))
    let first = submit h drop
    let count = (events h).Length
    let second = submit h drop
    Assert.True((first = second))
    Assert.True(first.IsAccepted)
    Assert.Equal(count, (events h).Length)
    Assert.Equal(2, units h id InScene)
    Assert.Equal(3, units h id (HeldBy a))
    accounted h id 5

[<Fact>]
let ``a drop and a transfer racing for the same units: exactly one is committed, the other is refused with a typed code (AV-042, AV-047)`` () =
    for round in 1..8 do
        let h, a, b, id = table 3
        let drop = envelope ada (DropPossession(id, a, 3))
        let transfer = envelope ada (TransferPossession(id, a, b, 3))

        let outcomes =
            [ drop; transfer ]
            |> List.map (fun e -> async { return submit h e })
            |> Async.Parallel
            |> Async.RunSynchronously
            |> List.ofArray

        let accepted = outcomes |> List.filter _.IsAccepted
        Assert.Single accepted |> ignore

        match outcomes |> List.find _.IsRejected with
        | Rejected r -> Assert.Equal(RejectionCode.itemUnavailable, r.Code)
        | Accepted _ -> failwith "unreachable"

        // The committed order names the winner: the one item event in the log.
        let winner =
            events h
            |> List.choose (fun e -> match e.Event with PossessionDropped _ -> Some "drop" | PossessionTransferred _ -> Some "transfer" | _ -> None)
            |> List.exactlyOne

        Assert.Equal((if units h id InScene = 3 then "drop" else "transfer"), winner)
        Assert.Equal(3, units h id InScene + units h id (HeldBy b))
        Assert.Equal(0, units h id (HeldBy a))
        accounted h id 3

[<Fact>]
let ``a drop by another seat is refused before the item is touched (AV-060, AV-042)`` () =
    let h, a, _, id = table 2

    match submit h (envelope bo (DropPossession(id, a, 1))) with
    | Rejected r -> Assert.Equal(RejectionCode.notAuthorized, r.Code)
    | Accepted _ -> failwith "accepted"

    accounted h id 2
    Assert.Equal(2, units h id (HeldBy a))

[<Fact>]
let ``a grant is projected to its owner and the game master only, a drop to the whole table (AV-061, AV-042)`` () =
    let h, a, _, id = table 2
    submit h (envelope ada (DropPossession(id, a, 1))) |> ignore
    let granted = events h |> List.find (fun e -> match e.Event with PossessionGranted _ -> true | _ -> false)
    let dropped = events h |> List.find (fun e -> match e.Event with PossessionDropped _ -> true | _ -> false)
    let project seat roles e = Projection.project (viewer seat roles) e

    Assert.True((project ada [ Player ] granted).Event.IsSome)
    Assert.True((project gm [ GameMaster ] granted).Event.IsSome)
    let hidden = project bo [ Player ] granted
    Assert.True(hidden.Event.IsNone)
    Assert.DoesNotContain("universal-4", Codec.encode hidden)
    // Everyone who can see the scene sees what lies in it, with its definition.
    Assert.True((project bo [ Player ] dropped).Event.IsSome)
    Assert.True((project bo [ Observer ] dropped).Event.IsSome)
