module App.Engine.Tests.PackageTests

// The room's pinned rules package at a real table (AV-008, WI-0060): read from
// the host after taking a seat, it names the cards, gives the package name and
// version shown in play, and is read again when the table names a card it
// did not hold.

open System
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol
open Aevor.Engine.ServerWire

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = ""; Hash = "" }
let private initialize hash = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Hash = hash }, None))
let private event (model: Model) name value = Update.step (Some model) (Event(name, None, Some value, None))
let private eventKey (model: Model) name key value = Update.step (Some model) (Event(name, Some key, Some value, None))
let private https (requests: Request list) = requests |> List.choose (function | Http(id, m, url, _, body) -> Some(id, m, url, body) | _ -> None)
let private answer (model: Model) id status body = Update.step (Some model) (HttpResult(id, HttpSucceeded(status, body)))
let private text (model: Model) name = Project.view model |> List.pick (fun (k, v) -> match v with | View.Value(View.Text t) when k = name -> Some t | _ -> None)
let private ack = { CommandId = CommandId Guid.Empty; First = Sequence 1L; Last = Sequence 1L }

let private card id name : CardDefinition =
    { Id = CardDefinitionId id; Name = name; CardType = "universal"; Effect = $"{name} effect."; Timing = None; Cost = None; Flavor = None; Art = None; TextOnly = false }

let private package: RulesPackage =
    { Revision = { Package = PackageId "pinned-pack"; Revision = 7 }
      Name = "Pinned pack"
      BasedOn = None
      Resources = [ { Id = "nerve"; Label = "Nerve"; Minimum = 0; Maximum = 5; Starting = 2 } ]
      DicePresets = []
      Cards = [ card "p-1" "Lantern" ]
      Decks = []
      DrawRules = []
      Occupations = []
      Advancements = []
      Attributions = []
      Capabilities = []
      Items = []
      Handoff = None
      DegreeTables = []
      Settings =
        { Seats = { LateJoin = DealOpeningOnJoin; Reclaim = RetainHand; ControllerChange = RetainHand }
          HandLimit = None
          PublicHandCounts = true
          PublicDiscardFaces = true
          ReactionPolicy = { WhoMayReact = "any-seat"; Priority = None }
          Turns = { Order = Initiative; TimerSeconds = None; NarrativePrompt = None }
          Groups = GroupPolicy.established } } 

let private line n event : ProjectedEvent =
    { Sequence = Sequence n; CausedBy = CommandId Guid.Empty; Event = Some event; Audience = Some Table; Issuer = Some(SeatId "seat-9"); EventId = None }

/// Joined as seat-9; returns the model and the requests the join answer made.
let private joined () =
    let model, _ = initialize "#/join/r1?invite=abc"
    let model, _ = event model "joinName" "Bo"
    let model, requests = event model "claimSeat" ""
    let id, _, _, _ = https requests |> List.exactlyOne
    let body = Codec.encode ({ Room = RoomId "r1"; Seat = Some(SeatId "seat-9"); Credential = Some "secret"; Outcome = CommandOutcome.Accepted ack }: JoinedBody)
    answer model id 200 body

[<Fact>]
let ``AV-008 after taking a seat the client reads the room's pinned rules and shows their name and version`` () =
    let model, requests = joined ()
    let rulesId, method, url, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/rules")
    Assert.Equal("GET", method)
    Assert.EndsWith("/api/rooms/r1/rules", url)
    Assert.Equal("", text model "packageLabel")
    let model, _ = answer model rulesId 200 (Codec.encode ({ Package = package; Complete = false }: RoomRules))
    Assert.Equal("Rules: Pinned pack (pinned-pack, revision 7)", text model "packageLabel")
    Assert.Equal(Some "Lantern", Package.card model (CardDefinitionId "p-1") |> Option.map _.Name)
    // The package's own turn policy and resources, not the practice table's.
    Assert.Equal(Some Initiative, Package.turns model |> Option.map _.Order)
    Assert.Equal<(string * string) list>([ "nerve", "Nerve" ], Package.resources model)

