/// Client synchronization semantics (src/engine/ClientSync.fs, co-owned with
/// EQ-088): pending, confirmed, refused, unknown; reconnect and reconcile
/// before play; offline records (AV-046, AV-048, AV-124..AV-129).
module Aevor.Session.Tests.ClientSyncTests

open System
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Session
open Aevor.Session.Tests.Fixture

let private page (h: Harness) seat (sync: ClientSync) =
    Projection.catchUp (viewer seat [ Player ]) sync.Cursor 50 (events h)

let private live (h: Harness) seat =
    let c = ClientSync.start room |> ClientSync.reconnected
    let c = ClientSync.applyCatchUp (page h seat c) c
    ClientSync.applyCatchUp (page h seat c) c

[<Fact>]
let ``play waits until a reconnected client has caught up (AV-048, AV-127)`` () =
    let h = started ()
    let client = live h ada
    Assert.True(ClientSync.canSubmitSharedAction client)
    let asleep = ClientSync.disconnected client
    submit h (envelope bo (roll Table)) |> ignore
    let back = ClientSync.reconnected asleep
    Assert.False(ClientSync.canSubmitSharedAction back)
    let partly = ClientSync.applyCatchUp (page h ada back) back
    Assert.False(ClientSync.canSubmitSharedAction partly, "a page with events is not yet the end")
    let caught = ClientSync.applyCatchUp (page h ada partly) partly
    Assert.True(ClientSync.canSubmitSharedAction caught)

[<Fact>]
let ``an unknown submission blocks play until its outcome is known; never-decided returns to pending (AV-126)`` () =
    let h = started ()
    let id = CommandId(Guid.NewGuid())
    let client = live h ada |> ClientSync.submitted id |> ClientSync.disconnected |> ClientSync.reconnected
    let caught = ClientSync.applyCatchUp (page h ada client) client
    Assert.Equal<CommandId list>([ id ], ClientSync.unresolved caught)
    Assert.False(ClientSync.canSubmitSharedAction caught)
    let pending = ClientSync.notDecided id caught
    Assert.Equal(Some Pending, pending.Submissions.TryFind id)
    Assert.True(ClientSync.canSubmitSharedAction pending)
    let refused = Rejected { Code = RejectionCode.roomPaused; Explanation = "Paused."; Current = Sequence 4L }
    Assert.Equal(Some(Refused { Code = RejectionCode.roomPaused; Explanation = "Paused."; Current = Sequence 4L }), (ClientSync.answered id refused pending).Submissions.TryFind id)

[<Fact>]
let ``a snapshot replaces the view; a revoked seat's cache is discarded (AV-127)`` () =
    let h = started ()
    submit h (envelope ada (roll (Seats(set [ ada ])))) |> ignore
    let snapshot = Reads.snapshot h.Checkpoints h.Store (access ada 1) |> Async.RunSynchronously

    match snapshot with
    | Ok s ->
        let restored = ClientSync.applySnapshot s (ClientSync.start room)
        Assert.Equal(s.Cursor, restored.Cursor)
        Assert.Equal<int>(s.View.Length, restored.Applied.Length)
        let gone = ClientSync.revoked restored
        Assert.Empty(gone.Applied)
        Assert.Equal(Cursor.start room, gone.Cursor)
    | Error e -> failwith $"{e}"

[<Fact>]
let ``the offline record round-trips with its cursor and unresolved ids; bad records are refused (AV-124, AV-129)`` () =
    let h = started ()
    let id = CommandId(Guid.NewGuid())
    let client = live h ada |> ClientSync.submitted id |> ClientSync.disconnected
    let record = ClientSync.toOffline client

    // Through the codec, as the kernel stores it.
    let stored =
        match Codec.decode<Snapshot<OfflineView>> (Codec.encode record) with
        | Ok r -> r
        | Error e -> failwith e

    match ClientSync.fromOffline room stored with
    | Ok cold ->
        Assert.False(cold.Connected)
        Assert.Equal(client.Cursor, cold.Cursor)
        Assert.Equal<ProjectedEvent list>(client.Applied, cold.Applied)
        Assert.Equal<CommandId list>([ id ], ClientSync.unresolved cold)
        Assert.False(ClientSync.canSubmitSharedAction cold)
    | Error e -> failwith e

    Assert.True((ClientSync.fromOffline room { stored with SchemaVersion = 99 }).IsError)
    Assert.True((ClientSync.fromOffline (RoomId "other") stored).IsError)
    Assert.True((ClientSync.fromOffline room { stored with Cursor = { stored.Cursor with After = Sequence 999L } }).IsError)
    Assert.Equal("aevor/room-1/ada", ClientSync.offlineKey room ada)
