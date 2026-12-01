namespace Aevor.Server

open System.Collections.Concurrent
open System.Diagnostics.Metrics

/// Operational monitoring without gameplay content (AV-078): counts of
/// rooms, joins, accepted and rejected commands by stable code, faults by
/// code, catch-up requests and refused reconnects. A metric name is built
/// only from fixed words and `AEVOR.*` codes, never from a room, seat, name,
/// card or payload, so the counters can leave the host. They are published as
/// the `Aevor.Session` meter (OpenTelemetry-compatible) and at /api/metrics.
type Monitor() =
    let counts = ConcurrentDictionary<string, int64>()
    let meter = new Meter("Aevor.Session")
    let counter = meter.CreateCounter<int64>("aevor.events", description = "Aevor operational events by kind")

    member _.Count(name: string) =
        counts.AddOrUpdate(name, 1L, fun _ n -> n + 1L) |> ignore
        counter.Add(1L, System.Collections.Generic.KeyValuePair("kind", box name))

    member _.Snapshot() : Map<string, int64> =
        counts |> Seq.map (fun kv -> kv.Key, kv.Value) |> Map.ofSeq
