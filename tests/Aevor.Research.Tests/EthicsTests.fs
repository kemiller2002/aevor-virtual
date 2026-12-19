/// Research ethics (DF-AEVOR-2026-0019, E1-E7): what the existing consent,
/// retention and deletion decisions require, tested across the export,
/// summary, timing, comparison, replay and a fork's relabelled history.
module Aevor.Research.Tests.EthicsTests

open System.Text.Json
open Microsoft.FSharp.Reflection
open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Research
open Aevor.Research.Tests.Harness

let private r1 = RoomId "r1"
let private all = { Scopes = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]; Experience = Some Newcomer }
let private none = { Scopes = []; Experience = None }
let private run events issuer command = step r1 events issuer command
let private salt = "ethics-test-salt-0123456789"

let private exportOf (events: EventEnvelope list) =
    Export.build salt (viewerOf events gm) events |> Result.defaultWith (fun r -> failwith r.Explanation)

let private everything (e: ResearchExport) = String.concat "\n" [ e.Json; e.ParticipantsCsv; e.SessionCsv ]

/// gm and ada agree to everything; ben declines. A deal gives both hands.
let private mixed () =
    let events = started r1 [ ada; ben ]
    let events = run events gm (RecordConsent all)
    let events = run events ada (RecordConsent all)
    let events = run events ben (RecordConsent none)
    run events gm (TriggerDraws(OpeningDeal, "o"))

let private handOf events seat = TableState.hand seat (state events)

// ---- E1 ----------------------------------------------------------------------

[<Fact>]
let ``pseudonyms differ between two rooms for the same seat under one salt (E1)`` () =
    let a = Export.pseudonym salt (RoomId "room-a") ada
    let b = Export.pseudonym salt (RoomId "room-b") ada
    Assert.NotEqual<string>(a, b)
    Assert.Equal<string>(a, Export.pseudonym salt (RoomId "room-a") ada)
    Assert.NotEqual<string>(a, Export.pseudonym "another-salt-0123456789" (RoomId "room-a") ada)

[<Fact>]
let ``two rooms' exports share no participant code for the same seat (E1)`` () =
    let one = mixed ()
    let two =
        let events = started (RoomId "r2") [ ada; ben ]
        step (RoomId "r2") events ada (RecordConsent all)
    let exportOne = exportOf one
    let exportTwo = exportOf two
    let adaOne = Export.pseudonym salt r1 ada
    let adaTwo = Export.pseudonym salt (RoomId "r2") ada
    Assert.Contains(adaOne, exportOne.ParticipantsCsv)
    Assert.Contains(adaTwo, exportTwo.ParticipantsCsv)
    Assert.DoesNotContain(adaOne, everything exportTwo)
    Assert.DoesNotContain(adaTwo, everything exportOne)

let private relabelled (room: RoomId) (events: EventEnvelope list) = events |> List.map (fun e -> { e with Room = room })

[<Fact>]
let ``a fork relabels the shared history, so it exports under its own pseudonyms (E1, DF-AEVOR-2026-0011)`` () =
    let parent = mixed ()
    let fork = relabelled (RoomId "fork-1") parent
    Assert.DoesNotContain(Export.pseudonym salt r1 ada, everything (exportOf fork))
    Assert.Contains(Export.pseudonym salt (RoomId "fork-1") ada, (exportOf fork).ParticipantsCsv)

// ---- E2 ----------------------------------------------------------------------

