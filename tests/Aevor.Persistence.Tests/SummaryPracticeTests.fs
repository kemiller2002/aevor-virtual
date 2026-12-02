/// The GM-only session summary over HTTP and practice rooms kept out of
/// PostgreSQL (AV-067, AV-060, AV-138).
module Aevor.Persistence.Tests.SummaryPracticeTests

open System
open System.Net.Http
open Xunit
open Npgsql
open Aevor.Contracts
open Aevor.Session
open Aevor.Server
open Aevor.Research
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private get (device: Device) path = device.Send(HttpMethod.Get, device.RoomPath path)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``only a game master receives the session summary, built from the events it may see (AV-067, AV-060)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    gm.Command(roll GameMasters) |> accepted |> ignore
    ada.Command(RecordConsent { Scopes = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]; Experience = None }) |> accepted |> ignore
    ada.Command(FlagFriction Confusion) |> accepted |> ignore
    gm.Command(RecordRuling "The door gives way.") |> accepted |> ignore

    let summary = get gm "/summary"
    Assert.Equal(200, summary.Status)
    let built = decode<SessionSummary> summary
    Assert.Equal("Night one", built.Name)
    Assert.Equal(1, built.Flags.Length)
    Assert.Equal(1, built.Rulings.Length)
    // A player seat is refused, and learns nothing of the summary's content.
    for player in [ ada; bo ] do
        let refused = get player "/summary"
        Assert.Equal(403, refused.Status)
        Assert.DoesNotContain("The door gives way.", refused.Body)
    // A co-GM is a game master; revoking the role ends it.
    gm.Command(GrantRole(bo.Seat, CoGameMaster)) |> accepted |> ignore
    Assert.Equal(200, (get bo "/summary").Status)
    gm.Command(RevokeRole(bo.Seat, CoGameMaster)) |> accepted |> ignore
    Assert.Equal(403, (get bo "/summary").Status)
    // No credential, or another room's credential, is no access.
    use stranger = new Device(server)
    stranger.Room <- gm.Room
    Assert.Equal(401, (get stranger "/summary").Status)

let private practiceStores (durable: Stores) =
    { durable with
        Events = PracticeRouting.events (InMemoryEventStore.create now) durable.Events
        Checkpoints = PracticeRouting.checkpoints (Checkpoints.inMemory ()) durable.Checkpoints
        Access = PracticeRouting.access (InMemoryAccessStore.create ()) durable.Access }

let private newPractice (gm: Device) =
    let reply = gm.Send(HttpMethod.Post, "/api/practice", Codec.encode ({ Name = "Try it"; Rules = Some rules; DisplayName = None }: Wire.CreateRoom))
    let created = decode<Wire.RoomCreated> reply
    gm.Room <- created.Room
    gm.Seat <- created.Seat
    gm.Credential <- created.Credential
    created

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a practice room is played in memory and never touches the durable store (AV-138)`` (backend: Backend) =
    use durable = stores backend
    use server = new Server(practiceStores durable)
    use gm = new Device(server)
    let created = newPractice gm
    Assert.True(Practice.isPractice created.Room)
    use ada = new Device(server)
    join ada created.Room created.Invite "Ada"
    gm.Command StartSession |> accepted |> ignore
    ada.Command TestRules.personalDraw |> accepted |> ignore
    gm.Command(roll Table) |> accepted |> ignore
    // It plays like any room: history, status and credentials work.
    Assert.Equal(200, (get ada "/status").Status)
    Assert.True((decode<CatchUpResponse> (ada.Events Sequence.zero)).Events.Length >= 5)
    // Nothing of it is in the durable event store, and it has no summary or family.
    Assert.Empty(durable.Events.ReadAfter created.Room Sequence.zero |> Async.RunSynchronously)
    Assert.Equal(422, (get gm "/summary").Status)
    Assert.Equal(501, (gm.Send(HttpMethod.Post, gm.RoomPath "/forks", Codec.encode ({ At = Sequence 3L; Change = "x"; Rules = None }: Wire.Fork))).Status)
    Assert.Equal(501, (gm.Send(HttpMethod.Get, gm.RoomPath "/deletion-scope")).Status)
    // A recorded room beside it still lands in the durable store.
    use live = new Device(server)
    let recorded = createRoom live
    Assert.False(Practice.isPractice recorded.Room)
    Assert.NotEmpty(durable.Events.ReadAfter recorded.Room Sequence.zero |> Async.RunSynchronously)

    match durable.Database with
    | None -> ()
    | Some database ->
        use connection = database.Source.OpenConnection()
        use rooms = new NpgsqlCommand("SELECT count(*) FROM aevor.room WHERE room_id LIKE 'practice-%'", connection)
        Assert.Equal(0L, rooms.ExecuteScalar() :?> int64)
        use events = new NpgsqlCommand("SELECT count(*) FROM aevor.room_event WHERE room_id LIKE 'practice-%'", connection)
        Assert.Equal(0L, events.ExecuteScalar() :?> int64)
        use receipts = new NpgsqlCommand("SELECT count(*) FROM aevor.command_receipt WHERE room_id LIKE 'practice-%'", connection)
        Assert.Equal(0L, receipts.ExecuteScalar() :?> int64)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``only a game master exports research data, and only of seats that agreed (AV-069, AV-068)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    let share = { Scopes = [ ShareFlags; ShareInExport ]; Experience = Some Familiar }
    ada.Command(RecordConsent share) |> accepted |> ignore
    ada.Command(FlagFriction RuleLookup) |> accepted |> ignore
    let exported = get gm "/research-export"
    Assert.Equal(200, exported.Status)
    let built = decode<ResearchExport> exported
    Assert.Equal(2, built.SchemaVersion)
    Assert.Contains(Export.pseudonym Server.TestResearchSalt gm.Room ada.Seat, built.Json)
    Assert.DoesNotContain(Export.pseudonym Server.TestResearchSalt gm.Room bo.Seat, built.Json)
    Assert.DoesNotContain("Ada", built.Json)
    Assert.Equal(403, (get ada "/research-export").Status)
    Assert.Equal(403, (get bo "/research-export").Status)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``research export is refused until the host sets a secret salt (AV-069)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s, researchSalt = "")
    let gm, players, _ = table server [ "Ada" ]
    let share = { Scopes = [ ShareFlags; ShareInExport ]; Experience = Some Familiar }
    players[0].Command(RecordConsent share) |> accepted |> ignore
    let exported = get gm "/research-export"
    Assert.Equal(503, exported.Status)
    Assert.Contains("AEVOR.RESEARCH.EXPORT_UNCONFIGURED", exported.Body)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``research reads are not cacheable (DF-AEVOR-2026-0019 E7)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada" ]
    players[0].Command(RecordConsent { Scopes = [ ShareFlags; ShareInExport ]; Experience = None }) |> accepted |> ignore
    for path in [ "/research-export"; "/summary"; "/timing" ] do
        Assert.Equal("no-store", gm.CacheControlOf(gm.RoomPath path))