[<Fact>]
let ``AV-008 a card the served rules do not hold is asked for once, and its name follows`` () =
    let model, requests = joined ()
    let rulesId, _, _, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/rules")
    let model, _ = answer model rulesId 200 (Codec.encode ({ Package = package; Complete = false }: RoomRules))
    let read, _, _, _ = https requests |> List.find (fun (_, m, u, _) -> m = "GET" && u.Contains "/events")
    let revealed = { Id = CardCopyId "e-copy"; Definition = CardDefinitionId "p-2" }
    let page = { Events = [ line 1L (EncounterStarted(EncounterId "e", "Ambush")); line 2L (EncounterCardRevealed(revealed, PileId "encounter")) ]; Next = { Room = RoomId "r1"; After = Sequence 2L }; SnapshotRequired = false }
    let model, requests = answer model read 200 (Codec.encode page)
    Assert.Contains(model.Facts.History, fun l -> l.Text.EndsWith "revealed the encounter card a card.")
    let again, _, _, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/rules")
    let next, _, _, _ = https requests |> List.find (fun (_, m, u, _) -> m = "GET" && u.Contains "/events")
    let wider = { package with Cards = package.Cards @ [ card "p-2" "Collapsing stair" ] }
    let model, _ = answer model again 200 (Codec.encode ({ Package = wider; Complete = false }: RoomRules))
    Assert.Contains(model.Facts.History, fun l -> l.Text.EndsWith "revealed the encounter card Collapsing stair.")
    // Asked once per unknown card: a later empty page asks nothing more.
    let _, requests = answer model next 200 (Codec.encode { page with Events = [] })
    Assert.DoesNotContain(https requests, fun (_, _, u, _) -> u.EndsWith "/rules")

// -- The GM's "Reveal its card" button (AV-029, WI-0150) -------------

let private flag (model: Model) name = Project.view model |> List.exists (fun (k, v) -> k = name && v = View.Value(View.Flag true))

let private encounterDeck id : DeckDefinition =
    { Id = id; Label = "Encounter deck"; Kind = EncounterDeck; Custody = DigitalCustody; Entries = [ { Card = CardDefinitionId "p-1"; Copies = 1 } ] }

/// The game master of room r1 (seat-9) with an encounter running and the pinned package served.
let private midWith (served: RulesPackage) (extra: ProjectedEvent list) =
    let model, requests = joined ()
    let rulesId, _, _, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/rules")
    let model, _ = answer model rulesId 200 (Codec.encode ({ Package = served; Complete = true }: RoomRules))
    let read, _, _, _ = https requests |> List.find (fun (_, m, u, _) -> m = "GET" && u.Contains "/events")
    let page =
        { Events =
            [ line 1L (RoomCreated("Gallery night", package.Revision, SeatId "seat-9")); line 2L SessionStarted; line 3L (EncounterStarted(EncounterId "e", "Ambush")) ] @ extra
          Next = { Room = RoomId "r1"; After = Sequence(3L + int64 extra.Length) }
          SnapshotRequired = false }
    let model, requests = answer model read 200 (Codec.encode page)
    // The caught-up read finds nothing new: the table is reconciled and may act.
    let next, _, _, _ = https requests |> List.find (fun (_, m, u, _) -> m = "GET" && u.Contains "/events")
    answer model next 200 (Codec.encode { page with Events = [] }) |> fst

let private midOf (served: RulesPackage) = midWith served []

let private mid (decks: DeckDefinition list) = midOf { package with Decks = decks }

[<Fact>]
let ``AV-029 Reveal its card sends the pinned package's encounter deck, not a built-in id`` () =
    let model = mid [ encounterDeck "gallery-encounters"; { encounterDeck "personal" with Kind = PersonalDeck(SeatId "") } ]
    Assert.True(flag model "canRevealCard")
    let _, requests = event model "revealEncounterCard" ""
    let _, _, _, body = https requests |> List.find (fun (_, m, u, _) -> m = "POST")
    match Codec.decode<SubmitBody> body.Value with
    | Ok sent -> Assert.Equal(RevealEncounterCard(PileId "gallery-encounters"), sent.Command)
    | Error e -> failwith $"{e}"

[<Fact>]
let ``AV-029 a package without an encounter deck offers no reveal and sends nothing`` () =
    let model = mid [ { encounterDeck "personal" with Kind = PersonalDeck(SeatId "") } ]
    Assert.False(flag model "canRevealCard")
    let _, requests = event model "revealEncounterCard" ""
    Assert.Empty(https requests)