[<Fact>]
let ``the export carries only aggregates and consented text, never private card content (E2)`` () =
    let events = mixed ()
    let events = run events gm (RecordRuling "The door gives way.")
    let card = handOf events ada |> List.head
    let events = run events ada (PlayCard card)
    let export = exportOf events
    let text = everything export

    for seat in [ ada; ben ] do
        for copy in handOf events seat do
            Assert.DoesNotContain(string copy, text)

    // Every event row is seven plain fields; detail is null unless it is consented text or a consent scope.
    use doc = JsonDocument.Parse export.Json

    for row in doc.RootElement.GetProperty("events").EnumerateArray() do
        let names = row.EnumerateObject() |> Seq.map _.Name |> Seq.sort |> List.ofSeq
        Assert.Equal<string list>([ "At"; "Detail"; "Inherited"; "Kind"; "Origin"; "Participant"; "Sequence" ], names)
        let kind = row.GetProperty("Kind").GetString()

        if row.GetProperty("Detail").ValueKind <> JsonValueKind.Null then
            Assert.Contains(kind, [ "ConsentRecorded"; "FrictionFlagged"; "FlagExplained"; "DebriefSubmitted"; "DecisionObserved" ])

    Assert.DoesNotContain("The door gives way.", text)

// ---- E3 ----------------------------------------------------------------------

[<Fact>]
let ``a declining seat's draws, plays and held cards stay out of the session aggregates (E3)`` () =
    let events = mixed ()
    let card = handOf events ada |> List.head
    let events = run events ada (PlayCard card)
    let everyone = Counts.build Counts.defaults events
    let sharing = Counts.buildFor Counts.defaults (set [ gm; ada ]) events
    let adaDrawn = (everyone.Seats |> List.find (fun s -> s.Seat = ada)).Drawn
    let benDrawn = (everyone.Seats |> List.find (fun s -> s.Seat = ben)).Drawn
    Assert.True(benDrawn > 0)
    Assert.Equal(adaDrawn + benDrawn, everyone.Drawn)
    Assert.Equal(adaDrawn, sharing.Drawn)
    Assert.Equal(1, sharing.Played)
    Assert.DoesNotContain(sharing.Seats, fun s -> s.Seat = ben)
    // Ben's held cards are not in the held-but-unused total; Ada's remain.
    Assert.Equal((handOf events ada).Length, sharing.HeldUnused)
    // The total less the shared rows is nothing: it discloses nothing about Ben.
    Assert.Equal(sharing.Drawn, sharing.Seats |> List.sumBy _.Drawn)

[<Fact>]
let ``a session enters comparison on one sharing seat, without the decliner's counts (E3, AV-072)`` () =
    let events = run (mixed ()) gm EndSession
    let record = Compare.record salt events |> Option.defaultWith (fun () -> failwith "not counted")
    let adaDrawn = (record.Counts.Seats |> List.find (fun s -> s.Seat = ada)).Drawn
    Assert.Equal(adaDrawn, record.Counts.Drawn)
    // A session where nobody shares is not counted at all.
    let nobody = run (run (started r1 [ ada; ben ]) ada (RecordConsent none)) gm (TriggerDraws(OpeningDeal, "o"))
    Assert.True((Compare.record salt nobody).IsNone)

// ---- E4 ----------------------------------------------------------------------

[<Fact>]
let ``free text that names a declining seat's private card does not reach the default export; only an approved version does (E4, item 3)`` () =
    let events = mixed ()
    let benCards = handOf events ben
    let named =
        events
        |> List.pick (fun e -> match e.Event with CardMoved(copy, _, _) when copy.Id = List.head benCards -> Some copy.Definition | _ -> None)
    let (CardDefinitionId definition) = named
    let words = $"The other player held {definition} and kept it hidden."
    let events = run events ada (FlagFriction Confusion)
    let flag = (state events).Flags |> Map.toList |> List.find (fun (_, f) -> f.Seat = ada) |> fst
    let events = run events ada (ExplainFlag(flag, words))
    let events = run events gm EndSession
    let events = run events ada (SubmitDebrief words)
    // Ben declined: he cannot add his own words, and nothing is recorded for him.
    Assert.ThrowsAny<exn>(fun () -> run events ben (FlagFriction Friction) |> ignore) |> ignore
    let export = exportOf events
    let text = everything export
    // The default export is structured data: the author's words are not in it.
    Assert.DoesNotContain(words, text)
    Assert.DoesNotContain(definition, text)
    Assert.Contains(Export.pseudonym salt r1 ada, text)

    for copy in benCards do
        Assert.DoesNotContain(string copy, text)

    Assert.DoesNotContain(Export.pseudonym salt r1 ben, text)
    Assert.DoesNotContain("\"ben\"", text)
    // The words reach no other seat: author and game masters only.
    let debrief = events |> List.find (fun e -> match e.Event with DebriefSubmitted _ -> true | _ -> false)
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), debrief.Audience)
    Assert.False(Audience.admits (viewerOf events ben) debrief.Audience)

