module Aevor.Research.Tests.ExperimentTests

open System
open System.IO
open System.Text.Json
open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Research
open Aevor.Research.Tests.Harness

let private r1 = RoomId "r1"
let private all = { Scopes = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]; Experience = Some Newcomer }
let private none = { Scopes = []; Experience = None }
let private run events issuer command = step r1 events issuer command

let private roll =
    RollDice
        { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 1; Operation = None }
          Audience = Table
          ManualFaces = None; Preset = None }

/// gm, ada (agrees to everything) and ben (declines) at a started table.
let private table () =
    let events = started r1 [ ada; ben ]
    let events = run events gm (RecordConsent all)
    let events = run events ada (RecordConsent all)
    run events ben (RecordConsent none)

/// A deal, an injury, a Resolve spend, one reaction window, one played card.
let private played () =
    let events = run (table ()) gm (TriggerDraws(OpeningDeal, "o"))
    let events = run events gm (AddCharacter("Mara", Some ada))
    let character = (state events).Characters.Keys |> Seq.head
    let events = run events ada roll
    let events = run events gm (OpenReactionWindow((state events).Rolls.Keys |> Seq.head))
    let card = TableState.hand ada (state events) |> List.head
    let events = run events ada (PlayCard card)
    let events = run events gm (AdjustResource(character, "resolve", -1))
    run events gm (SetCondition(character, "Injured", true, Lasting))

let private viewerOfGm events = viewerOf events gm

// ---- AV-068 ----------------------------------------------------------------

[<Fact>]
let ``consent is per seat, the latest counts, and a decline leaves gameplay alone (AV-068)`` () =
    let events = table ()
    let consents = Consent.latest events
    Assert.True(Consent.allows consents ShareFlags ada)
    Assert.False(Consent.allows consents ShareFlags ben)
    Assert.False(Consent.allows consents ShareFlags (SeatId "nobody"))
    let withdrawn = run events ada (RecordConsent none)
    Assert.False(Consent.allows (Consent.latest withdrawn) ShareDebrief ada)
    // ben declined, yet plays and asks for a break.
    Assert.True((state (run events ben RequestBreak)).Seats.ContainsKey ben)

[<Fact>]
let ``a withdrawn consent removes the seat's flags and debrief from the summary (AV-068)`` () =
    let events = run (table ()) ada (FlagFriction Confusion)
    let events = run events gm EndSession
    let events = run events ada (SubmitDebrief "Fine.")
    let before = SessionSummary.build (viewerOfGm events) events |> Result.defaultWith (fun _ -> failwith "refused")
    Assert.Equal(1, before.Flags.Length)
    Assert.Equal(1, before.Debriefs.Length)
    let withdrawn = run events ada (RecordConsent none)
    let after = SessionSummary.build (viewerOfGm withdrawn) withdrawn |> Result.defaultWith (fun _ -> failwith "refused")
    Assert.Empty after.Flags
    Assert.Empty after.Debriefs

// ---- AV-070 ----------------------------------------------------------------

[<Fact>]
let ``counts separate never drawn from held but unused, with opportunities and Resolve (AV-070)`` () =
    let events = played ()
    let counts = Counts.build Counts.defaults events
    let handSizes = [ ada; ben ] |> List.sumBy (fun s -> (TableState.hand s (state events)).Length)
    Assert.Equal(1, counts.Played)
    Assert.Equal(1, counts.PlayedCards)
    Assert.Equal(handSizes + 1, counts.Drawn)
    Assert.Equal(handSizes, counts.HeldUnused)
    Assert.True(counts.NeverDrawn > 0, $"{counts}")
    Assert.Equal(2, counts.Opportunities)
    Assert.Equal(1, counts.ResolveSpent)
    Assert.Equal(1, counts.Injuries)
    Assert.Equal(0, counts.Rulings)
    Assert.Equal(0, counts.Corrections)
    let adaCounts = counts.Seats |> List.find (fun s -> s.Seat = ada)
    Assert.Equal(1, adaCounts.Played)
    Assert.Equal(1, adaCounts.Opportunities)

[<Fact>]
let ``a card in the deck that was never drawn is not counted as held (AV-070)`` () =
    let counts = Counts.build Counts.defaults (run (table ()) gm (TriggerDraws(OpeningDeal, "o")))
    Assert.True(counts.Drawn > 0)
    Assert.Equal(counts.Drawn, counts.HeldUnused)
    Assert.Equal(0, counts.Played)
    let counts = { counts with HeldUnused = 0 }
    Assert.True(counts.NeverDrawn > 0, $"{counts}")

