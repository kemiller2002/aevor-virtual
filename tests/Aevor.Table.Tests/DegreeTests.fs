/// Degrees of success are opt-in per dice preset (AV-024, DF-AEVOR-2026-0015):
/// a plain roll is faces, modifier and total; a preset roll applies its own
/// table only; a stored roll keeps the interpretation it was given.
module Aevor.Table.Tests.DegreeTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private twoD6 = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }

let private plain faces audience =
    RollDice { Expression = twoD6; Audience = audience; ManualFaces = Some faces; Preset = None }

let private preset id faces audience =
    RollDice { Expression = twoD6; Audience = audience; ManualFaces = Some faces; Preset = Some id }

let private rolled events =
    events |> List.pick (fun (e: EventEnvelope) -> match e.Event with DiceRolled r -> Some r | _ -> None)

let private degreeIdOf events = (rolled events).Degree |> Option.map _.Id

let private onR2 () = startedOn Presets.starterR2.Revision [ ada ]

[<Fact>]
let ``a plain roll under revision 2 has its faces, modifier and total and no degree (AV-024)`` () =
    let events = onR2 ()
    let result = step events ada (plain [ 5; 5 ] Table) |> added events |> rolled
    Assert.Equal(None, result.Degree)
    Assert.Equal(None, result.Preset)
    Assert.Equal(10, result.Total)
    Assert.Equal<int list>([ 5; 5 ], result.Faces |> List.map _.Face)

[<Fact>]
let ``the same numbers under a plain roll and a degree-enabled preset differ only by the degree (AV-024)`` () =
    let events = onR2 ()
    let withoutPreset = step events ada (plain [ 4; 5 ] Table) |> added events |> rolled
    let withPreset = step events ada (preset "2d6-check" [ 4; 5 ] Table) |> added events |> rolled

    Assert.Equal(withoutPreset.Total, withPreset.Total)
    Assert.Equal<DieFace list>(withoutPreset.Faces, withPreset.Faces)
    Assert.Equal(withoutPreset.Modifier, withPreset.Modifier)
    Assert.Equal(None, withoutPreset.Degree)
    Assert.Equal(Some { Id = "partial"; Label = "Success at a cost" }, withPreset.Degree)
    Assert.Equal(Some { Id = "2d6-check"; Rules = Presets.starterR2.Revision; DegreeTable = Some "check" }, withPreset.Preset)

    // Sampled, not entered: the same context gives the same faces either way.
    let sampled p = RollDice { Expression = twoD6; Audience = Table; ManualFaces = None; Preset = p }
    let a = step events ada (sampled None) |> added events |> rolled
    let b = step events ada (sampled (Some "2d6-check")) |> added events |> rolled
    Assert.Equal<DieFace list>(a.Faces, b.Faces)
    Assert.Equal(a.Total, b.Total)
    Assert.Equal(None, a.Degree)
    Assert.True(b.Degree.IsSome)

[<Fact>]
let ``a preset without a table gives a plain result (AV-024)`` () =
    let events = onR2 ()
    let result = step events ada (preset "2d6" [ 6; 6 ] Table) |> added events |> rolled
    Assert.Equal(None, result.Degree)
    Assert.Equal(Some { Id = "2d6"; Rules = Presets.starterR2.Revision; DegreeTable = None }, result.Preset)

[<Fact>]
let ``exact thresholds: 6 is a setback, 7 and 9 a cost, 10 and 12 a full success, 2 a setback (AV-024)`` () =
    let events = onR2 ()
    let degree faces = step events ada (preset "2d6-check" faces Table) |> added events |> degreeIdOf
    Assert.Equal(Some "setback", degree [ 1; 1 ])
    Assert.Equal(Some "setback", degree [ 3; 3 ])
    Assert.Equal(Some "partial", degree [ 3; 4 ])
    Assert.Equal(Some "partial", degree [ 4; 5 ])
    Assert.Equal(Some "full", degree [ 5; 5 ])
    Assert.Equal(Some "full", degree [ 6; 6 ])