// ---- E5 ----------------------------------------------------------------------

[<Fact>]
let ``the consent record and the export hold no age, birth date or guardian field (E5)`` () =
    let fields = FSharpType.GetRecordFields typeof<ResearchConsent> |> Array.map _.Name |> List.ofArray
    Assert.Equal<string list>([ "Scopes"; "Experience" ], fields)
    let scopes = FSharpType.GetUnionCases typeof<ConsentScope> |> Array.map _.Name |> List.ofArray
    Assert.Equal<string list>([ "ShareFlags"; "ShareDebrief"; "ShareTiming"; "ShareInExport" ], scopes)

    for entry in Export.dictionary do
        for word in [ "age"; "birth"; "guardian"; "minor"; "dob" ] do
            Assert.DoesNotContain(word, entry.Name.ToLowerInvariant().Replace("message", "").Replace("usage", "").Replace("coverage", ""))

/// The words of a name: `BirthDate` is `birth` and `date`.
let private tokens (name: string) =
    System.Text.RegularExpressions.Regex.Matches(name, "[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")
    |> Seq.map (fun m -> m.Value.ToLowerInvariant())

/// Every union case and field name reachable from the roots, with its owner.
let private reachableNames (roots: System.Type list) : (string * string) list =
    let visited = System.Collections.Generic.HashSet<System.Type>()
    let names = System.Collections.Generic.List<string * string>()

    let rec walk (t: System.Type) =
        if visited.Add t then
            // Only this project's types have names to check...
            if t.Assembly.GetName().Name.StartsWith "Aevor" then
                if FSharpType.IsUnion(t, true) then
                    for case in FSharpType.GetUnionCases(t, true) do
                        names.Add((t.Name, case.Name))
                        for f in case.GetFields() do
                            names.Add((t.Name + "." + case.Name, f.Name))
                            walk f.PropertyType
                elif FSharpType.IsRecord(t, true) then
                    for f in FSharpType.GetRecordFields(t, true) do
                        names.Add((t.Name, f.Name))
                        walk f.PropertyType

            // ...but a list, option, set, map, tuple or array of them is
            // walked through, whichever assembly the container comes from.
            if t.IsGenericType then
                for a in t.GetGenericArguments() do walk a

            if t.IsArray then
                walk (t.GetElementType())

    for root in roots do
        walk root

    List.ofSeq names

let private contractRoots =
    [ typeof<RoomCommand>; typeof<RoomEvent>; typeof<EventEnvelope>; typeof<ResearchConsent>; typeof<TextReview>; typeof<ResearchExport>; typeof<ExportedEvent> ]

[<Fact>]
let ``no contract type, command, event or export field is named for age, birth or guardianship (item 4)`` () =
    let forbidden = set [ "age"; "birth"; "birthday"; "birthdate"; "dob"; "guardian"; "minor"; "born"; "years"; "adult" ]
    let names = reachableNames contractRoots
    Assert.True(names.Length > 100)

    for (owner, name) in names do
        for token in tokens name do
            Assert.False(forbidden.Contains token, $"{owner} has a field or case named {name}")

    for entry in Export.dictionary do
        for token in tokens entry.Name do Assert.False(forbidden.Contains token, entry.Name)

