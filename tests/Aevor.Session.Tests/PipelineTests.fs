module Aevor.Session.Tests.PipelineTests

open Xunit
open Aevor.Contracts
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