[<Fact>]
let ``AV-029 the practice table keeps its reveal`` () =
    let model, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Hash = "#/create"; Query = "practice" }, None))
    Assert.True(model.Practice)
    let model, _ = event model "sessionName" "Night"
    let model, _ = event model "gmName" "Marlowe"
    let model, _ = event model "createRoom" ""
    let model, _ = event model "startEncounter" ""
    Assert.True(flag model "canRevealCard")


let private leaving (permitted: bool) =
    let model, requests = joined ()
    let rulesId, _, _, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/rules")
    let served = { package with Settings = { package.Settings with Groups = { PlayersMayLeave = permitted } } }
    let model, _ = answer model rulesId 200 (Codec.encode ({ Package = served; Complete = false }: RoomRules))
    let mara, wolf, pack = EntityId "mara", EntityId "wolf", EntityId "pack"
    let events = [ line 0L SessionStarted; line 1L (CharacterAdded(mara, "Mara", Some(SeatId "seat-9"))); line 2L (CreatureIntroduced(wolf, "Wolf")); line 3L (GroupFormed(pack, "Pack", [ mara; wolf ], [])) ]
    { model with Facts = Facts.ofEvents (SeatId "seat-9") events; Sync = { model.Sync with Connected = true; Reconciled = true } }, pack

[<Fact>]
let ``owner decision 11 a player's own group offers Leave only when the pinned package permits it, and sends LeaveGroup for their own character`` () =
    let rows (m: Model) =
        match Project.view m |> List.pick (fun (k, v) -> if k = "groups" then Some v else None) with
        | View.Items r -> r
        | other -> failwithf "%A" other
    let hidden (m: Model) = rows m |> List.exactlyOne |> List.find (fst >> (=) "noLeave") |> snd
    let forbidden, _ = leaving false
    Assert.Equal(View.Flag true, hidden forbidden)
    let permitted, pack = leaving true
    Assert.Equal(View.Flag false, hidden permitted)
    let (EntityId key) = pack
    let after, requests = Update.step (Some permitted) (Event("leaveGroup", Some key, None, None))
    Assert.True(requests.Length > 0, $"{after.Standing}")
    let _, _, _, body = https requests |> List.exactlyOne
    Assert.Contains("LeaveGroup", Option.get body)
    Assert.Contains("mara", Option.get body)

// -- Degrees are opt-in per dice preset (AV-024, DF-AEVOR-2026-0015) ---------

let private tableOf id basis : DegreeTable =
    { Id = id; Label = id; Basis = basis; Degrees = [ { Id = "all"; Label = "Everything"; Summary = ""; AtLeast = None; AtMost = None } ] }

let private presetOf id table : DicePreset =
    { Id = id; Label = $"{id} roll"; Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }; DegreeTable = table }

let private withPresets =
    { package with
        DicePresets = [ presetOf "plain" None; presetOf "check" (Some "t"); presetOf "contest" (Some "m") ]
        DegreeTables = [ tableOf "t" RollTotal; tableOf "m" OpposedMargin ] }

let private rolled (model: Model) =
    let _, requests = event model "rollDice" ""
    let _, _, _, body = https requests |> List.find (fun (_, m, _, _) -> m = "POST")
    match Codec.decode<SubmitBody> body.Value with
    | Ok { Command = RollDice request } -> request
    | other -> failwith $"{other}"

[<Fact>]
let ``AV-024 the table offers the presets that name a degree table, and a plain roll names no preset`` () =
    let model = midOf withPresets
    let offered = Project.view model |> List.pick (fun (k, v) -> if k = "degreePresets" then (match v with View.Items rows -> Some rows | _ -> None) else None)
    Assert.Equal<string list>([ "check"; "contest" ], offered |> List.map (fun r -> match List.find (fst >> (=) "key") r |> snd with View.Text t -> t | _ -> ""))
    Assert.True(flag model "hasDegreePresets")
    Assert.Equal(None, (rolled model).Preset)

    let chosen, _ = event model "selectPreset" "check"
    Assert.Equal(Some "check", (rolled chosen).Preset)
    Assert.Equal(withPresets.DicePresets[1].Expression, (rolled chosen).Expression)

    // Going back to a plain preset drops the table again.
    let plain, _ = event chosen "selectPreset" "d20"
    Assert.Equal(None, (rolled plain).Preset)

