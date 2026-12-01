/// A final debrief is accepted only after the session has ended, and the
/// committed order of commands decides every race (DF-AEVOR-2026-0018,
/// AV-019, AV-067, AV-068). Driven through the real pipeline.
module Aevor.Session.Tests.DebriefTests

open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Table
open Aevor.Session
open Aevor.Session.Tests.Fixture

let private share = { Scopes = [ ShareFlags; ShareDebrief ]; Experience = None }

let private consented (h: Harness) =
    submit h (envelope ada (RecordConsent share)) |> ignore
    h

let private debriefs (h: Harness) =
    events h |> List.filter (fun e -> match e.Event with DebriefSubmitted _ -> true | _ -> false)

let private refusedWith code outcome =
    match outcome with
    | Rejected r -> Assert.Equal(code, r.Code)
    | Accepted _ -> failwith "accepted"

[<Fact>]
let ``active and paused sessions refuse a final debrief, keep no report, and still accept in-play flags`` () =
    let h = consented (started ())
    submit h (envelope ada (FlagFriction Confusion)) |> ignore
    refusedWith RejectionCode.sessionNotEnded (submit h (envelope ada (SubmitDebrief "Too early")))
    submit h (envelope gm PauseSession) |> ignore
    refusedWith RejectionCode.sessionNotEnded (submit h (envelope ada (SubmitDebrief "Still early")))
    Assert.Empty(debriefs h)
    match submit h (envelope ada (FlagFriction Friction)) with
    | Accepted _ -> ()
    | Rejected r -> failwith r.Code

[<Fact>]
let ``End then Submit is accepted; Submit then End is refused and stores no debrief`` () =
    let endThenSubmit = consented (started ())
    submit endThenSubmit (envelope gm EndSession) |> ignore

    match submit endThenSubmit (envelope ada (SubmitDebrief "After the end.")) with
    | Accepted _ -> Assert.Equal(1, (debriefs endThenSubmit).Length)
    | Rejected r -> failwith r.Code

    let submitThenEnd = consented (started ())
    refusedWith RejectionCode.sessionNotEnded (submit submitThenEnd (envelope ada (SubmitDebrief "Before the end.")))
    submit submitThenEnd (envelope gm EndSession) |> ignore
    Assert.Empty(debriefs submitThenEnd)

[<Fact>]
let ``a debrief decided at the end but overtaken by a reopen is refused on the committed order`` () =
    let injected = ref false
    let inner = Aevor.Session.InMemoryEventStore.create (fun () -> now)

    let racing =
        { inner with
            Append =
                fun r expected command decided ->
                    async {
                        match command.Command with
                        | SubmitDebrief _ when not injected.Value ->
                            injected.Value <- true
                            // Another host commits ReopenSession first: the expected sequence is stale.
                            let! _ = inner.Append r expected (envelope gm ReopenSession) [ Table, SessionReopened ]
                            return! inner.Append r expected command decided
                        | _ -> return! inner.Append r expected command decided
                    } }

    let h = consented (harnessWith racing (Checkpoints.inMemory ()) |> start)
    submit h (envelope gm EndSession) |> ignore
    refusedWith RejectionCode.sessionNotEnded (submit h (envelope ada (SubmitDebrief "Overtaken.")))
    Assert.Empty(debriefs h)

[<Fact>]
let ``retrying an accepted submission returns its result; a new id is refused as already recorded`` () =
    let h = consented (started ())
    submit h (envelope gm EndSession) |> ignore
    let command = envelope ada (SubmitDebrief "Once.")
    let first = submit h command
    let count = (events h).Length
    Assert.True((submit h command = first))
    Assert.Equal(count, (events h).Length)
    Assert.Equal(1, (debriefs h).Length)
    // A new command id is a different submission: typed refusal, first stands.
    match submit h (envelope ada (SubmitDebrief "Twice.")) with
    | Rejected r ->
        Assert.Equal(RejectionCode.debriefAlreadySubmitted, r.Code)
        Assert.Contains("already recorded", r.Explanation)
    | Accepted _ -> failwith "accepted"
    Assert.Equal(1, (debriefs h).Length)

[<Fact>]
let ``a retried premature submission returns the same refusal, and ending never implies consent`` () =
    let h = started ()
    let early = envelope ada (SubmitDebrief "Early.")
    let first = submit h early
    submit h (envelope gm EndSession) |> ignore
    Assert.True((submit h early = first))
    // Ended, but this seat never agreed: declined, nothing recorded.
    refusedWith RejectionCode.illegalTransition (submit h (envelope ada (SubmitDebrief "Not agreed.")))
    Assert.Empty(debriefs h)

[<Fact>]
let ``the page says what the host refuses with`` () =
    Assert.Equal(ResearchDecisions.sessionNotEndedText, Aevor.Engine.Research.sessionNotEndedText)
    Assert.Equal(ResearchDecisions.debriefAlreadySubmittedText, Aevor.Engine.Research.debriefAlreadySubmittedText)
