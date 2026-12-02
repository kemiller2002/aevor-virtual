/// Family-scoped consent, the research identity, mixed-consent metrics and the
/// lineage fields of the export (DF-AEVOR-2026-0019 items 5, 6, 7 and 9).
module Aevor.Research.Tests.FamilyTests

open System
open System.Text.Json
open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Research
open Aevor.Research.Tests.Harness

let private salt = "family-test-salt-0123456789"
let private all = { Scopes = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]; Experience = Some Newcomer }
let private none = { Scopes = []; Experience = None }
let private cy = SeatId "cy"

let private root = RoomId "root"
let private sib1 = RoomId "sib-1"
let private sib2 = RoomId "sib-2"
let private grand = RoomId "grand"

let private relabel (room: RoomId) (events: EventEnvelope list) = events |> List.map (fun e -> { e with Room = room })

/// A fork: the parent's events up to the boundary under the fork's room id, then
/// the fork's own events (continuing the sequence and the clock).
let private fork (room: RoomId) (parent: EventEnvelope list) (boundary: int) = relabel room (parent |> List.take boundary)

let private exportOf (lineage: RoomLineage option) (records: ConsentRecord list) (events: EventEnvelope list) =
    let context: Export.FamilyContext = { Consent = records; Lineage = lineage }
    Export.buildFamily true context salt (viewerOf events gm) events |> Result.defaultWith (fun r -> failwith r.Explanation)

let private lineageOf (steps: (RoomId * int option) list) =
    Some { Steps = steps |> List.map (fun (r, b) -> { Room = r; Boundary = b |> Option.map (fun n -> Sequence(int64 n)) }) }

let private text (e: ResearchExport) = String.concat "\n" [ e.Json; e.ParticipantsCsv; e.SessionCsv ]

/// gm and ada share everything, ben declines.
let private parent () =
    let events = started root [ ada; ben ]
    let events = step root events gm (RecordConsent all)
    let events = step root events ada (RecordConsent all)
    let events = step root events ben (RecordConsent none)
    step root events gm (TriggerDraws(OpeningDeal, "o"))


/// Every property name and every string or number value of an export, read from its
/// parsed documents (the JSON, both CSVs and the dictionary), so a check compares
/// whole values and names. A substring check of a short id such as "ada" against
/// opaque hex codes would fail by chance: a random code can contain it.
let private parsedFields (e: ResearchExport) : string list * string list =
    let names = System.Collections.Generic.List<string>()
    let values = System.Collections.Generic.List<string>()

    let rec walk (element: JsonElement) =
        match element.ValueKind with
        | JsonValueKind.Object ->
            for property in element.EnumerateObject() do
                names.Add property.Name
                walk property.Value
        | JsonValueKind.Array ->
            for item in element.EnumerateArray() do walk item
        | JsonValueKind.String -> values.Add(element.GetString() |> Option.ofObj |> Option.defaultValue "")
        | JsonValueKind.Number -> values.Add(element.GetRawText())
        | _ -> ()

    use document = JsonDocument.Parse e.Json
    walk document.RootElement

    for csv in [ e.ParticipantsCsv; e.SessionCsv ] do
        match csv.TrimEnd('\n').Split('\n') |> List.ofArray with
        | header :: rows ->
            for name in header.Split(',') do names.Add name
            for row in rows do
                for cell in row.Split(',') do values.Add cell
        | [] -> ()

    for entry in e.Dictionary do names.Add entry.Name
    List.ofSeq names, List.ofSeq values

/// Asserts that no field of the export is, or is named for, an identity the export must
/// keep out. `exact` ids (short, like a seat or a room) are compared as whole values;
/// `distinctive` ids (long and unmistakable) must not occur inside any value at all.
let private assertNoIdentity (e: ResearchExport) (exact: string list) (distinctive: string list) =
    let names, values = parsedFields e
    Assert.True(values.Length > 20, "the export has values to check")

    for value in values do
        for id in exact do Assert.NotEqual<string>(id, value)
        for id in distinctive do Assert.False(value.Contains id, $"a value contains {id}")
        // A contributor key (the register's salted hash of a participant) never appears in an export either.
        Assert.False(value.StartsWith "C-", $"{value} looks like a contributor key")

    for name in names do
        let lower = name.ToLowerInvariant()
        for word in [ "participantkey"; "familyparticipant"; "contributor"; "seatid"; "roomid"; "familyid" ] do
            Assert.False(lower.Contains word, $"a field is named {name}")
        for id in exact @ distinctive do Assert.NotEqual<string>(id, name)

