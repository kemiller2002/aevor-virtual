/// Checkpoints, pause and recovery of authoritative state (AV-049, AV-120,
/// AV-121, AV-129).
module Aevor.Session.Tests.CheckpointTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Session
open Aevor.Session.Tests.Fixture
open Aevor.Tests

let private run a = Async.RunSynchronously a

let private play (h: Harness) =
    submit h (envelope ada TestRules.personalDraw) |> ignore
    submit h (envelope bo TestRules.sharedDraw) |> ignore
    submit h (envelope bo (roll (Seats(set [ bo ])))) |> ignore
    submit h (envelope gm (roll GameMasters)) |> ignore

[<Fact>]
let ``a checkpoint plus later events reconstructs exactly the replayed state (AV-121)`` () =
    let h = started ()
    play h
    let latest = h.Checkpoints.Latest room |> run
    Assert.True(latest.IsSome, "a checkpoint is written every few events")
    let full = Decider.fold (events h)
    Assert.Equal(full, Checkpoints.load h.Checkpoints h.Store room |> run)
    Assert.Equal(full, Checkpoints.load Checkpoints.none h.Store room |> run)

[<Fact>]
let ``pause is an ordered, checkpointed boundary; later play is refused (AV-120)`` () =
    let h = started ()
    submit h (envelope ada (roll Table)) |> ignore

    match submit h (envelope gm PauseSession) with
    | Accepted ack ->
        let saved = h.Checkpoints.Latest room |> run
        Assert.Equal(Some ack.Last, saved |> Option.map fst)
        Assert.Equal(Some Paused, saved |> Option.map (fun (_, s) -> s.State))
    | Rejected r -> failwith r.Code

    match submit h (envelope ada (roll Table)) with
    | Rejected r -> Assert.Equal(RejectionCode.roomPaused, r.Code)
    | Accepted _ -> failwith "played while paused"

    match Reads.status h.Checkpoints h.Store (access ada 1) |> run with
    | Ok status ->
        Assert.Equal(Paused, status.State)
        Assert.Equal("Night one", status.Name)
        Assert.Equal(Some now, status.LastSaved)
    | Error e -> failwith $"{e}"

[<Fact>]
let ``an unreadable checkpoint is ignored in favour of a full replay (AV-129)`` () =
    let h = started ()
    play h

    let broken =
        { h.Checkpoints with
            Latest = fun _ -> async { return None } }

    Assert.Equal(Decider.fold (events h), Checkpoints.load broken h.Store room |> run)

[<Fact>]
let ``a failing checkpoint save never undoes an acknowledgement (AV-119, AV-129)`` () =
    let failing =
        { Checkpoints.inMemory () with
            Save = fun _ _ _ -> async { return raise (System.IO.IOException "disk full") } }

    let h = start (harnessWith (InMemoryEventStore.create (fun () -> now)) failing)

    match submit h (envelope gm PauseSession) with
    | Accepted _ -> Assert.Equal(Paused, (Checkpoints.load failing h.Store room |> run).State)
    | Rejected r -> failwith r.Code

[<Fact>]
let ``a restarted host resumes from the durable log alone (AV-049)`` () =
    let h = started ()
    play h
    submit h (envelope gm PauseSession) |> ignore
    // A new host process: same store, fresh gate, checkpoints and context.
    let restarted = harnessWith h.Store (Checkpoints.inMemory ())
    let restored = Checkpoints.load restarted.Checkpoints restarted.Store room |> run
    Assert.Equal(Decider.fold (events h), restored)
    let credentials = { restarted.Deps with Credentials = h.Deps.Credentials }

    match Pipeline.handle credentials (envelope gm ResumeSession) |> run with
    | Ok(Accepted _) -> ()
    | other -> failwith $"{other}"

[<Fact>]
let ``a checkpoint keeps a pending deck change and retired copies through the codec (AV-148, AV-121)`` () =
    let pending =
        { Entity = EntityId "c1"
          Advancement = "trade"
          Effective = 2
          Additions = [ { Card = CardDefinitionId "lantern"; Copies = 1 } ]
          Removals = [ { Card = CardDefinitionId "rope"; Copies = 1 } ] }

    let state =
        { TableState.empty with
            PendingDeck = [ pending ]
            Retired = Map.ofList [ CardCopyId "deck:ada#4", { Entity = EntityId "c1"; Advancement = "trade"; Session = 2 } ] }

    let store = Checkpoints.inMemory ()
    store.Save room (Sequence 5L) state |> run

    match store.Latest room |> run with
    | Some(sequence, back) ->
        Assert.Equal(Sequence 5L, sequence)
        Assert.Equal(state, back)
    | None -> failwith "the checkpoint did not decode"

    Assert.Equal(4, Checkpoints.StateVersion)
