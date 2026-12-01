module Aevor.Rules.Tests.DiceRulesTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

let private expression groups modifier =
    { Groups = groups
      Modifier = modifier
      Operation = None }

let private request expr manual =
    { Expression = expr
      Audience = Table
      ManualFaces = manual
      Preset = None }

let private seat = SeatId "seat-1"

[<Fact>]
let ``a sampled roll keeps faces, modifier and total separately`` () =
    let source = RandomSource.deterministic 42UL
    let expr = expression [ { Count = 3; Sides = 6 } ] 2

    match DiceRules.roll DiceRules.defaultLimits source seat (RollId "r1") (request expr None) with
    | Ok result ->
        Assert.Equal<int>(3, result.Faces.Length)
        Assert.True(result.Faces |> List.forall (fun f -> f.Face >= 1 && f.Face <= 6))
        Assert.Equal<int>((result.Faces |> List.sumBy _.Face) + 2, result.Total)
        Assert.Equal<int>(2, result.Modifier)
        Assert.True((result.Source = ServerSampled))
    | Error problem -> failwith problem

[<Fact>]
let ``the same seed gives the same faces, so tests are deterministic`` () =
    let expr = expression [ { Count = 5; Sides = 20 } ] 0
    let roll seed = DiceRules.roll DiceRules.defaultLimits (RandomSource.deterministic seed) seat (RollId "r") (request expr None)
    Assert.True((roll 7UL = roll 7UL))

[<Fact>]
let ``a physical roll is recorded as player-entered`` () =
    let expr = expression [ { Count = 2; Sides = 6 } ] 1

    match DiceRules.roll DiceRules.defaultLimits (RandomSource.deterministic 1UL) seat (RollId "r") (request expr (Some [ 4; 6 ])) with
    | Ok result ->
        Assert.True((result.Source = PlayerEntered seat))
        Assert.Equal<int>(11, result.Total)
    | Error problem -> failwith problem

[<Fact>]
let ``an entered face outside its die is rejected`` () =
    let expr = expression [ { Count = 1; Sides = 6 } ] 0
    let result = DiceRules.roll DiceRules.defaultLimits (RandomSource.deterministic 1UL) seat (RollId "r") (request expr (Some [ 7 ]))
    Assert.True(Result.isError result)

[<Fact>]
let ``rolls are bounded`` () =
    let tooMany = expression [ { Count = 51; Sides = 6 } ] 0
    let empty = expression [] 0
    let huge = expression [ { Count = 1; Sides = 6 } ] 5000
    Assert.True(Result.isError (DiceRules.validate DiceRules.defaultLimits tooMany))
    Assert.True(Result.isError (DiceRules.validate DiceRules.defaultLimits empty))
    Assert.True(Result.isError (DiceRules.validate DiceRules.defaultLimits huge))