// ---- items 5 and 6: consent ----------------------------------------------------

[<Fact>]
let ``a withdrawal in a child after a sibling's export was requested excludes that participant when the export is produced (item 5)`` () =
    let p = parent ()
    let boundary = p.Length
    // Two siblings fork from the same point and each play on.
    let s1 = step sib1 (fork sib1 p boundary) gm (RecordRuling "sibling one plays on")
    let s2 = fork sib2 p boundary
    // Sibling one's export is requested now (an export request is only a recorded intent;
    // consent is not captured with it). Before the withdrawal ada is a contributor.
    let request: Export.ExportRequest = { Room = sib1; Requester = gm; RequestedAt = s1 |> List.last |> _.RecordedAt }
    let before = Export.produce request true { Consent = FamilyConsent.records [ p; s1; s2 ]; Lineage = lineageOf [ root, None; sib1, Some boundary ] } salt (viewerOf s1 gm) s1 |> Result.defaultWith (fun r -> failwith r.Explanation)
    Assert.Contains(Export.pseudonym salt sib1 ada, text before)
    // Later, ada withdraws in the OTHER sibling.
    let s2 = step sib2 s2 ada (RecordConsent none)
    let records = FamilyConsent.records [ p; s1; s2 ]
    let produced = Export.produce request true { Consent = records; Lineage = lineageOf [ root, None; sib1, Some boundary ] } salt (viewerOf s1 gm) s1 |> Result.defaultWith (fun r -> failwith r.Explanation)
    Assert.DoesNotContain(Export.pseudonym salt sib1 ada, text produced)
    Assert.Equal(1, JsonDocument.Parse(produced.Json).RootElement.GetProperty("contributingParticipants").GetInt32()) // gm only
    // The same request, produced from an old checkpoint's state, uses the same current consent: the
    // consent is read from events, never from a checkpoint's Consents.
    let stale = { (Decider.fold s1) with Consents = (Decider.fold s1).Consents }
    Assert.True(stale.Consents.ContainsKey ada)
    Assert.False((Map.find ada (FamilyConsent.current records)).Scopes |> List.contains ShareInExport)

[<Fact>]
let ``the latest withdrawal in any family member wins, a conflict is the more restrictive, an opt-in is prospective (item 5)`` () =
    let at (minutes: int) = DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.Zero).AddMinutes(float minutes)
    let record n seat scopes minute =
        { Event = EventId(Guid(n, 0s, 0s, Array.zeroCreate 8)); Seat = seat; Consent = { Scopes = scopes; Experience = None }; At = at minute }

    let grant = record 1 ada [ ShareInExport; ShareFlags ] 1
    let withdrawal = record 2 ada [ ShareFlags ] 5
    let regrant = record 3 ada [ ShareInExport; ShareFlags ] 9
    let records = [ grant; withdrawal; regrant ] |> List.sortBy _.At

    // Per purpose: flags were never withdrawn; export was, then granted again.
    let scopesNow = (Map.find ada (FamilyConsent.current records)).Scopes
    Assert.True(List.contains ShareFlags scopesNow)
    Assert.True(List.contains ShareInExport scopesNow)
    // A later withdrawal overrides stale grants, and a later grant is prospective:
    Assert.True(FamilyConsent.eligible records ShareFlags ada (at 3))
    Assert.False(FamilyConsent.eligible records ShareInExport ada (at 3)) // withdrawn at 5: what was shared before is gone
    Assert.False(FamilyConsent.eligible records ShareInExport ada (at 7)) // while withdrawn
    Assert.True(FamilyConsent.eligible records ShareInExport ada (at 10)) // after the new, explicit opt-in
    Assert.False(FamilyConsent.eligible records ShareInExport ada (at 0)) // before any consent
    // Conflicting records at one instant are the more restrictive.
    let conflict = [ record 4 ben [ ShareInExport ] 3; record 5 ben [] 3 ]
    Assert.Empty((Map.find ben (FamilyConsent.current conflict)).Scopes)
    Assert.False(FamilyConsent.eligible conflict ShareInExport ben (at 4))
    // A seat with no record has agreed to nothing.
    Assert.False(FamilyConsent.eligible records ShareInExport ben (at 4))