[<Fact>]
let ``table bounds are inclusive, open bounds reach every value, and a gap reaches nothing (AV-024)`` () =
    let d id lo hi = { Id = id; Label = id; Summary = ""; AtLeast = lo; AtMost = hi }
    let table = [ d "low" None (Some 3); d "mid" (Some 5) (Some 5); d "high" (Some 8) None ]
    let id v = DiceRules.degreeOf table v |> Option.map _.Id
    Assert.Equal(Some "low", id System.Int32.MinValue)
    Assert.Equal(Some "low", id 3)
    Assert.Equal(None, id 4)
    Assert.Equal(Some "mid", id 5)
    Assert.Equal(None, id 6)
    Assert.Equal(None, id 7)
    Assert.Equal(Some "high", id 8)
    Assert.Equal(Some "high", id System.Int32.MaxValue)
    Assert.Equal(None, DiceRules.degreeOf [] 7)

[<Fact>]
let ``a preset that is not the room's, or whose dice differ, is refused before anything is recorded (AV-024)`` () =
    let events = onR2 ()
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (preset "unknown" [ 3; 3 ] Table)))

    let altered = RollDice { Expression = { twoD6 with Modifier = 2 }; Audience = Table; ManualFaces = None; Preset = Some "2d6-check" }
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada altered))

    // A revision 1 room has no such preset, so a client that names it is refused, never given a degree.
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run (started [ ada ]) ada (preset "2d6-check" [ 3; 3 ] Table)))

[<Fact>]
let ``a room pinned to revision 1 has no degrees, and revision 1 is unchanged (AV-024)`` () =
    let events = started [ ada ]
    Assert.Equal(None, step events ada (plain [ 6; 6 ] Table) |> added events |> degreeIdOf)
    Assert.Empty(Presets.starter.DegreeTables)
    Assert.True(Presets.starter.DicePresets |> List.forall (fun p -> p.DegreeTable.IsNone))
    Assert.Equal(Some Presets.starter, Presets.find Presets.starterRevision)

[<Fact>]
let ``an opposed-margin preset has no degree when rolled, because the comparison is not known yet (AV-024)`` () =
    let events = onR2 ()
    let result = step events ada (preset "2d6-contest" [ 6; 6 ] Table) |> added events |> rolled
    Assert.Equal(None, result.Degree)
    Assert.Equal(Some { Id = "2d6-contest"; Rules = Presets.starterR2.Revision; DegreeTable = Some "contest" }, result.Preset)

[<Fact>]
let ``a reroll gets its own degree and a GM-only roll's degree stays with the GM (AV-021, AV-024)`` () =
    let events = onR2 ()
    let first = step events ada (preset "2d6-check" [ 3; 3 ] Table)
    let original = (state first).Rolls.Values |> Seq.exactlyOne
    let request = { Expression = original.Expression; Audience = Table; ManualFaces = Some [ 6; 6 ]; Preset = Some "2d6-check" }
    let again = step first ada (Reroll(original.Roll, request))
    Assert.Equal(Some "full", again |> added first |> degreeIdOf)

    let hidden = step events gm (preset "2d6-check" [ 6; 6 ] GameMasters) |> added events
    let envelope = hidden |> List.exactlyOne
    Assert.Equal(GameMasters, envelope.Audience)
    Assert.False(Audience.admits { Seat = ada; Roles = set [ Player ] } envelope.Audience)

/// A package published later under a new revision with different thresholds.
let private newer =
    let newTable =
        { (Presets.starterR2.DegreeTables.Head) with
            Degrees = [ { Id = "all"; Label = "Everything"; Summary = "A newer table."; AtLeast = None; AtMost = None } ] }

    { Presets.starterR2 with
        Revision = { Presets.starterR2.Revision with Revision = 3 }
        DegreeTables = newTable :: Presets.starterR2.DegreeTables.Tail }