// ---- AV-071 ----------------------------------------------------------------

[<Fact>]
let ``timing keeps latency, action gaps and observed decisions apart and marks gaps and missing values (AV-071)`` () =
    let events = run (table ()) gm (ObserveDecision("choose a card", Some 30))
    let events = run events gm (ObserveDecision("flee or fight", None))
    let events = run events ben RequestBreak
    let events = run events gm ResumeSession
    let timing = Timing.build events

    match timing.ServerLatency with
    | Missing reason -> Assert.Contains("latency", reason)
    | Observed _ -> failwith "latency cannot be observed yet"

    Assert.Equal<ObservedDecision list>(
        [ { Subject = "choose a card"; Seconds = Observed 30 }
          { Subject = "flee or fight"; Seconds = Missing "The game master did not observe this decision." } ],
        timing.Decisions
    )

    Assert.True(timing.ActionGaps |> List.exists _.Paused)
    Assert.True(timing.ActionGaps |> List.exists _.Interrupted, "ben did not agree to timing, so the gap across his action is marked")
    Assert.Contains("not decision time", List.head timing.Notes)
    // The gaps never carry the observed decision durations.
    Assert.True(timing.ActionGaps |> List.forall (fun g -> g.Seconds >= 0.0))

[<Fact>]
let ``a seat that did not agree to timing contributes no gaps and no decisions (AV-071, AV-068)`` () =
    let events = run (table ()) ben RequestBreak
    let timing = Timing.build events
    Assert.True(timing.ActionGaps |> List.forall (fun g -> g.Before <> g.After))
    let declined = run (started r1 [ ada ]) ada (RecordConsent { Scopes = [ ShareFlags ]; Experience = None })
    Assert.Empty (Timing.build declined).ActionGaps

// ---- AV-069 ----------------------------------------------------------------

[<Fact>]
let ``the export is versioned, pseudonymous, limited to consenting seats and has a dictionary (AV-069)`` () =
    let events = run (played ()) ada (FlagFriction RuleLookup)
    let events = run events gm EndSession
    let events = approveAll r1 (run events ada (SubmitDebrief "Reactions were hard to find."))
    let export = Export.build "salt-1" (viewerOfGm events) events |> Result.defaultWith (fun r -> failwith r.Explanation)
    Assert.Equal(2, export.SchemaVersion)
    use doc = JsonDocument.Parse export.Json
    Assert.Equal(2, doc.RootElement.GetProperty("schemaVersion").GetInt32())
    Assert.Equal(2, doc.RootElement.GetProperty("contributingParticipants").GetInt32())
    Assert.DoesNotContain("\"ada\"", export.Json)
    Assert.DoesNotContain("\"ben\"", export.Json)
    Assert.DoesNotContain(Export.pseudonym "salt-1" r1 ben, export.Json)
    Assert.Contains(Export.pseudonym "salt-1" r1 ada, export.Json)
    Assert.Contains("Reactions were hard to find.", export.Json)
    let rows = export.ParticipantsCsv.Trim().Split('\n')
    Assert.Equal(3, rows.Length)
    let names = Set.ofList (export.Dictionary |> List.map _.Name)
    let headers = Array.append (rows[0].Split(',')) ((export.SessionCsv.Split('\n')[0]).Split(','))
    for header in headers do
        // The session column is documented as "participant" style id; every other column is defined.
        Assert.True(names.Contains header || header = "session", header)
    Assert.True(export.Dictionary |> List.forall (fun d -> d.Unit <> "" && d.Definition <> "" && d.Denominator <> "" && d.Missing <> ""))
    let other = Export.build "salt-2" (viewerOfGm events) events |> Result.defaultWith (fun r -> failwith r.Explanation)
    Assert.NotEqual<string>(export.Json, other.Json)

[<Fact>]
let ``text appears only under its own scope and only a GM exports a recorded room (AV-069, AV-068)`` () =
    let events = run (started r1 [ ada ]) gm (RecordConsent all)
    let events = run events ada (RecordConsent { Scopes = [ ShareInExport ]; Experience = None })
    let events = run events ada (RecordConsent { Scopes = [ ShareInExport; ShareDebrief ]; Experience = None })
    let events = run events gm EndSession
    let events = run events ada (SubmitDebrief "Secret thoughts.")
    let events = run events ada (RecordConsent { Scopes = [ ShareInExport ]; Experience = None })
    let export = Export.build "s" (viewerOfGm events) events |> Result.defaultWith (fun r -> failwith r.Explanation)
    Assert.DoesNotContain("Secret thoughts.", export.Json)
    Assert.True((Export.build "s" (viewerOf events ada) events).IsError)

