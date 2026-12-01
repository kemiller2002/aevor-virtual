/// Several devices against the HTTP host and a real store (AV-043..AV-048,
/// AV-077, AV-115, AV-157): the first playable milestone's synchronization
/// scenarios (docs/acceptance/FIRST-PLAYABLE.md M4, M7, M8).
module Aevor.Persistence.Tests.MultiClientTests

open System
open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Session
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private drawsToHands (events: ProjectedEvent list) =
    events
    |> List.choose (fun e ->
        match e.Event with
        | Some(CardMoved(copy, InPile pile, InHand seat)) when pile = TestRules.sharedDeck -> Some(copy.Id, seat)
        | _ -> None)

let private all (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``concurrent draws of the last card give it to exactly one seat (AV-027, AV-047, M4)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo"; "Cy"; "Di" ]
    // The shared pile holds one copy; four phones reach for it at once.
    let replies =
        players
        |> List.map (fun p -> async { return p.Submit(CommandId(Guid.NewGuid()), TestRules.sharedDraw) })
        |> Async.Parallel
        |> Async.RunSynchronously

    Assert.All(replies, fun r -> Assert.Contains(r.Status, [ 200; 422 ]))
    let winners = players |> List.filter (fun p -> (all p |> drawsToHands).Length = 1)
    Assert.Equal<int>(1, winners.Length)
    Assert.Equal<int>(1, all gm |> drawsToHands |> List.length)
    let sequences = all gm |> List.map (fun e -> Sequence.value e.Sequence)
    Assert.Equal<int64 list>([ 1L .. int64 sequences.Length ], sequences)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a duplicate command acts once and returns the original outcome (AV-019, AV-115)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let _, players, _ = table server [ "Ada" ]
    let ada = List.head players
    let id = CommandId(Guid.NewGuid())
    let roll = RollDice { Expression = { Groups = [ { Count = 3; Sides = 6 } ]; Modifier = 0; Operation = None }; Audience = Table; ManualFaces = None; Preset = None }
    let first = ada.Submit(id, roll)
    let second = ada.Submit(id, roll)
    Assert.Equal(200, first.Status)
    Assert.Equal(first.Body, second.Body)
    Assert.Equal<int>(1, all ada |> List.filter (fun e -> e.CausedBy = id) |> List.length)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``an interrupted spend that never committed applies once when retried by id (AV-046, AV-126)`` (backend: Backend) =
    use s = stores backend
    let mutable down = false

    let flaky (store: EventStore) =
        { store with
            Append =
                fun room expected command decided ->
                    if down then
                        async { return raise (IO.IOException "connection refused") }
                    else
                        store.Append room expected command decided }

    use server = new Server(s, flaky)
    let _, players, _ = table server [ "Ada" ]
    let ada = List.head players
    let id = CommandId(Guid.NewGuid())
    let spend = AdjustResource(character ada, "resolve", -1)
    down <- true
    let failed = ada.Submit(id, spend)
    Assert.Equal(503, failed.Status)
    Assert.Equal(Faults.PersistenceUnavailable, (decode<Wire.Problem> failed).Code)
    Assert.Equal(404, (ada.Outcome id).Status)
    down <- false
    accepted (decode<CommandOutcome> (ada.Submit(id, spend))) |> ignore
    accepted (decode<CommandOutcome> (ada.Submit(id, spend))) |> ignore
    Assert.Equal<int>(1, all ada |> List.filter (fun e -> e.CausedBy = id) |> List.length)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a lost acknowledgement is resolved by the original id (AV-046, AV-157, M8)`` (backend: Backend) =
    use s = stores backend
    let mutable lose = false

    let lossy (store: EventStore) =
        { store with
            Append =
                fun room expected command decided ->
                    async {
                        let! result = store.Append room expected command decided

                        if lose then
                            return raise (TimeoutException "Ada spent her last Resolve")
                        else
                            return result
                    } }

    use server = new Server(s, lossy)
    let _, players, _ = table server [ "Ada" ]
    let ada = List.head players
    let id = CommandId(Guid.NewGuid())
    let spend = AdjustResource(character ada, "resolve", -1)
    let client = ClientSync.start ada.Room |> ClientSync.submitted id
    lose <- true
    let lost = ada.Submit(id, spend)
    lose <- false
    Assert.Equal(503, lost.Status)
    Assert.Equal(Faults.CommitOutcomeUnknown, (decode<Wire.Problem> lost).Code)
    Assert.DoesNotContain("Resolve", lost.Body)
    let unknown = ClientSync.disconnected client
    Assert.False(ClientSync.canSubmitSharedAction unknown)
    // The device asks for the outcome of the same id; it never resubmits under a new one.
    let outcome = decode<CommandOutcome> (ada.Outcome id)
    Assert.Equal<CommandId list>([ id ], ClientSync.unresolved unknown)
    let back = ClientSync.reconnected unknown |> ClientSync.answered id outcome
    Assert.False(ClientSync.canSubmitSharedAction back, "not before catching up")
    let caught = ClientSync.applyCatchUp (decode<CatchUpResponse> (ada.Events back.Cursor.After)) back
    let resolved = ClientSync.applyCatchUp (decode<CatchUpResponse> (ada.Events caught.Cursor.After)) caught
    Assert.True(ClientSync.canSubmitSharedAction resolved)
    Assert.Equal(ada.Submit(id, spend).Body, Codec.encode outcome)
    Assert.Equal<int>(1, all ada |> List.filter (fun e -> e.CausedBy = id) |> List.length)
    Assert.DoesNotContain(server.Logs, fun line -> line.Contains "Resolve")

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a device that missed events catches up from its cursor, in the same order (AV-045, AV-048, M7)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    let synced = ClientSync.applyCatchUp (decode<CatchUpResponse> (bo.Events Sequence.zero)) (ClientSync.start bo.Room)
    let asleep = ClientSync.disconnected synced
    // Bo's phone locks while the table plays on.
    for _ in 1..5 do
        ada.Command(roll Table) |> accepted |> ignore

    gm.Command(roll GameMasters) |> accepted |> ignore

    let rec pages (client: ClientSync) =
        let page = decode<CatchUpResponse> (bo.Events(client.Cursor.After, 2))
        let next = ClientSync.applyCatchUp page client
        if page.Events.IsEmpty then next else pages next

    let back = pages (ClientSync.reconnected asleep)
    Assert.True(ClientSync.canSubmitSharedAction back)
    let reference = all ada
    Assert.Equal<int64 list>(reference |> List.map (fun e -> Sequence.value e.Sequence), back.Applied |> List.map (fun e -> Sequence.value e.Sequence))
    Assert.Equal<RoomEvent option list>(reference |> List.map _.Event, back.Applied |> List.map _.Event)
    // A repeated page changes nothing.
    let again = ClientSync.applyCatchUp (decode<CatchUpResponse> (bo.Events Sequence.zero)) back
    Assert.Equal<int>(back.Applied.Length, again.Applied.Length)
