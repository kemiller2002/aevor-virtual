/// Recorded human review before free text is exported (DF-AEVOR-2026-0019
/// item 3): the default export has no free text; a passage appears only when
/// the designated reviewer approved its exact current version; an edit
/// withdraws the approval; nothing is redacted automatically.
module Aevor.Research.Tests.ReviewTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Research
open Aevor.Research.Tests.Harness

let private r1 = RoomId "r1"
let private all = { Scopes = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]; Experience = Some Newcomer }
let private none = { Scopes = []; Experience = None }
let private run events issuer command = step r1 events issuer command
let private salt = "review-test-salt-0123456789"

let private exportText (events: EventEnvelope list) =
    let e = Export.build salt (viewerOf events gm) events |> Result.defaultWith (fun r -> failwith r.Explanation)
    String.concat "\n" [ e.Json; e.ParticipantsCsv; e.SessionCsv ]

/// gm and ada share everything; ben declines. Ada has a hand and ben's cards are private.
let private mixed () =
    let events = started r1 [ ada; ben ]
    let events = run events gm (RecordConsent all)
    let events = run events ada (RecordConsent all)
    let events = run events ben (RecordConsent none)
    run events gm (TriggerDraws(OpeningDeal, "o"))

let private flagOf events seat = (state events).Flags |> Map.toList |> List.find (fun (_, f) -> f.Seat = seat) |> fst

let private passageOf events (ref: TextRef) = Review.passages events |> List.find (fun p -> p.Ref = ref)

let private refusal (f: unit -> 'a) =
    try
        f () |> ignore
        failwith "expected a refusal"
    with ex -> ex.Message

[<Fact>]
let ``a consenting author who names a decliner's private card: unreviewed and omitted text is absent, a revision is exported only once approved, and an edit removes it again (item 3)`` () =
    let events = mixed ()
    let benCard =
        TableState.hand ben (state events)
        |> List.head
        |> fun id -> events |> List.pick (fun e -> match e.Event with CardMoved(copy, _, _) when copy.Id = id -> Some copy.Definition | _ -> None)
    let (CardDefinitionId definition) = benCard
    let words = $"The other player held {definition} and kept it hidden."
    let events = run events ada (FlagFriction Confusion)
    let flag = flagOf events ada
    let events = run events ada (ExplainFlag(flag, words))
    let ref = FlagExplanationText flag

    // Unreviewed: the structured export has the flag kind and nothing of the words.
    let text = exportText events
    Assert.DoesNotContain(words, text)
    Assert.DoesNotContain(definition, text)
    Assert.Contains("Confusion", text)

    // The reviewer reads it (the author consented) and omits it: still absent.
    let omitted = reviewAs r1 events (passageOf events ref) Omitted
    Assert.DoesNotContain(definition, exportText omitted)

    // The reviewer asks for a revision: still absent. The old version is no longer the current one after the edit.
    let asked = reviewAs r1 events (passageOf events ref) RevisionRequested
    let stale = passageOf asked ref
    Assert.DoesNotContain(definition, exportText asked)
    let revised = "I was confused about whose turn it was."
    let edited = run asked ada (ReviseText(ref, revised))
    Assert.Equal(revised, (passageOf edited ref).Text)
    // A review of the version the author replaced is refused, not recorded.
    let message = refusal (fun () -> reviewAs r1 edited stale Approved)
    Assert.Contains(RejectionCode.textVersionStale, message)

    // The new version is not approved until the reviewer says so.
    Assert.DoesNotContain(revised, exportText edited)
    let approved = reviewAs r1 edited (passageOf edited ref) Approved
    let released = exportText approved
    Assert.Contains(revised, released)
    Assert.DoesNotContain(words, released)
    Assert.DoesNotContain(definition, released)
    // Ben's code and cards stay out.
    Assert.DoesNotContain(Export.pseudonym salt r1 ben, released)

    // An edit after approval removes the passage again, with no approval carried over.
    let again = run approved ada (ReviseText(ref, "Edited after approval."))
    let later = exportText again
    Assert.DoesNotContain("Edited after approval.", later)
    Assert.DoesNotContain(revised, later)

[<Fact>]
let ``an approval binds the version and the author's consent: withdrawing consent removes an approved passage (item 3)`` () =
    let events = run (mixed ()) ada (FlagFriction Friction)
    let flag = flagOf events ada
    let events = run events ada (ExplainFlag(flag, "Plain words."))
    let approved = approveAll r1 events
    Assert.Contains("Plain words.", exportText approved)
    let withdrawn = run approved ada (RecordConsent { all with Scopes = [ ShareInExport ] })
    Assert.DoesNotContain("Plain words.", exportText withdrawn)
    // The reviewer may not review, and no seat may issue a review, for text its author withdrew.
    Assert.Empty(Review.passages withdrawn |> Review.readable (Consent.latest withdrawn))
    let message = refusal (fun () -> run approved ada (ReviewText { (passageOf approved (FlagExplanationText flag) |> fun p -> { Text = p.Ref; Version = p.Version; Reviewer = "x"; Scope = Review.scopeFor p.Ref; Outcome = Approved; At = at }) with Reviewer = "ada" }))
    Assert.Contains(RejectionCode.notAuthorized, message)

[<Fact>]
let ``a debrief is reviewed and revised the same way, and a seat cannot revise another seat's words (item 3)`` () =
    let events = run (mixed ()) gm EndSession
    let events = run events ada (SubmitDebrief "Debrief words.")
    Assert.DoesNotContain("Debrief words.", exportText events)
    let approved = reviewAs r1 events (passageOf events (DebriefText ada)) Approved
    Assert.Contains("Debrief words.", exportText approved)
    // Ben declined the debrief scope and has none; ada cannot revise gm's or ben's.
    Assert.Contains(RejectionCode.notAuthorized, refusal (fun () -> run approved gm (ReviseText(DebriefText ada, "Not yours"))))
    let revised = run approved ada (ReviseText(DebriefText ada, "Revised debrief."))
    Assert.DoesNotContain("Revised debrief.", exportText revised)
    Assert.DoesNotContain("Debrief words.", exportText revised)
    let audience = revised |> List.find (fun e -> match e.Event with TextRevised _ -> true | _ -> false) |> _.Audience
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), audience)
    Assert.False(Audience.admits (viewerOf revised ben) audience)