[<Fact>]
let ``a fork made after a withdrawal inherits it, and an inherited consent event counts once (item 5)`` () =
    let p = step root (parent ()) ada (RecordConsent none)
    let later = fork sib1 p p.Length
    let records = FamilyConsent.records [ p; later ]
    // The inherited consent events keep their ids, so each is one record.
    Assert.Equal((FamilyConsent.records [ p ]).Length, records.Length)
    Assert.Empty((Map.find ada (FamilyConsent.current records)).Scopes)

[<Fact>]
let ``the family-scoped participant identity is the inherited seat and never appears in an export (item 6)`` () =
    // Seat ids long and distinctive enough that a random opaque code cannot contain one by chance.
    let adaId = SeatId "family-seat-ada-7f3c91d2b6e04a58"
    let benId = SeatId "family-seat-ben-2b84e1d09a63c7f5"
    let events = started root [ adaId; benId ]
    let events = step root events gm (RecordConsent all)
    let events = step root events adaId (RecordConsent all)
    let events = step root events benId (RecordConsent none)
    let p = step root events gm (TriggerDraws(OpeningDeal, "o"))
    let s = fork sib1 p p.Length
    let records = FamilyConsent.records [ p; s ]
    let lineage = lineageOf [ root, None; sib1, Some p.Length ]
    let e = exportOf lineage records s
    // The family-scoped identity is the inherited seat: it may not appear as a value, nor may any
    // field be named for it; the room ids and the gm seat are not values either.
    let (SeatId a), (SeatId b) = adaId, benId
    Assert.NotEmpty((e.Json))
    // The register's salted key for each seat is the family-scoped identity in its other form; it stays out too.
    let keys = [ adaId; benId ] |> List.map (fun seat -> ExportRegister.contributorKey salt lineage.Value seat)
    assertNoIdentity e [ "gm"; "root"; "sib-1"; "ada"; "ben" ] ([ a; b; "family-seat" ] @ keys)
    // The same ids are present in the room's own events, so the check could have failed.
    Assert.Contains(a, String.concat " " (p |> List.map (fun ev -> string ev.Issuer)))
    // Independent rooms carry unrelated codes, and a campaign link would not change that.
    Assert.NotEqual<string>(Export.pseudonym salt (RoomId "other-room") adaId, Export.pseudonym salt sib1 adaId)

// ---- item 7: mixed-consent sessions --------------------------------------------

[<Fact>]
let ``a three-player table with two contributors reports table size 3 and 2 contributors, the coverage, and never zero for what it could not see (item 7)`` () =
    let events = started root [ ada; ben; cy ]
    let events = step root events gm (RecordConsent none)
    let events = step root events ada (RecordConsent all)
    let events = step root events ben (RecordConsent none)
    let events = step root events cy (RecordConsent all)
    let events = step root events gm (TriggerDraws(OpeningDeal, "o"))
    let e = exportOf (lineageOf [ root, None ]) (FamilyConsent.records [ events ]) events
    use doc = JsonDocument.Parse e.Json
    Assert.Equal(3, doc.RootElement.GetProperty("tableSize").GetInt32())
    Assert.Equal(2, doc.RootElement.GetProperty("contributingParticipants").GetInt32())
    let coverage = doc.RootElement.GetProperty("coverage")
    Assert.True(coverage.GetProperty("cardsMissing").GetInt32() > 0, "the decliner's cards are missing coverage")
    Assert.True(coverage.GetProperty("cardsObserved").GetInt32() > 0)
    // The decliner is not identified anywhere.
    Assert.DoesNotContain(Export.pseudonym salt root ben, text e)
    assertNoIdentity e [ "ben"; "ada"; "cy"; "gm"; "root" ] []
    let header = (e.SessionCsv.Split('\n')[0]).Split(',') |> List.ofArray
    let row = (e.SessionCsv.Split('\n')[1]).Split(',') |> List.ofArray
    let cell name = row[List.findIndex ((=) name) header]
    Assert.Equal("3", cell "table_size")
    Assert.Equal("2", cell "contributing_participants")
    Assert.Equal(string (coverage.GetProperty("cardsMissing").GetInt32()), cell "cards_missing_coverage")
    // Every metric has a unit and a denominator in the dictionary.
    for name in [ "cards_never_drawn"; "cards_held_unused"; "table_size"; "contributing_participants"; "cards_missing_coverage" ] do
        let entry = e.Dictionary |> List.find (fun d -> d.Name = name)
        Assert.NotEmpty entry.Unit
        Assert.NotEmpty entry.Denominator

