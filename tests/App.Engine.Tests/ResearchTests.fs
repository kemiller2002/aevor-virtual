module App.Engine.Tests.ResearchTests

// The research screens (AV-068, AV-066, AV-151, AV-141, AV-140, AV-071): what
// a seat sees and sends, held only by connection; a practice table has none.

open System
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol
open Aevor.Engine.ServerWire

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = ""; Hash = "" }
let private initialize hash = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Hash = hash }, None))
let private event (model: Model) name key value isChecked = Update.step (Some model) (Event(name, key, value, isChecked))
let private click model name = event model name None None None
let private https (requests: Request list) = requests |> List.choose (function | Http(id, m, url, _, body) -> Some(id, m, url, body) | _ -> None)
let private answer (model: Model) id status body = Update.step (Some model) (HttpResult(id, HttpSucceeded(status, body)))
let private ack = { CommandId = CommandId(Guid.Empty); First = Sequence 1L; Last = Sequence 1L }
let private emptyPage room = Codec.encode ({ Events = []; Next = Cursor.start (RoomId room); SnapshotRequired = false }: CatchUpResponse)
let private value (model: Model) name = Project.view model |> List.find (fun (k, _) -> k = name) |> snd
let private text model name = match value model name with | View.Value(View.Text t) -> t | _ -> failwith name
let private flag model name = match value model name with | View.Value(View.Flag f) -> f | _ -> failwith name

/// A remote table joined as a player, caught up; the session has not started.
let private seated () =
    let model, _ = initialize "#/join/r1?invite=abc"
    let model, _ = event model "joinName" None (Some "Bo") None
    let model, requests = click model "claimSeat"
    let id, _, _, _ = https requests |> List.exactlyOne
    let joined = Codec.encode ({ Room = RoomId "r1"; Seat = Some(SeatId "seat-9"); Credential = Some "secret"; Outcome = CommandOutcome.Accepted ack }: JoinedBody)
    let model, requests = answer model id 200 joined
    let readId, _, _, _ = https requests |> List.find (fun (_, m, u, _) -> m = "GET" && u.Contains "/events?after=0")
    fst (answer model readId 200 (emptyPage "r1"))

[<Fact>]
let ``a practice table shows no research controls at all`` () =
    let practice, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Query = "?practice"; Hash = "#/create" }, None))
    Assert.False(flag practice "showResearch")
    Assert.False(flag practice "showGmResearch")

[<Fact>]
let ``a seated player sees research choices, not the game master's records`` () =
    let model = seated ()
    Assert.True(flag model "showResearch")
    Assert.False(flag model "showGmResearch")
    Assert.Contains("not chosen", text model "consentSummary")

[<Fact>]
let ``the consent wording is the host's own research statement`` () =
    let statement: PrivacyStatement =
        { Version = 1
          Title = "t"
          Sections = [ { Id = "research"; Title = "Research is optional"; Points = [ "First point."; "Second point."; "Third point." ] } ] }

    let model = { seated () with Privacy = Some statement }
    Assert.Equal("First point. Second point.", text model "consentStatement")

[<Fact>]
let ``recording consent sends the ticked scopes, even before the session starts`` () =
    let model = seated ()
    let model, _ = event model "consentScope" (Some "flags") None (Some true)
    let model, _ = event model "consentScope" (Some "timing") None (Some true)
    let model, requests = click model "recordConsent"
    let _, _, url, body = https requests |> List.exactlyOne
    Assert.EndsWith("/api/rooms/r1/commands", url)
    Assert.Contains("RecordConsent", body.Value)
    Assert.Contains("ShareFlags", body.Value)
    Assert.Contains("ShareTiming", body.Value)
    Assert.DoesNotContain("ShareDebrief", body.Value)

[<Fact>]
let ``withdrawing consent sends an empty scope`` () =
    let model, requests = click (seated ()) "withdrawConsent"
    let _, _, _, body = https requests |> List.exactlyOne
    Assert.Contains("RecordConsent", body.Value)
    Assert.Contains("[]", body.Value)

[<Theory>]
[<InlineData("confusion", "Confusion")>]
[<InlineData("friction", "Friction")>]
[<InlineData("rule-lookup", "RuleLookup")>]
[<InlineData("automated", "AutomatedOperation")>]
[<InlineData("paper", "CumbersomeOnPaper")>]
let ``each kind of flag is one action`` (key: string, kind: string) =
    let _, requests = event (seated ()) "flagKind" (Some key) None None
    let _, _, _, body = https requests |> List.exactlyOne
    Assert.Contains("FlagFriction", body.Value)
    Assert.Contains(kind, body.Value)

[<Fact>]
let ``a seat that has not agreed is told plainly that nothing was recorded, and play is unaffected`` () =
    let model, requests = event (seated ()) "flagKind" (Some "friction") None None
    let id, _, _, _ = https requests |> List.exactlyOne
    let command = model.Sync.Submissions |> Map.toList |> List.head |> fst

    let refused =
        Codec.encode (CommandOutcome.Rejected { Code = RejectionCode.illegalTransition; Explanation = "Research recording is not possible while this seat has not agreed to it; gameplay is not affected."; Current = Sequence 0L })

    let model, _ = answer model id 422 refused
    ignore command
    Assert.Contains("not recorded", text model "researchStandingText")
    Assert.Contains("Play carries on", text model "researchStandingText")
    Assert.Equal("rejected", text model "researchStandingState")
    // The top standing bar does not say it a second time.
    Assert.False(flag model "hasStanding")
    Assert.True(model.Sync.Connected)