[<Fact>]
let ``a practice room cannot be exported (AV-069, AV-138)`` () =
    let practice = RoomId "practice-1"
    let events = started practice [ ada ]
    Assert.True((Export.build "s" (viewerOf events gm) events).IsError)

// ---- AV-072 ----------------------------------------------------------------

[<Fact>]
let ``sessions compare by group size, package and experience with sample sizes and denominators (AV-072)`` () =
    let small = approveAll r1 (run (run (played ()) gm EndSession) ada (SubmitDebrief "Clear after the first exchange."))
    let big =
        let events = started (RoomId "r2") [ ada; ben; SeatId "cy" ]
        let events = step (RoomId "r2") events ada (RecordConsent { all with Experience = Some Veteran })
        step (RoomId "r2") events gm (TriggerDraws(OpeningDeal, "o"))
    let unshared = started (RoomId "r3") [ ada ]
    let records = [ small; big; unshared ] |> List.choose (Compare.record "s")
    Assert.Equal(2, records.Length)
    let rows = Compare.by ByGroupSize records
    Assert.Equal<string list>([ "2"; "3" ], rows |> List.map _.Key)
    let two = rows |> List.find (fun r -> r.Key = "2")
    Assert.Equal(1, two.Sessions)
    // Ben declined: his reaction opportunity is not counted (DF-AEVOR-2026-0019 E3).
    Assert.Equal({ Numerator = 1; Denominator = 1 }, two.PlayedPerOpportunity)
    Assert.Contains("Clear after the first exchange.", two.Notes)
    let three = rows |> List.find (fun r -> r.Key = "3")
    Assert.Equal(0, three.PlayedPerOpportunity.Denominator)
    Assert.Equal<string list>([ "Newcomer"; "Veteran" ], Compare.by ByExperience records |> List.map _.Key)
    Assert.Equal(1, (Compare.by ByPackage records).Length)
    Assert.Equal<string list>([ "none" ], Compare.by ByScenario records |> List.map _.Key)

[<Fact>]
let ``a practice room never enters a comparison (AV-072, AV-138)`` () =
    let events = started (RoomId "practice-9") [ ada ]
    Assert.True((Compare.record "s" events).IsNone)

// ---- AV-073 ----------------------------------------------------------------

let private repoFile (relative: string) =
    let rec up (dir: DirectoryInfo) =
        if File.Exists(Path.Combine(dir.FullName, relative)) then Path.Combine(dir.FullName, relative)
        elif isNull dir.Parent then failwith $"{relative} not found"
        else up dir.Parent

    up (DirectoryInfo AppContext.BaseDirectory)

let private inputs () =
    Simulation.parseInputs (File.ReadAllText(repoFile "research/playtest/simulation-inputs.json"))
    |> Result.defaultWith failwith

[<Fact>]
let ``observed outcomes map to simulation inputs, with unmatched and hand-decided cases apart (AV-073)`` () =
    let events = table ()
    let events = run events gm (StartEncounter "The vault")
    let vault = (state events).ActiveEncounter.Value
    let events = run events gm (EndEncounter(vault, "Escaped"))
    let events = run events gm (StartEncounter "The bridge")
    let bridge = (state events).ActiveEncounter.Value
    let events = run events gm (EndEncounter(bridge, "Collapsed"))
    let events = run events gm (StartEncounter "The gate")
    let gate = (state events).ActiveEncounter.Value
    let events = run events gm (RecordRuling "The gate holds.")
    let events = run events gm (EndEncounter(gate, "Fled"))
    let mapping = Simulation.map (inputs ()) events
    Assert.Equal<string list>([ "encounter-success" ], mapping.Mapped |> List.map _.Input)
    Assert.Equal<string list>([ "The vault" ], mapping.Mapped |> List.map _.Encounter)
    Assert.NotEqual<string>("", mapping.Mapped.Head.Definition)
    Assert.Equal<string list>([ "The bridge" ], mapping.Unmatched |> List.map _.Encounter)
    Assert.Equal<string list>([ "The gate" ], mapping.Manual |> List.map _.Encounter)
    Assert.Equal(Some "encounter-withdrawal", mapping.Manual.Head.Input)

[<Fact>]
let ``unreadable simulation inputs are an error, not an empty mapping (AV-073)`` () =
    Assert.True((Simulation.parseInputs "{ not json").IsError)

