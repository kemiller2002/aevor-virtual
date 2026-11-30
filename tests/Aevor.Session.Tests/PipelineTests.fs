module Aevor.Session.Tests.PipelineTests

open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Session.Tests.Fixture

[<Fact>]
let ``an accepted command is acknowledged with its committed sequence (AV-043, AV-045)`` () =
    let h = started ()
    let before = (events h).Length

    match submit h (envelope ada (roll Table)) with
    | Accepted ack ->
        let stored = events h
        Assert.Equal<int>(before + 1, stored.Length)
        Assert.Equal<int64>(int64 stored.Length, Sequence.value ack.Last)
        // Notification follows the commit and carries only the sequence.
        Assert.True(h.Notified |> Seq.contains ack.Last)
    | Rejected r -> failwith r.Code

[<Fact>]
let ``a retried command id returns the original outcome and acts once (AV-019, AV-115)`` () =
    let h = started ()
    let command = envelope ada (roll Table)
    let first = submit h command
    let count = (events h).Length
    let second = submit h command
    Assert.True((first = second))
    Assert.Equal<int>(count, (events h).Length)

[<Fact>]
let ``the outcome of an interrupted submission can be checked by its id (AV-046)`` () =
    let h = started ()
    let command = envelope ada (roll Table)
    let outcome = submit h command
    let recorded = h.Store.OutcomeOf command.CommandId |> Async.RunSynchronously
    Assert.True((recorded = Some outcome))

[<Fact>]
let ``a stale seat credential is rejected before anything is decided (AV-005)`` () =
    let h = started ()
    let stale = { envelope ada (roll Table) with CredentialGeneration = 0 }

    match submit h stale with
    | Rejected r -> Assert.Equal(RejectionCode.staleCredential, r.Code)
    | Accepted _ -> failwith "accepted"

[<Fact>]
let ``a refusal is a typed outcome with the current sequence (AV-047, AV-157)`` () =
    let h = started ()

    match submit h (envelope ada PauseSession) with
    | Rejected r ->
        Assert.Equal(RejectionCode.notAuthorized, r.Code)
        Assert.Equal<int64>(int64 (events h).Length, Sequence.value r.Current)
    | Accepted _ -> failwith "accepted"

let private run a = Async.RunSynchronously a

[<Fact>]
let ``a refusal is recorded: a retry returns it even after the table changed (AV-019, AV-046)`` () =
    let h = started ()
    submit h (envelope gm PauseSession) |> ignore
    let command = envelope ada (roll Table)
    let first = submit h command
    submit h (envelope gm ResumeSession) |> ignore
    Assert.True((first = submit h command))
    Assert.Equal(Some first, h.Store.OutcomeOf command.CommandId |> run)

[<Fact>]
let ``an outcome is disclosed only to the seat that issued the command (AV-060)`` () =
    let h = started ()
    let command = envelope ada (roll (Seats(set [ ada ])))
    let outcome = submit h command
    Assert.Equal(Ok outcome, Reads.outcome h.Store (access ada 1) command.CommandId |> run)
    Assert.Equal(Error UnknownCommand, Reads.outcome h.Store (access bo 1) command.CommandId |> run)
    // Reusing someone else's command id neither acts nor reveals the outcome.
    let before = (events h).Length

    match submit h { command with Issuer = bo } with
    | Rejected r -> Assert.Equal(RejectionCode.invalidInput, r.Code)
    | Accepted _ -> failwith "accepted"

    Assert.Equal<int>(before, (events h).Length)

/// The store commits, then the acknowledgement is lost on the way back.
let private losingAcknowledgements (store: EventStore) =
    { store with
        Append =
            fun room expected command decided ->
                async {
                    let! _ = store.Append room expected command decided
                    return raise (System.TimeoutException "Ada holds the Ace of Knives")
                } }

[<Fact>]
let ``an unknown commit outcome is a fault, resolved by the original command id (AV-157)`` () =
    let h = started ()
    let lossy = { h.Deps with Store = losingAcknowledgements h.Store }
    let command = envelope ada (AdjustResource(EntityId "ada", "resolve", -1))

    match Pipeline.handle lossy command |> run with
    | Error fault ->
        Assert.Equal(Faults.CommitOutcomeUnknown, Faults.code fault)
        Assert.DoesNotContain("Ace of Knives", sprintf "%A" fault)
    | Ok outcome -> failwith $"{outcome}"

    let recorded = Reads.outcome h.Store (access ada 1) command.CommandId |> run
    let retried = submit h command
    Assert.Equal(Ok retried, recorded)
    let caused = events h |> List.filter (fun e -> e.CausedBy = command.CommandId)
    Assert.Equal<int>(1, caused.Length)

[<Fact>]
let ``an interrupted spend that never committed is applied once when retried by id (AV-126)`` () =
    let h = started ()

    let down =
        { h.Deps with
            Store =
                { h.Store with
                    Append = fun _ _ _ _ -> async { return raise (System.IO.IOException "connection refused") } } }

    let spend = envelope ada (AdjustResource(EntityId "ada", "resolve", -1))

    match Pipeline.handle down spend |> run with
    | Error fault -> Assert.Equal(Faults.PersistenceUnavailable, Faults.code fault)
    | Ok outcome -> failwith $"{outcome}"

    Assert.Equal(Error UnknownCommand, Reads.outcome h.Store (access ada 1) spend.CommandId |> run)
    let first = submit h spend
    let again = submit h spend
    Assert.True((first = again))
    Assert.Equal<int>(1, events h |> List.filter (fun e -> e.CausedBy = spend.CommandId) |> List.length)

[<Fact>]
let ``concurrent draws of the last card give it to exactly one seat (AV-027, AV-047)`` () =
    let h = started ()
    let deck = PileId "deck"
    submit h (envelope gm (Shuffle deck)) |> ignore // two copies
    submit h (envelope gm (DrawCards(None, deck, 1))) |> ignore // one left

    let outcomes =
        [ ada; bo; gm; ada; bo ]
        |> List.map (fun seat -> Pipeline.handle h.Deps (envelope seat (DrawCards(None, deck, 1))))
        |> Async.Parallel
        |> run

    Assert.All(outcomes, fun o -> Assert.True(o.IsOk))

    let toHands =
        events h
        |> List.choose (fun e ->
            match e.Event with
            | CardMoved(copy, InPile _, InHand seat) -> Some(copy.Id, seat)
            | _ -> None)

    Assert.Equal<int>(2, toHands.Length)
    Assert.Equal<int>(2, toHands |> List.map fst |> List.distinct |> List.length)
    let sequences = events h |> List.map (fun e -> Sequence.value e.Sequence)
    Assert.Equal<int64 list>([ 1L .. int64 sequences.Length ], sequences)