[<Fact>]
let ``AV-024 a package with no degree tables offers none, and the practice table has none`` () =
    Assert.False(flag (midOf package) "hasDegreePresets")
    // A preset on an opposed table is rolled like any other, and compared afterwards (decision 15).
    Assert.True(flag (midOf { withPresets with DegreeTables = [ tableOf "m" OpposedMargin ]; DicePresets = [ presetOf "contest" (Some "m") ] }) "hasDegreePresets")

// -- Opposed comparisons and fixed difficulties (decision 15) ----------------

let private withTarget =
    { withPresets with
        DicePresets = withPresets.DicePresets @ [ presetOf "versus" (Some "d") ]
        DegreeTables = withPresets.DegreeTables @ [ tableOf "d" TargetMargin ] }

let private result id (preset: string option) total : DiceResult =
    { Roll = RollId id
      Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
      Faces = [ { Sides = 6; Face = total - 1 }; { Sides = 6; Face = 1 } ]
      Modifier = 0
      Total = total
      Interpretation = None
      Degree = None
      Preset =
        preset |> Option.map (fun p -> { Id = p; Rules = package.Revision; DegreeTable = withTarget.DicePresets |> List.find (fun x -> x.Id = p) |> _.DegreeTable })
      Source = ServerSampled
      Replaces = None }

/// seat-9 (the game master) has made three rolls: a contest preset roll, a check, a versus roll, and a plain one.
let private rollsModel (extra: ProjectedEvent list) =
    midWith
        withTarget
        ([ line 4L (DiceRolled(result "r-contest" (Some "contest") 9))
           line 5L (DiceRolled(result "r-check" (Some "check") 8))
           line 6L (DiceRolled(result "r-versus" (Some "versus") 7))
           line 7L (DiceRolled(result "r-plain" None 6)) ]
         @ extra)

let private rowOf (model: Model) (sequence: int64) =
    Project.view model
    |> List.pick (fun (k, v) -> if k = "rolls" then (match v with View.Items rows -> Some rows | _ -> None) else None)
    |> List.find (fun r -> List.find (fst >> (=) "key") r |> snd = View.Text(string sequence))

let private rowFlag (row: (string * View.Scalar) list) name = List.find (fst >> (=) name) row |> snd = View.Flag true
let private rowText (row: (string * View.Scalar) list) name = match List.find (fst >> (=) name) row |> snd with View.Text t -> t | _ -> ""

let private submitted (requests: Request list) =
    let _, _, _, body = https requests |> List.find (fun (_, m, _, _) -> m = "POST")
    match Codec.decode<SubmitBody> body.Value with
    | Ok sent -> sent.Command
    | Error e -> failwith $"{e}"

[<Fact>]
let ``decision 15 each control appears only on a roll whose preset declares it; plain and roll-total rolls stay as they were`` () =
    let model = rollsModel []
    Assert.True(rowFlag (rowOf model 4L) "canCompare")
    Assert.False(rowFlag (rowOf model 4L) "canTarget")
    Assert.True(rowFlag (rowOf model 6L) "canTarget")
    Assert.False(rowFlag (rowOf model 6L) "canCompare")

    for sequence in [ 5L; 7L ] do
        Assert.False(rowFlag (rowOf model sequence) "canCompare")
        Assert.False(rowFlag (rowOf model sequence) "canTarget")

    // With one roll there is nothing to compare with yet.
    let alone = midWith withTarget [ line 4L (DiceRolled(result "r-contest" (Some "contest") 9)) ]
    Assert.False(rowFlag (rowOf alone 4L) "canCompare")

[<Fact>]
let ``decision 15 comparing two rolls sends both roll ids once the roller has chosen the other roll`` () =
    let model = rollsModel []
    let started, _ = eventKey model "startCompare" "4" ""
    Assert.True(flag started "comparing")
    // Nothing chosen: declined in words, nothing sent.
    let declined, none = event started "confirmCompare" ""
    Assert.Empty(https none)
    Assert.Equal(Declined "Choose the roll to compare it with.", declined.Standing)

    let chosen, _ = event started "compareWith" "7"
    let _, requests = event chosen "confirmCompare" ""
    Assert.Equal(ResolveOpposed(RollId "r-contest", RollId "r-plain"), submitted requests)