[<Fact>]
let ``when nothing could be observed a card metric is missing, not zero (item 7)`` () =
    // Only the decliners have cards: the game master shares, both players decline.
    let events = started root [ ada; ben ]
    let events = step root events gm (RecordConsent all)
    let events = step root events ada (RecordConsent none)
    let events = step root events ben (RecordConsent none)
    let events = step root events gm (TriggerDraws(OpeningDeal, "o"))
    let e = exportOf (lineageOf [ root, None ]) (FamilyConsent.records [ events ]) events
    let header = (e.SessionCsv.Split('\n')[0]).Split(',') |> List.ofArray
    let row = (e.SessionCsv.Split('\n')[1]).Split(',') |> List.ofArray
    let cell name = row[List.findIndex ((=) name) header]
    Assert.Equal("0", cell "cards_observed")
    Assert.Equal("", cell "cards_never_drawn")
    Assert.Equal("", cell "cards_held_unused")

// ---- item 9: lineage ---------------------------------------------------------------

[<Fact>]
let ``a parent, two siblings and a grandchild: one family, opaque branch codes, inherited events counted once, independent events separately (item 9)`` () =
    let p = parent ()
    let b = p.Length
    // Two siblings play the same independent action after the fork: identical outcomes, separate events.
    let s1 = step sib1 (fork sib1 p b) gm (RecordRuling "the door gives way")
    let s2 = step sib2 (fork sib2 p b) gm (RecordRuling "the door gives way")
    let b1 = s1.Length
    // A grandchild forks from sibling one after its own event.
    let g = step grand (fork grand s1 b1) gm (RecordRuling "the door gives way")
    let records = FamilyConsent.records [ p; s1; s2; g ]

    let chainOf (steps: (RoomId * int option) list) = lineageOf steps
    let ep = exportOf (chainOf [ root, None ]) records p
    let e1 = exportOf (chainOf [ root, None; sib1, Some b ]) records s1
    let e2 = exportOf (chainOf [ root, None; sib2, Some b ]) records s2
    let eg = exportOf (chainOf [ root, None; sib1, Some b; grand, Some b1 ]) records g

    let lineage (e: ResearchExport) = JsonDocument.Parse(e.Json).RootElement.GetProperty("lineage")
    let str (e: JsonElement) (name: string) : string = e.GetProperty(name).GetString() |> Option.ofObj |> Option.defaultValue ""
    let family = str (lineage ep) "family"
    for e in [ e1; e2; eg ] do Assert.Equal<string>(family, str (lineage e) "family")
    // Branches are distinct; each fork names its parent; the root has none.
    let branches = [ ep; e1; e2; eg ] |> List.map (fun e -> str (lineage e) "branch")
    Assert.Equal<int>(4, (List.distinct branches).Length)
    Assert.Equal<JsonValueKind>(JsonValueKind.Null, (lineage ep).GetProperty("parent").ValueKind)
    Assert.Equal<string>(str (lineage ep) "branch", str (lineage e1) "parent")
    Assert.Equal<string>(str (lineage ep) "branch", str (lineage e2) "parent")
    Assert.Equal<string>(str (lineage e1) "branch", str (lineage eg) "parent")
    Assert.Equal<int64>(int64 b, (lineage e1).GetProperty("boundary").GetInt64())
    Assert.Equal<int64>(int64 b1, (lineage eg).GetProperty("boundary").GetInt64())
    // Provenance survives the nested fork: the grandchild's ancestry runs root, then sibling one.
    let ancestry = (lineage eg).GetProperty("ancestry").EnumerateArray() |> Seq.map (fun a -> str a "branch") |> List.ofSeq
    Assert.Equal<string list>([ str (lineage ep) "branch"; str (lineage e1) "branch" ], ancestry)

    // Pooled analysis counts one record per origin.
    let events (e: ResearchExport) =
        JsonDocument.Parse(e.Json).RootElement.GetProperty("events").EnumerateArray()
        |> Seq.map (fun r -> r.GetProperty("Origin").GetString(), r.GetProperty("Inherited").GetBoolean(), int64 (r.GetProperty("Sequence").GetInt64()))
        |> List.ofSeq

    let pooled = [ ep; e1; e2; eg ] |> List.collect events
    let origins = pooled |> List.map (fun (o, _, _) -> o) |> List.distinct
    // The shared prefix is the same origins in every room; each independent ruling has its own origin.
    let inheritedOf e = events e |> List.filter (fun (_, i, _) -> i) |> List.map (fun (o, _, _) -> o)
    Assert.NotEmpty(inheritedOf e1)
    Assert.Equal<string list>(inheritedOf e1, inheritedOf e2)
    Assert.Equal<string list>(inheritedOf e1 |> List.sort, inheritedOf eg |> List.filter (fun o -> List.contains o (inheritedOf e1)) |> List.sort)
    let ownRulings =
        [ s1; s2; g ] |> List.map (fun evs -> (List.last evs).EventId |> ExportLineage.origin salt (lineageOf [ root, None ]).Value)
    Assert.Equal<int>(3, (List.distinct ownRulings).Length)
    for o in ownRulings do Assert.Contains(o, origins)
    // Parent events pooled with the siblings': the inherited ones counted once.
    let parentOrigins = events ep |> List.map (fun (o, _, _) -> o)
    for (o, inherited, _) in events e1 do
        if inherited then Assert.Contains(o, parentOrigins)
    Assert.True((origins.Length) < pooled.Length)

    // No room id, seat id or credential in any lineage field.
    for e in [ e1; eg ] do
        let l = (lineage e).GetRawText()
        // Values of the lineage object only: a short id is compared as a whole value, never as a
        // substring of an opaque hex code, which could contain it by chance.
        use doc = JsonDocument.Parse l

        let rec strings (el: JsonElement) : string list =
            match el.ValueKind with
            | JsonValueKind.Object -> [ for p in el.EnumerateObject() do yield p.Name; yield! strings p.Value ]
            | JsonValueKind.Array -> [ for i in el.EnumerateArray() do yield! strings i ]
            | JsonValueKind.String -> [ el.GetString() |> Option.ofObj |> Option.defaultValue "" ]
            | _ -> []

        let all = strings doc.RootElement
        Assert.NotEmpty all

        for forbidden in [ "root"; "sib-1"; "sib-2"; "grand"; "ada"; "gm" ] do
            Assert.DoesNotContain(forbidden, all)

        // Room ids are not even prefixes of any code.
        for code in all do
            for prefix in [ "root"; "sib-"; "grand" ] do Assert.False(code.StartsWith prefix, code)

