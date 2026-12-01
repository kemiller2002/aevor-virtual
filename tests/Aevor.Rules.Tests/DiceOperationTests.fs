module Aevor.Rules.Tests.DiceOperationTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

let private expression groups modifier op = { Groups = groups; Modifier = modifier; Operation = op }
let private seat = SeatId "a"

let private manual op groups modifier faces =
    let request = { Expression = expression groups modifier op; Audience = Table; ManualFaces = Some faces; Preset = None }
    DiceRules.roll DiceRules.defaultLimits (RandomSource.deterministic 1UL) seat (RollId "r") request

let private ok = function Ok r -> r | Error e -> failwith e
let private four = [ { Count = 4; Sides = 6 } ]

[<Fact>]
let ``operation names parse to typed operations (AV-016)`` () =
    Assert.Equal(Ok(DiceRules.KeepHighest 3), DiceRules.parseOperation "keep-highest:3")
    Assert.Equal(Ok(DiceRules.Explode 4), DiceRules.parseOperation "explode:4")
    for bad in [ "keep-highest"; "keep-highest:0"; "keep-highest:x"; "keep-highest-3"; "nonsense:2"; "" ] do
        Assert.True((DiceRules.parseOperation bad).IsError, bad)

[<Fact>]
let ``keep highest and drop lowest keep the raw faces and total only the kept (AV-023)`` () =
    let r = manual (Some "keep-highest:3") four 1 [ 2; 6; 4; 5 ] |> ok
    Assert.Equal<int list>([ 2; 6; 4; 5 ], r.Faces |> List.map _.Face)
    Assert.Equal(16, r.Total)
    Assert.Contains("kept 4, 5, 6 of 2, 6, 4, 5", r.Interpretation.Value)
    Assert.Equal(15, (manual (Some "drop-lowest:1") four 0 [ 2; 6; 4; 5 ] |> ok).Total)
    Assert.Equal(6, (manual (Some "keep-lowest:2") four 0 [ 2; 6; 4; 5 ] |> ok).Total)

[<Fact>]
let ``dropping more dice than rolled leaves nothing to add`` () =
    Assert.Equal(0, (manual (Some "drop-lowest:9") four 0 [ 2; 6; 4; 5 ] |> ok).Total)

[<Fact>]
let ``success counts and thresholds interpret the faces (AV-023)`` () =
    let counted = manual (Some "successes-at-least:5") four 0 [ 2; 6; 4; 5 ] |> ok
    Assert.Equal(2, counted.Total)
    Assert.Contains("2 success", counted.Interpretation.Value)
    let met = manual (Some "total-at-least:15") four 0 [ 2; 6; 4; 5 ] |> ok
    Assert.Equal(17, met.Total)
    Assert.StartsWith("success", met.Interpretation.Value)
    Assert.StartsWith("failure", (manual (Some "total-at-least:18") four 0 [ 2; 6; 4; 5 ] |> ok).Interpretation.Value)

[<Fact>]
let ``mixed dice combine groups of different sizes (AV-023)`` () =
    let r = manual None [ { Count = 1; Sides = 20 }; { Count = 2; Sides = 6 } ] 2 [ 15; 3; 4 ] |> ok
    Assert.Equal(24, r.Total)
    Assert.Equal<int list>([ 20; 6; 6 ], r.Faces |> List.map _.Sides)

[<Fact>]
let ``exploding dice add dice up to the cap and no further (AV-023)`` () =
    // A deterministic source: explode with a cap of 2 never adds more than 2.
    for seed in 1UL .. 40UL do
        let request = { Expression = expression [ { Count = 3; Sides = 2 } ] 0 (Some "explode:2"); Audience = Table; ManualFaces = None; Preset = None }
        let r = DiceRules.roll DiceRules.defaultLimits (RandomSource.deterministic seed) seat (RollId "r") request |> ok
        Assert.InRange(r.Faces.Length, 3, 5)
        Assert.Equal(r.Faces |> List.sumBy _.Face, r.Total)

[<Fact>]
let ``a die showing its highest face explodes`` () =
    let one = RandomSource.deterministic 1UL
    let all = { NextBelow = fun bound -> bound - 1 }
    let request = { Expression = expression [ { Count = 1; Sides = 4 } ] 0 (Some "explode:3"); Audience = Table; ManualFaces = None; Preset = None }
    let r = DiceRules.roll DiceRules.defaultLimits all seat (RollId "r") request |> ok
    Assert.Equal(4, r.Faces.Length)
    Assert.Equal(16, r.Total)
    ignore one

[<Fact>]
let ``manual faces cannot be entered for exploding dice and bad bounds are refused`` () =
    Assert.True((manual (Some "explode:2") [ { Count = 1; Sides = 6 } ] 0 [ 6 ]).IsError)
    let huge = { Expression = expression four 0 (Some "explode:500"); Audience = Table; ManualFaces = None; Preset = None }
    Assert.True((DiceRules.roll DiceRules.defaultLimits (RandomSource.deterministic 1UL) seat (RollId "r") huge).IsError)
    Assert.True((DiceRules.roll DiceRules.defaultLimits (RandomSource.deterministic 1UL) seat (RollId "r") { huge with Expression = expression four 0 (Some "keep-highest-3") }).IsError)

[<Fact>]
let ``opposed checks report the winner, margin or a tie (AV-023)`` () =
    let r total = manual None [ { Count = 1; Sides = 20 } ] 0 [ total ] |> ok
    Assert.Equal(DiceRules.FirstWins 5, DiceRules.opposed (r 12) (r 7))
    Assert.Equal(DiceRules.SecondWins 3, DiceRules.opposed (r 4) (r 7))
    Assert.Equal(DiceRules.Tie, DiceRules.opposed (r 9) (r 9))

[<Fact>]
let ``a package may now preset a supported operation and still validate (AV-012)`` () =
    let preset = { Id = "keep"; Label = "Keep"; Expression = expression four 0 (Some "keep-highest:3"); DegreeTable = None }
    Assert.Empty(PackageValidation.validate { Presets.starter with DicePresets = [ preset ] })