[<Fact>]
let ``a newer table published afterwards changes neither a stored roll nor a room pinned to the older revision (AV-024)`` () =
    let events = onR2 ()
    let after = step events ada (preset "2d6-check" [ 4; 5 ] Table)
    let before = (state after).Rolls.Values |> Seq.exactlyOne
    Assert.Equal(Some "partial", before.Degree |> Option.map _.Id)

    // Replaying the log, and deciding a later roll, with revision 3 published.
    let catalog (r: PackageRevision) = if r = newer.Revision then Some newer else Presets.find r
    let env = envelope ada (preset "2d6-check" [ 4; 5 ] Table)

    let later =
        Decider.decideWith catalog (Harness.contextFor after) (Decider.fold after) env
        |> Result.map (fun decided -> decided |> List.pick (fun d -> match d.Event with DiceRolled r -> Some r | _ -> None))

    Assert.Equal(Some "partial", (match later with Ok r -> r | Error e -> failwith e.Explanation).Degree |> Option.map _.Id)
    Assert.Equal(before, (Decider.fold after).Rolls.Values |> Seq.exactlyOne)
    Assert.Equal(Presets.starterR2.Revision, (Decider.fold after).Rules.Value)

// -- Opposed checks (AV-023, AV-024) ------------------------------------------

let private rolls events = (state events).Rolls

/// Two rolls in one room: ada's under `adaPreset` with `a`, ben's plain with `b`.
let private pair adaPreset (a: int list) (b: int list) =
    let events = startedOn Presets.starterR2.Revision [ ada; ben ]
    let first = step events ada (RollDice { Expression = twoD6; Audience = Table; ManualFaces = Some a; Preset = adaPreset })
    let both = step first ben (plain b Table)
    let owned seat = (state both).RollOwners |> Map.toList |> List.find (fun (_, owner) -> owner = seat) |> fst
    both, owned ada, owned ben

let private opposed events = events |> List.pick (fun (e: EventEnvelope) -> match e.Event with OpposedResolved r -> Some r | _ -> None)

[<Fact>]
let ``an unresolved opposed roll has no degree until the comparison is known, then the degree is on the outcome event (AV-024)`` () =
    let events, first, second = pair (Some "2d6-contest") [ 6; 6 ] [ 3; 3 ]
    Assert.Equal(None, (rolls events).[first].Degree)
    let result = step events ada (ResolveOpposed(first, second)) |> added events |> opposed
    Assert.Equal(6, result.Margin)
    Assert.Equal(Some { Id = "clear"; Label = "Clear win" }, result.Degree)
    // The rolls themselves are not edited.
    let after = step events ada (ResolveOpposed(first, second))
    Assert.Equal(None, (rolls after).[first].Degree)
    Assert.Equal(Some result, (state after).Opposed.TryFind first)

[<Fact>]
let ``opposed margin boundaries: -1 lost, 0 stalemate, 1 and 3 narrow, 4 clear (AV-024)`` () =
    // The second roll is always 8 (4 + 4).
    let degree a =
        let events, first, second = pair (Some "2d6-contest") a [ 4; 4 ]
        let r = step events ada (ResolveOpposed(first, second)) |> added events |> opposed
        r.Margin, r.Degree |> Option.map _.Id

    Assert.Equal((-1, Some "lost"), degree [ 3; 4 ])
    Assert.Equal((0, Some "even"), degree [ 4; 4 ])
    Assert.Equal((1, Some "narrow"), degree [ 4; 5 ])
    Assert.Equal((3, Some "narrow"), degree [ 5; 6 ])
    Assert.Equal((4, Some "clear"), degree [ 6; 6 ])
    Assert.Equal((-6, Some "lost"), degree [ 1; 1 ])

[<Fact>]
let ``a plain first roll, or a roll-total preset, is compared with a margin and no degree (AV-024)`` () =
    for preset in [ None; Some "2d6-check"; Some "2d6" ] do
        let events, first, second = pair preset [ 6; 6 ] [ 3; 3 ]
        let r = step events ada (ResolveOpposed(first, second)) |> added events |> opposed
        Assert.Equal(6, r.Margin)
        Assert.Equal(None, r.Degree)