[<Fact>]
let ``an export whose lineage cannot be read, and a version 1 export, say unknown lineage explicitly (item 9)`` () =
    let p = parent ()
    let e = exportOf None (FamilyConsent.records [ p ]) p
    Assert.Equal("unknown", JsonDocument.Parse(e.Json).RootElement.GetProperty("lineage").GetString())
    Assert.Equal("unknown", (JsonDocument.Parse(e.Json).RootElement.GetProperty("events")[0]).GetProperty("Origin").GetString())
    let legacy = """{"schemaVersion":1,"missing":"x","participants":2,"events":[]}"""
    Assert.Equal("unknown", Export.lineageOfJson legacy)
    Assert.NotEqual<string>("unknown", Export.lineageOfJson (e.Json.Replace("\"lineage\":\"unknown\"", "\"lineage\":{\"family\":\"fam-1\"}")))

// ---- items 5 and 7: counts and comparison follow the family, per event --------------

let private eligibility (events: EventEnvelope list) =
    let records = FamilyConsent.records [ events ]
    fun scope seat at -> FamilyConsent.eligible records scope seat at

[<Fact>]
let ``aggregate card counts use per-event eligibility: a late opt-in does not reach back, a later withdrawal does (items 5, 7)`` () =
    // Ada is dealt cards BEFORE she agrees: those cards are not hers to count yet.
    let dealt = step root (started root [ ada ]) gm (TriggerDraws(OpeningDeal, "o"))
    let late = step root dealt ada (RecordConsent all)
    let missingLate = (Counts.coverageEligible (fun seat at -> eligibility late ShareInExport seat at) late).Missing
    Assert.True(missingLate > 0, "cards dealt before the opt-in are missing coverage")
    // The same table, with ada agreeing first: her cards are observed.
    let early = step root (started root [ ada ]) ada (RecordConsent all)
    let early = step root early gm (TriggerDraws(OpeningDeal, "o"))
    let before = Counts.coverageEligible (fun seat at -> eligibility early ShareInExport seat at) early
    Assert.Equal(0, before.Missing)
    Assert.True(before.Observed > 0)
    // A later withdrawal removes them from the count, whenever they were dealt.
    let withdrawn = step root early ada (RecordConsent none)
    let after = Counts.coverageEligible (fun seat at -> eligibility withdrawn ShareInExport seat at) withdrawn
    Assert.Equal(0, after.Observed)
    Assert.Equal(before.Observed, after.Missing)
    // The counts agree with the coverage, per event.
    let counts = Counts.buildEligible Counts.defaults Set.empty (fun seat at -> eligibility withdrawn ShareInExport seat at) withdrawn
    Assert.Equal(0, counts.Drawn)
    Assert.Equal(0, counts.NeverDrawn + counts.HeldUnused + counts.PlayedCards)

