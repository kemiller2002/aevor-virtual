/// Fixed difficulties (decision 15, DF-AEVOR-2026-0015): a preset that
/// declares a table on the target margin is settled against a target the
/// game master selects; the target reaches only the chosen audience.
module Aevor.Table.Tests.TargetTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private twoD6 = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
let private onR4 () = startedOn Presets.starterR4.Revision [ ada; ben ]

let private rollWith preset faces audience =
    RollDice { Expression = twoD6; Audience = audience; ManualFaces = Some faces; Preset = preset }

let private versus faces audience = rollWith (Some "2d6-versus-target") faces audience

let private rolled events = (state events).Rolls |> Map.toList |> List.map snd |> List.last

let private settled events = events |> List.pick (fun (e: EventEnvelope) -> match e.Event with TargetResolved r -> Some(e, r) | _ -> None)

/// ada rolls `faces` against the preset; the GM settles it against `target`.
let private against faces target =
    let events = step (onR4 ()) ada (versus faces Table)
    let roll = (rolled events).Roll
    events, roll, step events gm (ResolveAgainstTarget(roll, target, Table)) |> added events |> settled |> snd

[<Fact>]
let ``exact thresholds against a target: -1 missed, 0 just made it, 1 and 3 made it, 4 easily (decision 15)`` () =
    // Total 8 each time, so the target sets the margin.
    let degree target = let _, _, r = against [ 4; 4 ] target in r.Margin, r.Degree |> Option.map _.Id
    Assert.Equal((-1, Some "missed"), degree 9)
    Assert.Equal((0, Some "made"), degree 8)
    Assert.Equal((1, Some "cleared"), degree 7)
    Assert.Equal((3, Some "cleared"), degree 5)
    Assert.Equal((4, Some "easily"), degree 4)
    Assert.Equal((-6, Some "missed"), degree 14)

[<Fact>]
let ``a tie is margin 0 and takes the degree the table declares for 0, and the roll itself is unchanged (decision 15)`` () =
    let events, roll, r = against [ 3; 4 ] 7
    Assert.Equal(0, r.Margin)
    Assert.Equal(Some { Id = "made"; Label = "Just made it" }, r.Degree)
    Assert.Equal(7, (state events).Rolls[roll].Total)
    Assert.Equal(None, (state events).Rolls[roll].Degree)

[<Fact>]
let ``only a game master selects a target, only on a preset that declares one, and only once (decision 15)`` () =
    let events = step (onR4 ()) ada (versus [ 4; 4 ] Table)
    let roll = (rolled events).Roll
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (ResolveAgainstTarget(roll, 7, Table))))

    let plain = step events ada (rollWith None [ 4; 4 ] Table)
    let plainRoll = (state plain).RollOwners |> Map.toList |> List.map fst |> List.except [ roll ] |> List.exactlyOne
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run plain gm (ResolveAgainstTarget(plainRoll, 7, Table))))

    for preset in [ "2d6-check"; "2d6-contest" ] do
        let other = step events ada (rollWith (Some preset) [ 4; 4 ] Table)
        let id = (state other).Rolls |> Map.toList |> List.map fst |> List.except [ roll ] |> List.exactlyOne
        Assert.Equal(RejectionCode.invalidInput, refusalCode (run other gm (ResolveAgainstTarget(id, 7, Table))))

    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (ResolveAgainstTarget(RollId "nope", 7, Table))))
    let once = step events gm (ResolveAgainstTarget(roll, 7, Table))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run once gm (ResolveAgainstTarget(roll, 9, Table))))

