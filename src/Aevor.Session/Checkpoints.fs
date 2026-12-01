namespace Aevor.Session

open System.Collections.Concurrent
open Aevor.Contracts
open Aevor.Table

/// Checkpoints of authoritative, hidden-inclusive room state (AV-121). A
/// checkpoint is a cache over the event log, never a second source of truth:
/// a checkpoint plus the events after it must fold to exactly the state a
/// full replay gives, and a checkpoint that cannot be read (a newer or older
/// TableState shape, a corrupt row) is ignored in favour of a full replay.
/// Server-side only; never sent to a client (AV-124).
type CheckpointStore =
    { /// The latest readable checkpoint of a room, if any.
      Latest: RoomId -> Async<(Sequence * TableState) option>
      /// Saves a checkpoint; saving one that exists already is a no-op.
      Save: RoomId -> Sequence -> TableState -> Async<unit> }

[<RequireQualifiedAccess>]
module Checkpoints =
    /// The encoding version of a stored TableState. A checkpoint of another
    /// version is ignored (full replay), never migrated in place.
    [<Literal>]
    let StateVersion = 2

    let none: CheckpointStore =
        { Latest = fun _ -> async { return None }
          Save = fun _ _ _ -> async { return () } }

    /// Checkpoints kept in memory, stored encoded so a test exercises the
    /// same codec round trip as PostgreSQL.
    let inMemory () : CheckpointStore =
        let saved = ConcurrentDictionary<RoomId, (Sequence * string) list>()

        { Latest =
            fun room ->
                async {
                    match saved.TryGetValue room with
                    | true, (sequence, json) :: _ ->
                        return Codec.decode<TableState> json |> Result.toOption |> Option.map (fun s -> sequence, s)
                    | _ -> return None
                }
          Save =
            fun room sequence state ->
                async {
                    let json = Codec.encode state

                    saved.AddOrUpdate(room, [ sequence, json ], fun _ existing -> (sequence, json) :: existing)
                    |> ignore
                } }

    /// Authoritative state: the latest checkpoint plus every later event.
    let load (checkpoints: CheckpointStore) (store: EventStore) (room: RoomId) : Async<TableState> =
        async {
            let! latest = checkpoints.Latest room

            let start, after =
                match latest with
                | Some(sequence, state) -> state, sequence
                | None -> TableState.empty, Sequence.zero

            let! later = store.ReadAfter room after
            return List.fold Decider.evolve start later
        }

    /// A checkpoint is due when a commit crosses a multiple of `every`.
    let due (every: int64) (before: Sequence) (after: Sequence) =
        every > 0L && Sequence.value after / every > Sequence.value before / every

/// Serializes the commands of one room inside this process, in front of the
/// store's optimistic sequence check (DF-AEVOR-2026-0010): concurrent
/// commands to a room queue instead of exhausting conflict retries, and
/// commands to different rooms never wait for each other.
type RoomGate() =
    let gates = ConcurrentDictionary<RoomId, System.Threading.SemaphoreSlim>()

    member _.Run(room: RoomId, work: Async<'T>) : Async<'T> =
        async {
            let gate = gates.GetOrAdd(room, fun _ -> new System.Threading.SemaphoreSlim(1, 1))
            do! gate.WaitAsync() |> Async.AwaitTask

            try
                return! work
            finally
                gate.Release() |> ignore
        }