[<Fact>]
let ``decision 15 a fixed difficulty needs a whole-number target and goes to the audience the game master chose`` () =
    let model = rollsModel []
    let started, _ = eventKey model "startTarget" "6" ""
    Assert.True(flag started "targeting")
    let bad, none = event (fst (event started "targetValue" "nine")) "confirmTarget" ""
    Assert.Empty(https none)
    Assert.Equal(Declined "Enter the target as a whole number.", bad.Standing)

    let typed, _ = event started "targetValue" " 9 "
    let _, toGm = event typed "confirmTarget" ""
    Assert.Equal(ResolveAgainstTarget(RollId "r-versus", 9, GameMasters), submitted toGm)

    let open', _ = event typed "targetAudience" "table"
    let _, toTable = event open' "confirmTarget" ""
    Assert.Equal(ResolveAgainstTarget(RollId "r-versus", 9, Table), submitted toTable)

[<Fact>]
let ``decision 15 a settled roll shows its outcome and offers no control again; the latest settlement shows after a correction`` () =
    let opposed = OpposedResolved { First = RollId "r-contest"; Second = RollId "r-plain"; Margin = 3; Degree = Some { Id = "narrow"; Label = "Narrow win" } }
    let target1 = TargetResolved { Roll = RollId "r-versus"; Target = 9; Margin = -2; Degree = Some { Id = "missed"; Label = "Missed" } }
    let target2 = TargetResolved { Roll = RollId "r-versus"; Target = 5; Margin = 2; Degree = Some { Id = "cleared"; Label = "Made it" } }
    let model = rollsModel [ line 8L opposed; line 9L target1 ]
    Assert.Equal("Compared with another roll: margin +3. Degree: Narrow win.", rowText (rowOf model 4L) "settlement")
    Assert.False(rowFlag (rowOf model 4L) "canCompare")
    Assert.Equal("Against target 9: margin -2. Degree: Missed.", rowText (rowOf model 6L) "settlement")
    Assert.False(rowFlag (rowOf model 6L) "canTarget")

    let corrected = rollsModel [ line 8L opposed; line 9L target1; line 10L target2 ]
    Assert.Equal("Against target 5: margin +2. Degree: Made it.", rowText (rowOf corrected 6L) "settlement")

// -- Correcting a settlement (decision 15) -----------------------------------

let private lineId n (id: Guid) event : ProjectedEvent = { line n event with EventId = Some(EventId id) }

[<Fact>]
let ``decision 15 a game master corrects a settlement with a reason; the roll offers its controls again`` () =
    let settlement = Guid.NewGuid()
    let target = TargetResolved { Roll = RollId "r-versus"; Target = 9; Margin = -2; Degree = Some { Id = "missed"; Label = "Missed" } }
    let model = rollsModel [ lineId 8L settlement target ]
    Assert.True(rowFlag (rowOf model 6L) "canCorrect")
    Assert.False(rowFlag (rowOf model 4L) "canCorrect")

    let started, _ = eventKey model "startCorrect" "6" ""
    Assert.True(flag started "correcting")

    // A reason is required: declined in words, nothing sent.
    let declined, none = event started "confirmCorrect" ""
    Assert.Empty(https none)
    Assert.Equal(Declined "Say why the settlement is being corrected.", declined.Standing)

    let typed, _ = event started "correctReason" "  The target was 7.  "
    let _, requests = event typed "confirmCorrect" ""
    Assert.Equal(CorrectEvent(EventId settlement, "The target was 7."), submitted requests)

    // Once the host answers with the correction, the settlement stops counting and the control returns.
    let corrected = rollsModel [ lineId 8L settlement target; line 9L (EventCorrected(EventId settlement, "The target was 7.", true)) ]
    Assert.False(rowFlag (rowOf corrected 6L) "hasSettlement")
    Assert.False(rowFlag (rowOf corrected 6L) "canCorrect")
    Assert.True(rowFlag (rowOf corrected 6L) "canTarget")

[<Fact>]
let ``decision 15 a settlement with no event id offers no correction`` () =
    // A host that sends no ids (an older one) cannot be asked to correct what the client cannot name.
    let model = rollsModel [ line 8L (TargetResolved { Roll = RollId "r-versus"; Target = 9; Margin = -2; Degree = None }) ]
    Assert.True(rowFlag (rowOf model 6L) "hasSettlement")
    Assert.False(rowFlag (rowOf model 6L) "canCorrect")
