/// Versioned schemas and replay (AV-051, AV-080): a room recorded by an
/// earlier release replays after every migration; an incompatible client is
/// told so; replay is audience-specific and uses stored outcomes.
module Aevor.Persistence.Tests.CompatibilityTests

open System.IO
open System.Net.Http
open System.Text.Json.Nodes
open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Session
open Aevor.Persistence
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private run a = Async.RunSynchronously a

/// A room recorded by release 1 (event schema version 1): seats, a personal
/// and a shared draw, a GM-only and a private roll, a character and a spend,
/// a ruling, a pause. Never regenerate it: it stands for data already stored.
let private fixture () =
    let path = Path.Combine(Postgres.repository.Value, "tests/Aevor.Persistence.Tests/fixtures/release-1-room.json")

    match JsonNode.Parse(File.ReadAllText path) with
    | :? JsonObject as rows -> rows
    | _ -> failwith "fixture"

let private expectations (state: TableState) =
    Assert.Equal("Night one", state.Name)
    Assert.Equal(Paused, state.State)
    Assert.Equal(Sequence 16L, state.Sequence)
    Assert.Equal<int>(3, state.Seats.Count)
    Assert.Equal<int>(2, state.Rolls.Count)
    Assert.Equal<int>(1, state.Characters.Count)

    let inHands =
        state.Cards |> Map.filter (fun _ (_, zone) -> zone.IsInHand) |> Map.count

    Assert.True(inHands >= 2)

[<Fact>]
let ``every event of the release-1 fixture decodes and folds to the recorded room (AV-080)`` () =
    let rows = fixture ()

    let events =
        (rows["room_event"] :?> JsonArray)
        |> Seq.map (fun row ->
            let row = row :?> JsonObject

            match EventCodec.decode (row["schema_version"].GetValue<int>()) (row["payload"].ToJsonString()) with
            | Ok event ->
                { Room = RoomId "fixture"
                  Sequence = Sequence(row["sequence"].GetValue<int64>())
                  EventId = EventId(row["event_id"].GetValue<System.Guid>())
                  CausedBy = CommandId(row["command_id"].GetValue<System.Guid>())
                  Issuer = SeatId(row["issuer_seat"].GetValue<string>())
                  RecordedAt = System.DateTimeOffset.UnixEpoch
                  Audience = Codec.decode<Audience> (row["audience"].ToJsonString()) |> Result.defaultWith failwith
                  Event = event }
            | Error problem -> failwith problem)
        |> List.ofSeq

    expectations (Decider.fold events)

[<Fact>]
let ``the release-1 fixture replays through the store after the current migrations (AV-080, AV-158)`` () =
    match Postgres.connection with
    | None -> Assert.False(Postgres.required, "AEVOR_REQUIRE_POSTGRES is set but AEVOR_TEST_DATABASE is not")
    | Some _ ->
        use s = stores Postgres
        let room = RoomId "fixture-room"
        Assert.Equal(Ok room, Backup.insert (Option.get s.Database).Source "fixture-room" (RecoveryFile.rekey room (fixture ())) |> run)
        expectations (Checkpoints.load s.Checkpoints s.Events room |> run)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``an incompatible client is told so before anything is sent (AV-080)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    use client = new HttpClient(BaseAddress = server.Address)
    let versions = decode<Wire.Versions> { Status = 200; Body = client.GetStringAsync("/api/version").Result }
    Assert.Equal(Wire.WireVersion, versions.Wire)
    use request = new HttpRequestMessage(HttpMethod.Post, "/api/rooms")
    request.Headers.Add(Wire.WireHeader, "99")
    request.Content <- new StringContent("{}")
    use response = client.SendAsync(request).Result
    Assert.Equal(426, int response.StatusCode)
    Assert.Contains("AEVOR.CLIENT.INCOMPATIBLE", response.Content.ReadAsStringAsync().Result)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``replay to a sequence is audience-specific and reuses stored outcomes (AV-051)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada" ]
    let ada = players[0]
    let secret = gm.Command(roll GameMasters) |> accepted
    ada.Command(roll Table) |> accepted |> ignore
    let replay (d: Device) (upTo: int64) =
        decode<Snapshot<ProjectedEvent list>> (d.Send(HttpMethod.Get, d.RoomPath $"/replay?to={upTo}"))

    let forGm = replay gm (Sequence.value secret.Last)
    let forAda = replay ada (Sequence.value secret.Last)
    Assert.Equal(secret.Last, forGm.Cursor.After)
    Assert.Equal<int64 list>(forGm.View |> List.map (fun e -> Sequence.value e.Sequence), forAda.View |> List.map (fun e -> Sequence.value e.Sequence))
    Assert.True((List.last forGm.View).Event.IsSome)
    Assert.True((List.last forAda.View).Event.IsNone)
    // The replayed roll is the stored one, not a new sample.
    let stored = s.Events.ReadAfter created.Room Sequence.zero |> run |> List.find (fun e -> e.Sequence = secret.Last)
    Assert.Equal(Some stored.Event, (List.last forGm.View).Event)