[<Fact>]
let ``the subject of an observed decision is free text too: only its duration leaves until approved (item 3)`` () =
    let events = run (mixed ()) gm (ObserveDecision("which door to open", Some 12))
    let before = exportText events
    Assert.DoesNotContain("which door to open", before)
    Assert.Contains("12s", before)
    let observed = events |> List.find (fun e -> match e.Event with DecisionObserved _ -> true | _ -> false)
    let approved = reviewAs r1 events (passageOf events (ObservationText observed.EventId)) Approved
    Assert.Contains("which door to open: 12s", exportText approved)

[<Fact>]
let ``the reviewer reads nothing the author did not agree to share, and only the pseudonym names an author (item 3)`` () =
    let events = run (mixed ()) ada (FlagFriction Confusion)
    let events = run events ada (ExplainFlag(flagOf events ada, "Shared words."))
    let readable = Review.readable (Consent.latest events) (Review.passages events)
    Assert.Equal(1, readable.Length)
    let narrower = run events ada (RecordConsent { all with Scopes = [ ShareInExport ] })
    Assert.Empty(Review.readable (Consent.latest narrower) (Review.passages narrower))
    let nobody = run events ada (RecordConsent { all with Scopes = [ ShareFlags ] })
    Assert.Empty(Review.readable (Consent.latest nobody) (Review.passages nobody))

[<Fact>]
let ``a research comparison carries only approved text (item 3)`` () =
    let events = run (mixed ()) gm EndSession
    let events = run events ada (SubmitDebrief "Comparison words.")
    let record events = Compare.record salt events |> Option.get
    Assert.Empty (record events).Notes
    let approved = approveAll r1 events
    Assert.Contains("Comparison words.", (record approved).Notes)