/// The check above is only as wide as its walk. A record that an event holds
/// in a list, an option, a set, a map or a tuple is still part of the
/// contract, and a field added to it must be seen (item 4).
[<Fact>]
let ``the age-field check reaches types held in lists, options, sets, maps and tuples (item 4)`` () =
    let owners = reachableNames contractRoots |> List.map fst |> set

    // `DecksPrepared of PileSetup list`; `ResearchConsent.Experience: Experience option`;
    // `DiceResult.Faces: DieFace list`; `ResearchExport.Dictionary: DictionaryEntry list`.
    for expected in [ "PileSetup"; "Experience"; "DieFace"; "DictionaryEntry"; "DeckEntry" ] do
        Assert.True(owners.Contains expected, $"the walk never reached {expected}")

// ---- E6 ----------------------------------------------------------------------

let private withDebrief () =
    let events = run (mixed ()) ada (FlagFriction Confusion)
    let flag = (state events).Flags |> Map.toList |> List.find (fun (_, f) -> f.Seat = ada) |> fst
    let events = run events ada (ExplainFlag(flag, "Explained words."))
    let events = run events gm (ObserveDecision("choose", Some 12))
    let events = run events gm EndSession
    // The reviewer has approved both passages, so the text is in the export until consent changes.
    approveAll r1 (run events ada (SubmitDebrief "Debrief words."))

[<Fact>]
let ``withdrawal hides a seat from summary, timing, export and comparison (E6, AV-068)`` () =
    let events = withDebrief ()
    // The game master's own consent is off, so ada is the only sharing seat.
    let events = run events gm (RecordConsent none)
    let words = [ "Explained words."; "Debrief words." ]
    let before = everything (exportOf events)
    for w in words do Assert.Contains(w, before)
    Assert.True((Compare.record salt events).IsSome)

    let withdrawn = run events ada (RecordConsent none)
    let summary = SessionSummary.build (viewerOf withdrawn gm) withdrawn |> Result.defaultWith (fun r -> failwith r.Explanation)
    Assert.Empty summary.Flags
    Assert.Empty summary.Debriefs
    let timing = Timing.build withdrawn
    Assert.Empty timing.ActionGaps
    let export = exportOf withdrawn
    for w in words do Assert.DoesNotContain(w, everything export)
    Assert.DoesNotContain(Export.pseudonym salt r1 ada, everything export)
    Assert.True((Compare.record salt withdrawn).IsNone)

[<Fact>]
let ``withdrawal leaves replays to the audience rules, and no other seat ever sees a debrief (E6)`` () =
    let events = run (withDebrief ()) ada (RecordConsent none)
    let seenBy seat =
        events
        |> List.filter (fun e -> Audience.admits (viewerOf events seat) e.Audience)
        |> List.exists (fun e -> match e.Event with DebriefSubmitted _ -> true | _ -> false)

    Assert.True(seenBy ada)
    Assert.True(seenBy gm)
    Assert.False(seenBy ben)

[<Fact>]
let ``a withdrawal made inside a fork hides the inherited text in the fork's reports (E6, DF-AEVOR-2026-0011)`` () =
    let parent = withDebrief ()
    let fork = relabelled (RoomId "fork-1") parent
    Assert.Contains("Debrief words.", everything (exportOf fork))
    let withdrawn = step (RoomId "fork-1") fork ada (RecordConsent none)
    Assert.DoesNotContain("Debrief words.", everything (exportOf withdrawn))
    // Consent is per room: the parent's own reports are unchanged by it.
    Assert.Contains("Debrief words.", everything (exportOf parent))

// ---- AV-136 ------------------------------------------------------------------

[<Fact>]
let ``the export and the timing report do not name who requested a break (AV-136, DF-AEVOR-2026-0004)`` () =
    let events = run (mixed ()) ada RequestBreak
    let breakAt = (events |> List.find (fun e -> e.Event = BreakRequested)).Sequence
    let events = run events gm ResumeSession
    let export = exportOf events
    Assert.DoesNotContain("BreakRequested", everything export)
    let timing = Timing.build events
    Assert.DoesNotContain(timing.ActionGaps, fun g -> g.Before = breakAt || g.After = breakAt)
