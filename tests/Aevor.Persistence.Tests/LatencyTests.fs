/// Acceptance-to-render delay in the pilot delivery mode (AV-044,
/// DF-AEVOR-2026-0003): one GM and six players on separate HTTP clients,
/// every player polling its cursor at the pilot's 1 s foreground interval
/// while the GM makes public rolls. The delay of each event on each device
/// is its arrival minus the server's RecordedAt. This run is in-process over
/// loopback, which the result records as its network condition; EQ-090 runs
/// the same measurement on real devices and networks.
module Aevor.Persistence.Tests.LatencyTests

open System
open System.Collections.Concurrent
open System.Threading
open Xunit
open Xunit.Abstractions
open Aevor.Contracts
open Aevor.Engine
open Aevor.Session
open Aevor.Persistence.Tests.Harness

/// Timing measurements share one collection with the mock-table tests, which start hosts and
/// build scenarios: xUnit runs a collection's tests one at a time, so neither starves the other.
[<Collection("host timing")>]
type Latency(output: ITestOutputHelper) =
    [<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
    member _.``public actions reach every polling player within 2 s at p95 (AV-044)``(backend: Backend) =
        use s = stores backend
        use server = new Server(s)
        let gm, players, created = table server [ "P1"; "P2"; "P3"; "P4"; "P5"; "P6" ]
        let arrivals = ConcurrentBag<int * int64 * DateTimeOffset>()
        use stop = new CancellationTokenSource()
        let interval = TimeSpan.FromSeconds 1.0

        let poll (index: int) (device: Device) =
            async {
                let mutable sync = ClientSync.start created.Room |> ClientSync.reconnected

                while not stop.IsCancellationRequested do
                    let page = decode<CatchUpResponse> (device.Events sync.Cursor.After)
                    let now = DateTimeOffset.UtcNow

                    for e in page.Events do
                        arrivals.Add((index, Sequence.value e.Sequence, now))

                    sync <- ClientSync.applyCatchUp page sync
                    do! Async.Sleep interval
            }

        let pollers = players |> List.mapi poll |> Async.Parallel |> Async.StartAsTask
        let actions = 20
        let random = Random 7

        for _ in 1..actions do
            gm.Command(roll Table) |> accepted |> ignore
            Thread.Sleep(random.Next(150, 450))

        Thread.Sleep(interval + interval)
        stop.Cancel()
        pollers.Wait()

        let recorded =
            s.Events.ReadAfter created.Room Sequence.zero
            |> Async.RunSynchronously
            |> List.filter (fun e -> e.Event.IsDiceRolled)
            |> List.map (fun e -> Sequence.value e.Sequence, e.RecordedAt)
            |> Map.ofList

        let delays =
            arrivals
            |> Seq.choose (fun (_, sequence, at) -> recorded.TryFind sequence |> Option.map (fun accepted -> (at - accepted).TotalMilliseconds))
            |> Seq.sort
            |> Array.ofSeq

        // Every player saw every public roll.
        Assert.Equal<int>(actions * players.Length, delays.Length)
        let p95 = delays[int (ceil (0.95 * float delays.Length)) - 1]
        let worst = Array.last delays

        output.WriteLine(
            $"AV-044 backend={backend} devices=1 GM + {players.Length} players mode=polling interval=1s network=loopback in-process actions={actions} samples={delays.Length} p50={delays[delays.Length / 2]:F0}ms p95={p95:F0}ms worst={worst:F0}ms"
        )

        Assert.True(p95 < 2000.0, $"p95 {p95:F0} ms exceeds 2 s")