[<Fact>]
let ``the target reaches only the audience the game master chose, within who can read the roll (decision 15)`` () =
    let events = step (onR4 ()) ada (versus [ 4; 4 ] Table)
    let roll = (rolled events).Roll
    let toGm = step events gm (ResolveAgainstTarget(roll, 7, GameMasters)) |> added events |> List.exactlyOne
    Assert.Equal(Seats(set [ gm ]), toGm.Audience)
    Assert.False(Audience.admits { Seat = ada; Roles = set [ Player ] } toGm.Audience)
    Assert.False(Audience.admits { Seat = ben; Roles = set [ Player ] } toGm.Audience)

    let toAda = step events gm (ResolveAgainstTarget(roll, 7, Seats(set [ ada ]))) |> added events |> List.exactlyOne
    Assert.True(Audience.admits { Seat = ada; Roles = set [ Player ] } toAda.Audience)
    Assert.True(Audience.admits { Seat = gm; Roles = set [ GameMaster ] } toAda.Audience)
    Assert.False(Audience.admits { Seat = ben; Roles = set [ Player ] } toAda.Audience)

    let toTable = step events gm (ResolveAgainstTarget(roll, 7, Table)) |> added events |> List.exactlyOne
    Assert.Equal(Table, toTable.Audience)

    // A GM-only roll cannot be revealed past the people who can read it.
    let secret = step (onR4 ()) gm (versus [ 4; 4 ] GameMasters)
    let secretRoll = (rolled secret).Roll
    let wide = step secret gm (ResolveAgainstTarget(secretRoll, 7, Table)) |> added secret |> List.exactlyOne
    Assert.False(Audience.admits { Seat = ada; Roles = set [ Player ] } wide.Audience)

[<Fact>]
let ``a correction after settlement keeps the original, reopens the roll, and the latest settlement counts (decision 15)`` () =
    let events, roll, first = against [ 4; 4 ] 9
    let original, _ = (events |> fun e -> step e gm (ResolveAgainstTarget(roll, 9, Table)) |> added events |> settled)
    ignore first
    let after = step events gm (ResolveAgainstTarget(roll, 9, Table))
    let settlement = (after |> added events |> settled |> fst).EventId
    Assert.Equal(Some "missed", (state after).Targets[roll].Degree |> Option.map _.Id)

    // The GM corrects it; the settlement stops counting but stays in the log.
    let corrected = step after gm (CorrectEvent(settlement, "The target was 7, not 9."))
    Assert.False((state corrected).Targets.ContainsKey roll)
    Assert.Contains(corrected, fun e -> e.EventId = settlement)

    // The roll can be settled again, and the new settlement is the effective one.
    let again = step corrected gm (ResolveAgainstTarget(roll, 7, Table))
    let latest = (state again).Targets[roll]
    Assert.Equal(7, latest.Target)
    Assert.Equal(Some "cleared", latest.Degree |> Option.map _.Id)
    Assert.Equal(2, again |> List.filter (fun e -> match e.Event with TargetResolved _ -> true | _ -> false) |> List.length)
    ignore original

[<Fact>]
let ``a correction after an opposed comparison reopens that comparison too (decision 15)`` () =
    let events = step (onR4 ()) ada (rollWith (Some "2d6-contest") [ 6; 6 ] Table)
    let mine = (rolled events).Roll
    let both = step events ben (rollWith None [ 3; 3 ] Table)
    let theirs = (state both).RollOwners |> Map.toList |> List.map fst |> List.except [ mine ] |> List.exactlyOne
    let compared = step both ada (ResolveOpposed(mine, theirs))
    let settlement = (compared |> added both |> List.pick (fun e -> match e.Event with OpposedResolved _ -> Some e.EventId | _ -> None))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run compared ada (ResolveOpposed(mine, theirs))))
    let corrected = step compared gm (CorrectEvent(settlement, "Wrong opposing roll."))
    Assert.False((state corrected).Opposed.ContainsKey mine)
    Assert.True((run corrected ada (ResolveOpposed(mine, theirs))).IsOk)

[<Fact>]
let ``a stored settlement never re-interprets when a newer revision is published (decision 15)`` () =
    let events, roll, r = against [ 4; 4 ] 7
    let settledLog = step events gm (ResolveAgainstTarget(roll, 7, Table))
    let folded = Decider.fold settledLog
    Assert.Equal(Some r, folded.Targets.TryFind roll)
    // The roll keeps the revision and table it was made under; a later revision with no tables cannot change either.
    Assert.Equal(Some Presets.starterR4.Revision, folded.Rolls[roll].Preset |> Option.map _.Rules)
    let newer = { Presets.starterR4 with Revision = { Presets.starterR4.Revision with Revision = 9 }; DegreeTables = [] }
    let catalog (rev: PackageRevision) = if rev = newer.Revision then Some newer else Presets.find rev
    let again = Decider.decideWith catalog (Harness.contextFor settledLog) folded (envelope gm (ResolveAgainstTarget(roll, 7, Table)))
    Assert.Equal(RejectionCode.illegalTransition, (match again with Error e -> e.Code | Ok _ -> "accepted"))
    Assert.Equal(Some r, (Decider.fold settledLog).Targets.TryFind roll)
