module Aevor.Table.Tests.ResearchDecisionTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private flagOf events = (state events).Flags.Keys |> Seq.head

[<Fact>]
let ``one action flags confusion, linked to the exchange and the rules revision (AV-066)`` () =
    let events = step (consenting [ ada; ben ] (started [ ada; ben ])) gm (StartEncounter "The vault")
    let encounter = (state events).ActiveEncounter.Value
    let events = step events gm (AdvanceExchange encounter)
    let exchange = (state events).Encounters[encounter].Exchange
    let flagged = step events ada (FlagFriction Confusion)

    match (added events flagged) with
    | [ e; _link ] ->
        Assert.Equal(SeatsAndGameMasters(set [ ada ]), e.Audience)

        match e.Event with
        | FrictionFlagged(_, Confusion, seat, place, rules) ->
            Assert.Equal(ada, seat)
            Assert.Equal(Some encounter, place.Encounter)
            Assert.Equal(exchange, place.Exchange)
            Assert.Equal(Aevor.Rules.Presets.starterRevision, rules)
        | other -> failwith $"{other}"
    | other -> failwith $"{other.Length} events"

[<Fact>]
let ``a flag outside an encounter has no exchange, and a pause does not block it`` () =
    let paused = step (consenting [ ada ] (started [ ada ])) gm PauseSession
    let flagged = step paused ada (FlagFriction Friction)
    Assert.Equal({ Encounter = None; Exchange = None }, (state flagged).Flags[flagOf flagged].Place)

