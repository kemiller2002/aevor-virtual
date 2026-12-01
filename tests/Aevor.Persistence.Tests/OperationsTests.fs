/// Cross-cutting operational checks (EQ-090, WI-0012) against the running
/// host: delivery lag is monitored without gameplay content (AV-078, AV-044),
/// and a table plays with no optional follow-up provider (AV-164).
module Aevor.Persistence.Tests.OperationsTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Session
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
