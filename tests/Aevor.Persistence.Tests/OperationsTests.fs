/// Cross-cutting operational checks (EQ-090, WI-0012) against the running
/// host: delivery lag is monitored without gameplay content (AV-078, AV-044),
/// and a table plays with no optional follow-up provider (AV-164).
module Aevor.Persistence.Tests.OperationsTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Research
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private metrics (device: Device) =
    decode<Map<string, int64>> (device.Send(HttpMethod.Get, "/api/metrics"))

let private lagSamples (m: Map<string, int64>) =
    [ "delivery lag within 1s"; "delivery lag within 2s"; "delivery lag over 2s" ]
    |> List.sumBy (fun k -> m.TryFind k |> Option.defaultValue 0L)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``delivery lag is counted per device read and names no room, seat or content (AV-078)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada"; "Grace" ]
    let before = lagSamples (metrics gm)

    for _ in 1..3 do
        gm.Command(roll Table) |> accepted |> ignore

    // Each player reads from the start of the room: every committed event
    // it is shown is one timed delivery.
    let delivered =
        players
        |> List.sumBy (fun p ->
            let page = decode<CatchUpResponse> (p.Events Sequence.zero)
            page.Events.Length)

    let reply = gm.Send(HttpMethod.Get, "/api/metrics")
    let after = decode<Map<string, int64>> reply
    // One timed sample per event per device: room creation, joins and
    // commands are all timed from their commit.
    Assert.Equal(int64 delivered, lagSamples after - before)
    Assert.True(after.ContainsKey "delivery lag worst ms")
    Assert.True(after["delivery lag worst ms"] >= 0L)

    let (RoomId room) = created.Room

    for forbidden in [ room; "Ada"; "Grace"; gm.Credential ] @ (players |> List.map (fun p -> let (SeatId seat) = p.Seat in seat)) do
        Assert.DoesNotContain(forbidden, reply.Body)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a table draws, rolls, pauses and resumes with no follow-up provider configured (AV-164)`` (backend: Backend) =
    use s = stores backend
    // The host composes no follow-up (Vigila/Vitium) provider: it resolves
    // to unavailable in echelon-current (capability-inventory.json), and
    // its absence must not stop play.
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada" ]
    let ada = players[0]
    ada.Command TestRules.personalDraw |> accepted |> ignore
    ada.Command(roll Table) |> accepted |> ignore
    gm.Command PauseSession |> accepted |> ignore

    match ada.Command(roll Table) with
    | Rejected r -> Assert.Equal(RejectionCode.roomPaused, r.Code)
    | Accepted _ -> failwith "a paused room accepted a roll"

    gm.Command ResumeSession |> accepted |> ignore
    ada.Command(roll Table) |> accepted |> ignore
    let health = gm.Send(HttpMethod.Get, "/health")
    Assert.Equal(200, health.Status)
    Assert.Equal("ok", health.Body.Trim('"'))

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``each command is timed from receipt to commit and the timing report carries it with no content (AV-071)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada"; "Grace" ]
    let ada = players[0]
    let before = metrics gm |> Map.tryFind "command timed" |> Option.defaultValue 0L

    ada.Command(RecordConsent { Scopes = [ ShareTiming ]; Experience = None }) |> accepted |> ignore

    for _ in 1..3 do
        gm.Command(roll Table) |> accepted |> ignore

    let after = metrics gm
    Assert.Equal(before + 4L, after["command timed"])
    Assert.True(after["command latency worst ms"] >= 0L)

    let reply = gm.Send(HttpMethod.Get, gm.RoomPath "/timing")
    Assert.Equal(200, reply.Status)
    let timing = decode<Timing> reply

    match timing.ServerLatency with
    | Observed latency ->
        Assert.True(latency.Samples >= 4, $"{latency}")
        Assert.True(latency.MedianMs >= 0.0 && latency.MedianMs <= latency.P95Ms && latency.P95Ms <= latency.WorstMs)
    | Missing reason -> failwith $"latency should be observed: {reason}"

    Assert.Contains(timing.Notes, fun n -> n.Contains "all rooms")

    // Neither the metrics nor the report name a room, seat, credential or content.
    let (RoomId room) = created.Room
    let (SeatId adaSeat) = ada.Seat

    for body in [ (gm.Send(HttpMethod.Get, "/api/metrics")).Body; reply.Body ] do
        for forbidden in [ room; adaSeat; gm.Credential; ada.Credential ] do
            Assert.DoesNotContain(forbidden, body)

    // Only a game master may ask.
    Assert.Equal(403, (ada.Send(HttpMethod.Get, ada.RoomPath "/timing")).Status)

[<Fact>]
let ``latency is Missing with a reason until a command has been timed (AV-071)`` () =
    match (Aevor.Research.Timing.latencyOf []) with
    | Missing reason -> Assert.Contains("latency", reason)
    | Observed _ -> failwith "no samples cannot be observed"

    match Aevor.Research.Timing.latencyOf [ 10.0; 30.0; 20.0; 100.0 ] with
    | Observed l ->
        Assert.Equal(4, l.Samples)
        Assert.Equal(20.0, l.MedianMs)
        Assert.Equal(100.0, l.P95Ms)
        Assert.Equal(100.0, l.WorstMs)
    | Missing r -> failwith r