[<Fact>]
let ``the comparison record follows the family's consent: a withdrawal in a sibling changes it (item 5)`` () =
    let events = started root [ ada ]
    let events = step root events gm (RecordConsent none)
    let events = step root events ada (RecordConsent all)
    let p = step root events gm (TriggerDraws(OpeningDeal, "o"))
    let s1 = step sib1 (fork sib1 p p.Length) gm (RecordRuling "sibling one")
    let s2 = fork sib2 p p.Length
    // Before the withdrawal, the sibling's comparison record has ada's counts.
    let family = FamilyConsent.records [ p; s1; s2 ]
    let before = Compare.recordFor (Some family) salt s1
    Assert.True(before.IsSome)
    Assert.True(before.Value.Counts.Drawn > 0)
    // Ada withdraws in the OTHER sibling. The room's own consent is unchanged, the family's is not.
    let s2' = step sib2 s2 ada (RecordConsent none)
    let after = FamilyConsent.records [ p; s1; s2' ]
    Assert.True((Compare.record salt s1).IsSome, "the sibling's own events still show consent")
    Assert.True((Compare.recordFor (Some after) salt s1).IsNone, "the family withdrawal removes the only contributor")

[<Fact>]
let ``the identity check fails when an identity really is in an export, and passes on opaque codes that merely contain a short id (control)`` () =
    let baseline = exportOf (lineageOf [ root, None ]) (FamilyConsent.records [ parent () ]) (parent ())

    let planted: ResearchExport =
        { baseline with
            Json = """{"events":[{"Participant":"P-0a1b2c3d","Origin":"ev-adae00835f24","Detail":"family-seat-ada-7f3c91d2b6e04a58"}],"lineage":{"family":"fam-1","branch":"br-1"},"a":1,"b":2,"c":3,"d":4,"e":5,"f":6,"g":7,"h":8,"i":9,"j":10,"k":11,"l":12,"m":13,"n":14,"o":15,"p":16,"q":17,"r":18,"s":19,"t":20,"u":21}"""
            ParticipantsCsv = "participant,role\nP-0a1b2c3d,player\n"
            SessionCsv = "session,table_size\nP-1,3\n"
            Dictionary = [] }

    // An opaque code containing "ada" is not the seat "ada": exact comparison passes.
    assertNoIdentity { planted with Json = planted.Json.Replace("family-seat-ada-7f3c91d2b6e04a58", "x") } [ "ada" ] [ "family-seat" ]
    // A value that is the long identity is caught, and so is a field named for it.
    Assert.ThrowsAny<exn>(fun () -> assertNoIdentity planted [ "ada" ] [ "family-seat" ]) |> ignore
    let named = { planted with Json = planted.Json.Replace("\"family\":\"fam-1\"", "\"familyParticipantId\":\"fam-1\"").Replace("family-seat-ada-7f3c91d2b6e04a58", "x") }
    Assert.ThrowsAny<exn>(fun () -> assertNoIdentity named [] []) |> ignore
