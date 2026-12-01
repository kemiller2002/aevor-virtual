/// Practical hosting capacity with realistic session traffic (AV-082):
/// several independent rooms at pilot size (one GM, six players), every
/// player submitting commands while every device polls its cursor. It
/// measures throughput and command latency on this host; the numbers inform
/// the limits a deployment sets (Aevor:Limits:*), they are not a promise.
module Aevor.Persistence.Tests.CapacityTests

open System
open System.Diagnostics
open Xunit
open Xunit.Abstractions
open Aevor.Contracts
open Aevor.Server
open Aevor.Persistence.Tests.Harness

type Capacity(output: ITestOutputHelper) =
    [<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
    member _.``concurrent pilot-size rooms keep every command and stay responsive (AV-082)``(backend: Backend) =
        use s = stores backend
        use server = new Server(s)
        let rooms = 8
        let perPlayer = 10
        let tables = [ for _ in 1..rooms -> table server [ "P1"; "P2"; "P3"; "P4"; "P5"; "P6" ] ]
        let clock = Stopwatch.StartNew()

        // Each device is its own thread, as each phone is its own client: the
        // test's blocking HTTP calls must not starve the server's thread pool.
        let player (device: Device) () =
            [ for _ in 1..perPlayer ->
                  let started = clock.Elapsed
                  let reply = device.Submit(CommandId(Guid.NewGuid()), roll Table)
                  device.Events(Sequence.zero, 50) |> ignore // the poll that follows a submission
                  reply.Status, (clock.Elapsed - started).TotalMilliseconds ]

        let devices =
            tables
            |> List.collect (fun (_, players, _) -> players)
            |> List.map (fun device ->
                Threading.Tasks.Task.Factory.StartNew(player device, Threading.Tasks.TaskCreationOptions.LongRunning))

        let results = devices |> List.collect (fun t -> t.Result)

        let elapsed = clock.Elapsed.TotalSeconds
        let latencies = results |> List.map snd |> List.sort |> Array.ofList
        let p95 = latencies[int (ceil (0.95 * float latencies.Length)) - 1]
        let throughput = float results.Length / elapsed

        output.WriteLine(
            $"AV-082 backend={backend} rooms={rooms} devices/room=7 commands={results.Length} elapsed={elapsed:F1}s throughput={throughput:F0} commands/s p50={latencies[latencies.Length / 2]:F0}ms p95={p95:F0}ms (command plus its poll, loopback, one host)"
        )

        Assert.All(results, fun (status, _) -> Assert.Equal(200, status))

        for _, _, created in tables do
            let events = s.Events.ReadAfter created.Room Sequence.zero |> Async.RunSynchronously
            Assert.Equal<int>(6 * perPlayer, events |> List.filter (fun e -> e.Event.IsDiceRolled) |> List.length)

        let limits = Composition.limitsFrom (fun key -> if key = "Aevor:Limits:SeatsPerRoom" then "8" else "")
        Assert.Equal(8, limits.SeatsPerRoom)
        Assert.Equal(Composition.limits.PageSize, limits.PageSize)