[<Fact>]
let ``only a seated participant flags`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events (SeatId "stranger") (FlagFriction Confusion)))

[<Fact>]
let ``the flagging seat explains later, once, and nobody else can (AV-066)`` () =
    let flagged = step (consenting [ ada; ben ] (started [ ada; ben ])) ada (FlagFriction Friction)
    let id = flagOf flagged
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run flagged ben (ExplainFlag(id, "no"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run flagged ada (ExplainFlag(id, "   "))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run flagged ada (ExplainFlag(id, String.replicate 2001 "x"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run flagged ada (ExplainFlag(FlagId "ghost", "x"))))
    let explained = step flagged ada (ExplainFlag(id, "  The reaction button was hidden.  "))
    Assert.Equal(Some "The reaction button was hidden.", (state explained).Flags[id].Explanation)
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), (List.last explained).Audience)
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run explained ada (ExplainFlag(id, "again"))))

[<Fact>]
let ``a participant may debrief once, after the session too; only they and the GM see it (AV-067)`` () =
    let ended = step (consenting [ ada; ben ] (started [ ada; ben ])) gm EndSession
    let debriefed = step ended ada (SubmitDebrief "Reactions were hard to find.")
    Assert.Equal("Reactions were hard to find.", (state debriefed).Debriefs[ada])
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), (List.last debriefed).Audience)
    Assert.Equal(RejectionCode.debriefAlreadySubmitted, refusalCode (run debriefed ada (SubmitDebrief "more")))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run ended ben (SubmitDebrief "")))

[<Fact>]
let ``other seats cannot see a flag or a debrief (AV-060)`` () =
    let flagged = step (consenting [ ada; ben ] (started [ ada; ben ])) ada (FlagFriction Confusion)
    let events = step (step flagged gm EndSession) ben (SubmitDebrief "ok")
    let visible seat = events |> List.filter (fun e -> Audience.admits { Seat = seat; Roles = (state events).Seats[seat].Roles } e.Audience)

    let research (list: EventEnvelope list) =
        list |> List.filter (fun e -> match e.Event with FrictionFlagged _ | DebriefSubmitted _ -> true | _ -> false) |> List.length

    Assert.Equal(1, research (visible ada))
    Assert.Equal(1, research (visible ben))
    Assert.Equal(2, research (visible gm))

// ---- Experiments (WI-0011) -------------------------------------------------

let private allScopes = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]
let private consentOf scopes = { Scopes = scopes; Experience = None }

let private rulesPassage rev =
    { Kind = RulePassage; Reference = "rules/3.2"; Revision = rev; Text = "A reaction may be played once." }

[<Fact>]
let ``consent is recorded with its scope, the latest counts, and only the seat and the GM see it (AV-068)`` () =
    let events = step (started [ ada; ben ]) ada (RecordConsent(consentOf [ ShareTiming; ShareFlags; ShareFlags ]))
    let last = List.last events
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), last.Audience)
    Assert.Equal(ConsentRecorded(ada, consentOf [ ShareFlags; ShareTiming ]), last.Event)
    let withdrawn = step events ada (RecordConsent(consentOf []))
    Assert.Equal<ConsentScope list>([], (state withdrawn).Consents[ada].Scopes)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events (SeatId "stranger") (RecordConsent(consentOf []))))

[<Fact>]
let ``without consent research recording is declined and gameplay continues (AV-068)`` () =
    let events = started [ ada; ben ]
    let over = step events gm EndSession
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run events ada (FlagFriction Confusion)))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run over ada (SubmitDebrief "x")))
    Assert.True((run events ada RequestBreak).IsOk)
    Assert.True((run events gm (RecordRuling "The door gives way.")).IsOk)
    let flagsOnly = step events ada (RecordConsent(consentOf [ ShareFlags ]))
    Assert.True((run flagsOnly ada (FlagFriction Confusion)).IsOk)
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run (step flagsOnly gm EndSession) ada (SubmitDebrief "x")))

[<Fact>]
let ``a final debrief is refused until the session has ended, with a typed code and nothing stored (DF-AEVOR-2026-0018)`` () =
    let consented = consenting [ ada; ben ] (started [ ada; ben ])
    let active = consented
    let paused = step consented gm PauseSession
    let draftsKept events =
        Assert.Equal(RejectionCode.sessionNotEnded, refusalCode (run events ada (SubmitDebrief "Too early")))
        Assert.Equal(ResearchDecisions.sessionNotEndedText, (match run events ada (SubmitDebrief "Too early") with Error r -> r.Explanation | Ok _ -> ""))
        Assert.Empty((state events).Debriefs)

    draftsKept active
    draftsKept paused
    // In-play research is still accepted while active or paused.
    Assert.True((run active ada (FlagFriction Confusion)).IsOk)
    Assert.True((run paused ada (FlagFriction Friction)).IsOk)
    // The open room (not started) refuses too, and a reopened (paused) room refuses again.
    let ended = step active gm EndSession
    Assert.True((run ended ada (SubmitDebrief "Now it is time")).IsOk)
    draftsKept (step ended gm ReopenSession)

[<Fact>]
let ``a second debrief with a new command id is refused as already recorded, and the first stands`` () =
    let ended = step (consenting [ ada ] (started [ ada ])) gm EndSession
    let debriefed = step ended ada (SubmitDebrief "First.")
    Assert.Equal(RejectionCode.debriefAlreadySubmitted, refusalCode (run debriefed ada (SubmitDebrief "Second.")))
    Assert.Equal("First.", (state debriefed).Debriefs[ada])
    // Even if the room was reopened afterwards, the truth is the same.
    Assert.Equal(RejectionCode.debriefAlreadySubmitted, refusalCode (run (step debriefed gm ReopenSession) ada (SubmitDebrief "Third.")))

[<Fact>]
let ``ending a session never implies research consent (DF-AEVOR-2026-0018, AV-068)`` () =
    let ended = step (started [ ada ]) gm EndSession
    Assert.Empty((state ended).Consents)
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run ended ada (SubmitDebrief "Not agreed")))
    Assert.Empty((state ended).Debriefs)

[<Fact>]
let ``one-action flags for a rule lookup, an automated operation and a paper step link to the action and package (AV-151)`` () =
    let events = consenting [ ada ] (started [ ada ])
    let basedOn = (state events).Sequence

    for kind in [ RuleLookup; AutomatedOperation; CumbersomeOnPaper ] do
        let command = { envelope ada (FlagFriction kind) with BasedOn = basedOn }
        let after = runEnvelope events command |> ok
        let decided = added events after

        match decided |> List.map _.Event with
        | [ FrictionFlagged(id, k, seat, _, rules); FlagLinked(linked, at) ] ->
            Assert.Equal(kind, k)
            Assert.Equal(ada, seat)
            Assert.Equal(id, linked)
            Assert.Equal(basedOn, at)
            Assert.Equal(Aevor.Rules.Presets.starterRevision, rules)
        | other -> failwith $"{other}"

        Assert.True(decided |> List.forall (fun d -> d.Audience = SeatsAndGameMasters(set [ ada ])))

    let flagged = step events ada (FlagFriction RuleLookup)
    let id = flagOf flagged
    Assert.True((run flagged ada (ExplainFlag(id, "Looked up the reaction limit."))).IsOk)

[<Fact>]
let ``a GM flags a passage, the interpretation becomes a ruling and play continues (AV-141)`` () =
    let events = consenting [ gm ] (started [ ada ])
    let passage = rulesPassage Aevor.Rules.Presets.starterRevision
    let after = step events gm (FlagUncertainty(passage, "Once per roll."))

    match added events after |> List.map (fun e -> e.Audience, e.Event) with
    | [ Table, RulingRecorded(ruling, "Once per roll."); GameMasters, UncertaintyFlagged(_, seat, p, linked, _) ] ->
        Assert.Equal(gm, seat)
        Assert.Equal(passage, p)
        Assert.Equal(ruling, linked)
    | other -> failwith $"{other}"

    Assert.True((run after ada RequestBreak).IsOk)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (FlagUncertainty(passage, "x"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (FlagUncertainty({ passage with Text = " " }, "x"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (FlagUncertainty(passage, " "))))

[<Fact>]
let ``an uncertainty without GM consent still records the ruling but no research flag (AV-141, AV-068)`` () =
    let events = started [ ada ]
    let after = step events gm (FlagUncertainty(rulesPassage Aevor.Rules.Presets.starterRevision, "Once per roll."))
    match added events after |> List.map _.Event with
    | [ RulingRecorded _ ] -> ()
    | other -> failwith $"{other}"

[<Fact>]
let ``a blind playtest is declared once by the GM and author assistance marks the run (AV-140)`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run events gm (RecordAuthorAssistance "I explained Resolve.")))
    let blind = step events gm (DeclareBlindPlaytest " packet-1.0 ")
    Assert.Equal(GameMasters, (List.last blind).Audience)
    Assert.Equal(Some "packet-1.0", (state blind).BlindPacket)
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run blind gm (DeclareBlindPlaytest "packet-2")))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (DeclareBlindPlaytest "p")))
    let assisted = step blind gm (RecordAuthorAssistance "I explained Resolve.")
    Assert.Equal(AuthorAssisted(gm, "I explained Resolve."), (List.last assisted).Event)
    Assert.Equal(GameMasters, (List.last assisted).Audience)

[<Fact>]
let ``an observed decision records seconds or that none was observed, for GMs only, with consent (AV-071)`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run events gm (ObserveDecision("pick a card", Some 20))))
    let consenting = consenting [ gm ] events
    let seen = step consenting gm (ObserveDecision("pick a card", Some 20))
    Assert.Equal(DecisionObserved(gm, "pick a card", Some 20), (List.last seen).Event)
    Assert.Equal(GameMasters, (List.last seen).Audience)
    Assert.Equal(DecisionObserved(gm, "pick a card", None), (List.last (step consenting gm (ObserveDecision("pick a card", None)))).Event)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run consenting gm (ObserveDecision("x", Some -1))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run consenting ada (ObserveDecision("x", Some 3))))