[<Fact>]
let ``a comparison is refused for the same roll, a missing roll, a repeat, a stranger and a roll the issuer cannot read (AV-021, AV-024)`` () =
    let events, first, second = pair (Some "2d6-contest") [ 6; 6 ] [ 3; 3 ]
    let code issuer command = refusalCode (run events issuer command)
    Assert.Equal(RejectionCode.invalidInput, code ada (ResolveOpposed(first, first)))
    Assert.Equal(RejectionCode.invalidInput, code ada (ResolveOpposed(first, RollId "nope")))
    Assert.Equal(RejectionCode.notAuthorized, code ben (ResolveOpposed(first, second)))

    let once = step events ada (ResolveOpposed(first, second))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run once gm (ResolveOpposed(first, second))))

    // A GM-only roll cannot be compared by a player, and does not say it exists.
    let hidden = step events gm (RollDice { Expression = twoD6; Audience = GameMasters; ManualFaces = Some [ 1; 1 ]; Preset = None })
    let secret = (state hidden).Rolls |> Map.toList |> List.map snd |> List.find (fun r -> r.Faces |> List.map _.Face = [ 1; 1 ])
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run hidden ada (ResolveOpposed(first, secret.Roll))))

[<Fact>]
let ``the outcome goes only to the audience both rolls share (AV-021, AV-060)`` () =
    let events, first, second = pair (Some "2d6-contest") [ 6; 6 ] [ 3; 3 ]
    Assert.Equal(Table, (step events ada (ResolveOpposed(first, second)) |> added events |> List.exactlyOne).Audience)

    // ada's roll is personal; ben's is the table's: the margin is for ada and no one else, GM included.
    let events = startedOn Presets.starterR2.Revision [ ada; ben ]
    let mine = step events ada (RollDice { Expression = twoD6; Audience = Seats(set [ ada ]); ManualFaces = Some [ 6; 6 ]; Preset = Some "2d6-contest" })
    let both = step mine ben (plain [ 3; 3 ] Table)
    let byFaces f = (state both).Rolls |> Map.toList |> List.map snd |> List.find (fun r -> r.Faces |> List.map _.Face = f)
    let outcome = step both ada (ResolveOpposed((byFaces [ 6; 6 ]).Roll, (byFaces [ 3; 3 ]).Roll)) |> added both |> List.exactlyOne
    Assert.Equal(Seats(set [ ada ]), outcome.Audience)
    Assert.False(Audience.admits { Seat = ben; Roles = set [ Player ] } outcome.Audience)

[<Fact>]
let ``a newer table published afterwards does not re-interpret an unresolved opposed roll (AV-024)`` () =
    let events, first, second = pair (Some "2d6-contest") [ 4; 5 ] [ 4; 4 ]
    let contest = { (Presets.starterR2.DegreeTables |> List.find (fun t -> t.Id = "contest")) with Degrees = [ { Id = "all"; Label = "Everything"; Summary = ""; AtLeast = None; AtMost = None } ] }
    let published = { newer with DegreeTables = [ contest ] }
    let catalog (r: PackageRevision) = if r = published.Revision then Some published else Presets.find r

    let decide cat =
        Decider.decideWith cat (Harness.contextFor events) (Decider.fold events) (envelope ada (ResolveOpposed(first, second)))
        |> Result.map (List.pick (fun d -> match d.Event with OpposedResolved r -> Some r | _ -> None))
        |> function Ok r -> r | Error e -> failwith e.Explanation

    let before = decide Presets.find
    let withNewer = decide catalog
    Assert.Equal(Some "narrow", before.Degree |> Option.map _.Id)
    Assert.Equal(before, withNewer)
    Assert.Equal(Presets.starterR2.Revision, (Decider.fold events).Rolls.[first].Preset.Value.Rules)

    // Once stored, the outcome keeps its degree whatever the catalog says.
    let stored = step events ada (ResolveOpposed(first, second))
    Assert.Equal(Some before, (Decider.fold stored).Opposed.TryFind first)