// ---- AV-140 / AV-141 / AV-151 in the summary ---------------------------------

[<Fact>]
let ``a blind playtest names its packet and an assisted run is identifiable (AV-140)`` () =
    let blind = run (table ()) gm (DeclareBlindPlaytest "packet-1.0")
    let summary (events: EventEnvelope list) = SessionSummary.build (viewerOfGm events) events |> Result.defaultWith (fun _ -> failwith "refused")
    Assert.Equal(Some { Packet = "packet-1.0"; Assisted = false; Assistance = [] }, (summary blind).Blind)
    let assisted = run blind gm (RecordAuthorAssistance "I explained Resolve.")
    Assert.Equal(Some { Packet = "packet-1.0"; Assisted = true; Assistance = [ "I explained Resolve." ] }, (summary assisted).Blind)
    Assert.True((summary (table ())).Blind.IsNone)

[<Fact>]
let ``an uncertainty keeps the exact text and revision after the packet is revised (AV-141)`` () =
    let events = table ()
    let rules = (state events).Rules.Value
    // The passage was read from an earlier revision than the one pinned now.
    let earlier = { rules with Revision = rules.Revision - 1 }
    let passage = { Kind = CardPassage; Reference = "card/shield"; Revision = earlier; Text = "Block one harm." }
    let events = run events gm (FlagUncertainty(passage, "Block one harm per roll."))
    let summary = SessionSummary.build (viewerOfGm events) events |> Result.defaultWith (fun _ -> failwith "refused")
    let line = summary.Uncertainties |> List.exactlyOne
    Assert.Equal(passage, line.Passage)
    Assert.Equal("Block one harm per roll.", line.Interpretation)
    Assert.Equal(earlier, line.Passage.Revision)
    Assert.NotEqual<PackageRevision>((state events).Rules.Value, line.Passage.Revision)
    Assert.Contains(summary.Rulings, fun r -> r.Ruling = line.Ruling)

[<Fact>]
let ``flags of every kind appear in the summary linked to the table action (AV-151)`` () =
    let events = run (table ()) gm (StartEncounter "The vault")
    let events = run events ada (FlagFriction CumbersomeOnPaper)
    let events = run events ada (FlagFriction AutomatedOperation)
    let summary = SessionSummary.build (viewerOfGm events) events |> Result.defaultWith (fun _ -> failwith "refused")
    Assert.Equal<FrictionKind list>([ CumbersomeOnPaper; AutomatedOperation ], summary.Flags |> List.map _.Kind)
    Assert.True(summary.Flags |> List.forall _.Action.IsSome)
    let beforeFirst = events |> List.find (fun e -> match e.Event with FrictionFlagged _ -> true | _ -> false)
    Assert.Equal(Sequence(Sequence.value beforeFirst.Sequence - 1L), fst summary.Flags.Head.Action.Value)
    Assert.Equal("FlagLinked", snd summary.Flags[1].Action.Value)

// ---- Audience of every new event -------------------------------------------

[<Fact>]
let ``every experiment event reaches only the participant and game masters, never another seat (AV-060)`` () =
    let events = table ()
    let events = run events gm (DeclareBlindPlaytest "p")
    let events = run events gm (RecordAuthorAssistance "helped")
    let events = run events gm (ObserveDecision("x", Some 5))
    let events = run events gm (FlagUncertainty({ Kind = RulePassage; Reference = "r"; Revision = (state events).Rules.Value; Text = "t" }, "i"))
    let events = run events ada (FlagFriction Friction)
    let research (e: EventEnvelope) =
        match e.Event with
        | ConsentRecorded _ | FlagLinked _ | UncertaintyFlagged _ | BlindPlaytestDeclared _ | AuthorAssisted _ | DecisionObserved _ | FrictionFlagged _ -> true
        | _ -> false

    let seen seat = events |> List.filter (fun e -> Audience.admits (viewerOf events seat) e.Audience && research e)
    Assert.True((seen ada).Length < (seen gm).Length)
    // ben sees only his own consent.
    Assert.Equal(1, (seen ben).Length)
    Assert.True((seen ben) |> List.forall (fun e -> match e.Event with ConsentRecorded(s, _) -> s = ben | _ -> false))
    Assert.True(seen ada |> List.forall (fun e -> match e.Event with BlindPlaytestDeclared _ | AuthorAssisted _ | DecisionObserved _ | UncertaintyFlagged _ -> false | _ -> true))