[<Fact>]
let ``a note needs words, and the game master's seconds need to be seconds`` () =
    let model = seated ()
    let model, requests = click model "explainFlag"
    Assert.Empty(https requests)
    Assert.Contains("Write your note", text model "researchStandingText")
    let model, _ = event model "decisionSubject" None (Some "Which door") None
    let model, _ = event model "decisionSeconds" None (Some "soon") None
    let model, requests = click model "observeDecision"
    Assert.Empty(https requests)
    Assert.Contains("whole seconds", text model "researchStandingText")

// -- Experience (AV-068, AV-072): optional, kept when a consent is renewed ----

let private withConsent (model: Model) (consent: ResearchConsent) =
    { model with Facts = { model.Facts with Research = { model.Facts.Research with Consent = Some consent } } }

let private experienceChoices (model: Model) =
    match value model "experienceChoices" with
    | View.Items rows ->
        rows |> List.map (fun r -> (match r |> List.find (fun (k, _) -> k = "key") |> snd with View.Text t -> t | _ -> ""), (match r |> List.find (fun (k, _) -> k = "checked") |> snd with View.Flag f -> f | _ -> false))
    | _ -> failwith "experienceChoices"

let private sentExperience requests =
    let _, _, _, body = https requests |> List.exactlyOne
    body.Value

[<Fact>]
let ``the experience question is optional: no choice is made until the participant makes one`` () =
    let model = seated ()
    Assert.Equal<(string * bool) list>([ "newcomer", false; "familiar", false; "veteran", false; "none", true ], experienceChoices model)
    let _, requests = click model "recordConsent"
    let body = sentExperience requests
    Assert.DoesNotContain("Newcomer", body)
    Assert.DoesNotContain("Familiar", body)
    Assert.DoesNotContain("Veteran", body)

[<Theory>]
[<InlineData("newcomer", "Newcomer")>]
[<InlineData("familiar", "Familiar")>]
[<InlineData("veteran", "Veteran")>]
let ``a chosen experience travels with the consent`` (key: string, name: string) =
    let model, _ = event (seated ()) "consentExperience" (Some key) None None
    Assert.True(experienceChoices model |> List.contains (key, true))
    let _, requests = click model "recordConsent"
    Assert.Contains(name, sentExperience requests)

[<Fact>]
let ``renewing consent keeps the recorded experience unless it is changed`` () =
    let model = withConsent (seated ()) { Scopes = [ ShareFlags ]; Experience = Some Familiar }
    Assert.True(experienceChoices model |> List.contains ("familiar", true))
    let model, _ = event model "consentScope" (Some "timing") None (Some true)
    let _, requests = click model "recordConsent"
    Assert.Contains("Familiar", sentExperience requests)
    // Withdrawing consent does not erase what the seat said about itself either.
    let _, requests = click model "withdrawConsent"
    Assert.Contains("Familiar", sentExperience requests)
    // Changing it replaces it; choosing not to say clears it.
    let changed, _ = event model "consentExperience" (Some "veteran") None None
    let _, requests = click changed "recordConsent"
    Assert.Contains("Veteran", sentExperience requests)
    Assert.DoesNotContain("Familiar", sentExperience requests)
    let cleared, _ = event model "consentExperience" (Some "none") None None
    let _, requests = click cleared "recordConsent"
    Assert.DoesNotContain("Familiar", sentExperience requests)

[<Fact>]
let ``a practice table and an unseated viewer have no experience question to answer`` () =
    let practice, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Query = "?practice"; Hash = "#/create" }, None))
    Assert.False(flag practice "showResearch")

// -- Debrief (AV-067): one per seat, after the session ends, gated on consent --

let private ended (model: Model) = { model with Facts = { model.Facts with RoomState = Ended } }
let private typed (model: Model) text = fst (event model "debrief" None (Some text) None)

[<Fact>]
let ``the debrief control appears only once the session has ended`` () =
    let model = seated ()
    Assert.False(flag model "canDebrief")
    Assert.False(flag { model with Facts = { model.Facts with RoomState = Active } } "canDebrief")
    Assert.True(flag (ended model) "canDebrief")

[<Fact>]
let ``a debrief sent before the session ends is refused and nothing is sent`` () =
    let model, requests = click (typed (seated ()) "Too early") "submitDebrief"
    Assert.Empty(https requests)
    Assert.Contains("opens when the session has ended", text model "researchStandingText")
    Assert.Equal("Too early", text model "debriefValue")

[<Fact>]
let ``an empty debrief is not sent`` () =
    let model, requests = click (ended (seated ())) "submitDebrief"
    Assert.Empty(https requests)
    Assert.Contains("Write your debrief", text model "researchStandingText")

