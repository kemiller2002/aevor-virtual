/// Multi-client behaviour against the in-memory store (AV-077: room behaviour
/// covered by multi-client integration tests). EQ-090 extends this to the
/// PostgreSQL store and real transport.
module Aevor.Session.Tests.MultiClientTests

open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Session
open Aevor.Session.Tests.Fixture

let private sync (h: Harness) (who: Viewer) (client: ClientSync) =
    let page (c: ClientSync) = Projection.catchUp who c.Cursor 50 (events h)
    let caught = ClientSync.applyCatchUp (page client) (ClientSync.reconnected client)
    // A second, empty page confirms the client is caught up.
    ClientSync.applyCatchUp (page caught) caught

[<Fact>]
let ``every client sees the same public events in the same order (AV-043)`` () =
    let h = started ()
    let adaView = viewer ada [ Player ]
    let boView = viewer bo [ Player ]

    for e in [ envelope ada (roll Table); envelope bo (roll Table); envelope gm (roll GameMasters) ] do
        submit h e |> ignore

    let a = sync h adaView (ClientSync.start room)
    let b = sync h boView (ClientSync.start room)
    let order (c: ClientSync) = c.Applied |> List.map (fun e -> Sequence.value e.Sequence)
    Assert.Equal<int64 list>(order a, order b)
    Assert.Equal(a.Cursor, b.Cursor)
    let publicEvents (c: ClientSync) = c.Applied |> List.choose (fun e -> e.Event)
    Assert.Equal<RoomEvent list>(publicEvents a, publicEvents b)

[<Fact>]
let ``a lost acknowledgement is resolved by the original id, not a resubmission (AV-046, AV-126)`` () =
    let h = started ()
    let command = envelope ada (roll Table)
    let client = ClientSync.start room |> ClientSync.submitted command.CommandId
    // The server commits, but the device loses the response.
    submit h command |> ignore
    let offline = ClientSync.disconnected client
    Assert.False(ClientSync.canSubmitSharedAction offline)
    Assert.True((offline.Submissions[command.CommandId] = Unknown))
    // On reconnect the client catches up; the event confirms the same id once.
    let back = sync h (viewer ada [ Player ]) offline
    match back.Submissions[command.CommandId] with
    | Confirmed _ -> ()
    | other -> failwith $"{other}"
    Assert.True(ClientSync.canSubmitSharedAction back)
    let caused = back.Applied |> List.filter (fun e -> e.CausedBy = command.CommandId)
    Assert.Equal<int>(1, caused.Length)

[<Fact>]
let ``a repeated catch-up page is harmless`` () =
    let h = started ()
    let who = viewer ada [ Player ]
    let once = sync h who (ClientSync.start room)
    let response = Projection.catchUp who (Cursor.start room) 50 (events h)
    let twice = ClientSync.applyCatchUp response once
    Assert.Equal<int>(once.Applied.Length, twice.Applied.Length)
