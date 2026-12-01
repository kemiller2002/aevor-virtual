namespace Aevor.Server

open System
open System.Collections.Concurrent
open System.Diagnostics.Metrics
open Aevor.Contracts

/// Operational monitoring without gameplay content (AV-078): counts of
/// rooms, joins, accepted and rejected commands by stable code, faults by
/// code, catch-up requests, refused reconnects and delivery lag. A metric name
/// is built only from fixed words and `AEVOR.*` codes, never from a room,
/// seat, name, card or payload, so the counters can leave the host. They are
/// published as the `Aevor.Session` meter (OpenTelemetry-compatible) and at
/// /api/metrics.
type Monitor() =
    /// How many recent commit times each room keeps for measuring lag.
    static let window = 512L

    /// How many recent command durations are kept for the timing report.
    static let latencyWindow = 1024

    let counts = ConcurrentDictionary<string, int64>()
    let meter = new Meter("Aevor.Session")
    let counter = meter.CreateCounter<int64>("aevor.events", description = "Aevor operational events by kind")

    let lagHistogram =
        meter.CreateHistogram<float>("aevor.delivery.lag", unit = "ms", description = "Server acceptance to delivery on a device")

    /// Commit time by sequence for each room's recent events. It is held in
    /// memory only and never published: it exists to time deliveries.
    let committed = ConcurrentDictionary<RoomId, ConcurrentDictionary<int64, DateTimeOffset>>()

    let latencyHistogram =
        meter.CreateHistogram<float>("aevor.command.latency", unit = "ms", description = "Command receipt to commit")

    /// Recent command durations in milliseconds, only numbers: no room, seat
    /// or content is attached to one.
    let recentLatencies = System.Collections.Generic.Queue<float>()

    member _.Count(name: string) =
        counts.AddOrUpdate(name, 1L, fun _ n -> n + 1L) |> ignore
        counter.Add(1L, System.Collections.Generic.KeyValuePair("kind", box name))

    /// Remembers when each committed event was accepted, so a later delivery
    /// can be timed against it.
    member _.Committed(events: EventEnvelope list) =
        for e in events do
            let times = committed.GetOrAdd(e.Room, fun _ -> ConcurrentDictionary<int64, DateTimeOffset>())
            let sequence = Sequence.value e.Sequence
            times[sequence] <- e.RecordedAt

            for old in times.Keys do
                if old <= sequence - window then
                    times.TryRemove old |> ignore

    /// Times the delivery of committed events to one device (AV-044, AV-078):
    /// acceptance to the read that carried them, counted in the 1 s and 2 s
    /// bands of the pilot target, with the worst delay kept.
    member this.Delivered(room: RoomId, sequences: Sequence list, at: DateTimeOffset) =
        match committed.TryGetValue room with
        | false, _ -> ()
        | true, times ->
            for s in sequences do
                match times.TryGetValue(Sequence.value s) with
                | false, _ -> ()
                | true, accepted ->
                    let lag = max 0.0 (at - accepted).TotalMilliseconds
                    lagHistogram.Record lag

                    this.Count(
                        if lag <= 1000.0 then "delivery lag within 1s"
                        elif lag <= 2000.0 then "delivery lag within 2s"
                        else "delivery lag over 2s"
                    )

                    counts.AddOrUpdate("delivery lag worst ms", int64 lag, fun _ worst -> max worst (int64 lag)) |> ignore

    /// Records how long one command took from receipt to commit (AV-071).
    /// Only the duration is kept.
    member this.CommandTimed(elapsedMs: float) =
        let ms = max 0.0 elapsedMs
        latencyHistogram.Record ms
        this.Count "command timed"
        counts.AddOrUpdate("command latency worst ms", int64 ms, fun _ worst -> max worst (int64 ms)) |> ignore

        lock recentLatencies (fun () ->
            recentLatencies.Enqueue ms

            while recentLatencies.Count > latencyWindow do
                recentLatencies.Dequeue() |> ignore)

    /// The recent command durations in milliseconds, oldest first.
    member _.CommandLatencies() : float list =
        lock recentLatencies (fun () -> List.ofSeq recentLatencies)

    member _.Snapshot() : Map<string, int64> =
        counts |> Seq.map (fun kv -> kv.Key, kv.Value) |> Map.ofSeq