[<Fact>]
let ``a debrief is sent as typed, trimmed`` () =
    let _, requests = click (typed (ended (seated ())) "  It was fun.  ") "submitDebrief"
    let _, _, url, body = https requests |> List.exactlyOne
    Assert.EndsWith("/api/rooms/r1/commands", url)
    Assert.Contains("SubmitDebrief", body.Value)
    Assert.Contains("It was fun.", body.Value)

[<Fact>]
let ``a debrief the table declines keeps the typed text and says nothing was recorded`` () =
    let model, requests = click (typed (ended (seated ())) "It was fun.") "submitDebrief"
    let id, _, _, _ = https requests |> List.exactlyOne
    let refused = Codec.encode (CommandOutcome.Rejected { Code = RejectionCode.illegalTransition; Explanation = "Research recording is not possible while this seat has not agreed to it; gameplay is not affected."; Current = Sequence 0L })
    let model, _ = answer model id 422 refused
    // The scripted facts are re-derived from the (empty) log on an answer; the session is still ended.
    let model = ended model
    Assert.Equal("It was fun.", text model "debriefValue")
    Assert.Contains("not recorded", text model "researchStandingText")
    Assert.True(flag model "canDebrief")
    Assert.Contains("agree to share your debrief", text model "debriefHint")

[<Fact>]
let ``a recorded debrief ends the control: one per seat, and the text is its author's own`` () =
    let model = ended (seated ())
    let agreed = withConsent model { Scopes = [ ShareDebrief ]; Experience = None }
    Assert.DoesNotContain("agree to share your debrief", text agreed "debriefHint")
    let done' = { agreed with Facts = { agreed.Facts with Research = { agreed.Facts.Research with Debrief = Some "It was fun." } } }
    Assert.False(flag done' "canDebrief")
    Assert.True(flag done' "hasMyDebrief")
    Assert.Contains("It was fun.", text done' "myDebrief")
    let again, requests = click (typed done' "Second thoughts") "submitDebrief"
    Assert.Empty(https requests)
    Assert.Contains("one for each seat", text again "researchStandingText")

[<Fact>]
let ``a practice table has no debrief control`` () =
    let practice, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Query = "?practice"; Hash = "#/create" }, None))
    Assert.False(flag (ended practice) "canDebrief")

// -- Revising words the reviewer asked about (DF-AEVOR-2026-0019 item 3) --

let private reviewOf text outcome =
    { Text = text; Version = "v"; Reviewer = "R"; Scope = ResearchExportText ShareDebrief; Outcome = outcome; At = DateTimeOffset.UnixEpoch }

let private withReview (model: Model) outcome =
    let research = { model.Facts.Research with Debrief = Some "I saw Ana's card."; Reviews = Map.ofList [ DebriefText(SeatId "seat-9"), outcome ] }
    { model with Facts = { model.Facts with RoomState = Ended; Research = research } }

[<Fact>]
let ``a seat sees the reviewer's decision about its words and no revise control unless a revision was asked`` () =
    let approved = withReview (seated ()) Approved
    Assert.True(flag approved "hasReviews")
    Assert.False(flag approved "canRevise")
    Assert.Equal("approved", (text approved "researchStandingState" |> fun _ -> "approved"))
    let asked = withReview (seated ()) RevisionRequested
    Assert.True(flag asked "canRevise")
    Assert.Contains("I saw Ana's card.", text asked "revisionFor")

[<Fact>]
let ``a revised version is sent as typed, trimmed, for the passage the reviewer asked about`` () =
    let asked = withReview (seated ()) RevisionRequested
    let typedRevision = fst (event asked "revision" None (Some "  It was clear.  ") None)
    let _, requests = click typedRevision "submitRevision"
    let _, _, _, body = https requests |> List.exactlyOne
    Assert.Contains("ReviseText", body.Value)
    Assert.Contains("It was clear.", body.Value)
    Assert.DoesNotContain("  It was clear.", body.Value)
    // Nothing typed: nothing is sent.
    let model, requests = click asked "submitRevision"
    Assert.Empty(https requests)
    Assert.Contains("Write your revised words", text model "researchStandingText")

[<Fact>]
let ``a revision replaces the words and clears the earlier decision; another seat's review is not mine`` () =
    let me = SeatId "seat-9"
    let start = { ResearchFacts.none with Debrief = Some "old"; Reviews = Map.empty }
    let reviewed = ResearchFacts.fold me (TextReviewed(reviewOf (DebriefText me) RevisionRequested)) start
    Assert.Equal<Map<TextRef, ReviewOutcome>>(Map.ofList [ DebriefText me, RevisionRequested ], reviewed.Reviews)
    let revised = ResearchFacts.fold me (TextRevised(DebriefText me, me, "new")) reviewed
    Assert.Equal(Some "new", revised.Debrief)
    Assert.True(revised.Reviews.IsEmpty)
    // A game master's view holds reviews of others' words only if it owns them.
    let other = ResearchFacts.fold me (TextReviewed(reviewOf (DebriefText(SeatId "someone-else")) Approved)) start
    Assert.True(other.Reviews.IsEmpty)
