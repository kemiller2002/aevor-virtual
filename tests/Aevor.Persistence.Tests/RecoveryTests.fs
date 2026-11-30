/// Pause, restart and restore (AV-049, AV-079, AV-119..AV-122, AV-158;
/// FIRST-PLAYABLE M8).
module Aevor.Persistence.Tests.RecoveryTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Session
open Aevor.Persistence
open Aevor.Server
open Aevor.Persistence.Tests.Harness

let private run a = Async.RunSynchronously a

let private hands (state: TableState) =
    state.Cards |> Map.toList |> List.map (fun (id, (_, zone)) -> id, zone)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``the table survives a server restart: pause, close everything, restart, resume (AV-049, AV-119, AV-120, AV-122)`` (backend: Backend) =
    use s = stores backend
    let credentials, room, before =
        use server = new Server(s)
        let gm, players, created = table server [ "Ada" ]
        gm.Command(Shuffle(PileId "deck")) |> accepted |> ignore
        players[0].Command(DrawCards(None, PileId "deck", 1)) |> accepted |> ignore
        let paused = gm.Command PauseSession |> accepted
        // The pause is confirmed with the session name and the last saved time.
        let status = decode<RoomStatus> (gm.Send(HttpMethod.Get, gm.RoomPath "/status"))
        Assert.Equal("Night one", status.Name)
        Assert.Equal(Paused, status.State)
        Assert.Equal(paused.Last, status.Sequence)
        Assert.True(status.LastSaved.IsSome)
        // A concurrent play after the boundary is refused visibly.
        let late = players[0].Command(roll Table)
        Assert.True(late.IsRejected)
        let state = Checkpoints.load Checkpoints.none s.Events created.Room |> run
        (gm.Credential, players[0].Credential, players[0].Seat), created.Room, state

    // Every browser closed, the process gone: a new server over the same database.
    use server = new Server(s)
    use gm = new Device(server)
    use ada = new Device(server)
    gm.Room <- room
    ada.Room <- room
    let gmCredential, adaCredential, adaSeat = credentials
    gm.Credential <- gmCredential
    ada.Credential <- adaCredential
    ada.Seat <- adaSeat
    let resumable = decode<RoomStatus list> (gm.Send(HttpMethod.Post, "/api/resumable", Codec.encode ({ Credentials = [ gm.Credential; ada.Credential ] }: Wire.Resumable)))
    Assert.Equal<RoomId list>([ room ], resumable |> List.map _.Room)
    let restored = Checkpoints.load s.Checkpoints s.Events room |> run
    Assert.Equal(before, restored)
    Assert.Equal<(CardCopyId * Zone) list>(hands before, hands restored)
    gm.Command ResumeSession |> accepted |> ignore
    ada.Command(DrawCards(None, PileId "deck", 1)) |> accepted |> ignore
    let now = Checkpoints.load Checkpoints.none s.Events room |> run
    Assert.Equal<int>(2, now.Cards |> Map.filter (fun _ (_, z) -> z = InHand ada.Seat) |> Map.count)

[<Fact>]
let ``a room restored from backup resumes, and its outstanding draw resolves exactly once (AV-079, AV-158)`` () =
    match Postgres.connection with
    | None -> Assert.False(Postgres.required, "AEVOR_REQUIRE_POSTGRES is set but AEVOR_TEST_DATABASE is not")
    | Some _ ->
        use original = stores Postgres
        let backup, credentials, room, drawId, before =
            use server = new Server(original)
            let gm, players, created = table server [ "Ada" ]
            gm.Command(Shuffle(PileId "deck")) |> accepted |> ignore
            gm.Command(roll GameMasters) |> accepted |> ignore
            // Ada's draw is outstanding: the GM pauses before it is sent.
            gm.Command PauseSession |> accepted |> ignore
            let backup = Backup.export (Option.get original.Database).Source created.Room |> run
            let state = Checkpoints.load Checkpoints.none original.Events created.Room |> run
            backup, (gm.Credential, players[0].Credential, players[0].Seat), created.Room, System.Guid.NewGuid(), state

        use restored = stores Postgres
        let source = (Option.get restored.Database).Source
        Assert.Equal(Ok room, Backup.restore source backup |> run)
        Assert.True((Backup.restore source backup |> run).IsError, "a second restore of the same room is refused")
        Assert.True((Backup.restore source "{\"format\":\"other\"}" |> run).IsError)
        Assert.Equal(before, Checkpoints.load restored.Checkpoints restored.Events room |> run)

        use server = new Server(restored)
        use gm = new Device(server)
        use ada = new Device(server)
        gm.Room <- room
        ada.Room <- room
        let gmCredential, adaCredential, adaSeat = credentials
        gm.Credential <- gmCredential
        ada.Credential <- adaCredential
        ada.Seat <- adaSeat
        gm.Command ResumeSession |> accepted |> ignore
        let id = CommandId drawId
        let first = ada.Submit(id, DrawCards(None, PileId "deck", 1))
        let retry = ada.Submit(id, DrawCards(None, PileId "deck", 1))
        Assert.Equal(first.Body, retry.Body)
        let state = Checkpoints.load Checkpoints.none restored.Events room |> run
        Assert.Equal<int>(1, state.Cards |> Map.filter (fun _ (_, z) -> z = InHand ada.Seat) |> Map.count)
