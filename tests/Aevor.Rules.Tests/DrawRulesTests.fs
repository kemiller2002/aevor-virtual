module Aevor.Rules.Tests.DrawRulesTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

/// docs/requirements.md, "Example package configurations": refill eligible
/// personal hands to three; hand sizes one, three and four receive two, zero
/// and zero cards respectively (AV-108).
[<Fact>]
let ``refill to three gives two, zero and zero`` () =
    let granted = [ 1; 3; 4 ] |> List.map (DrawRules.requested (RefillTo 3))
    Assert.Equal<int list>([ 2; 0; 0 ], granted)

[<Fact>]
let ``a fixed draw asks for its quantity whatever the hand holds`` () =
    Assert.Equal<int>(3, DrawRules.requested (Fixed 3) 5)

[<Fact>]
let ``hand-limit policies (AV-111)`` () =
    Assert.Equal<int>(1, DrawRules.withinHandLimit DrawToCapacity (Some 5) 4 3)
    Assert.Equal<int>(0, DrawRules.withinHandLimit DeclineWholeDraw (Some 5) 4 3)
    Assert.Equal<int>(3, DrawRules.withinHandLimit DrawThenDiscard (Some 5) 4 3)
    Assert.Equal<int>(3, DrawRules.withinHandLimit DrawToCapacity None 4 3)

[<Fact>]
let ``shortage policies (AV-112)`` () =
    Assert.Equal<int>(1, DrawRules.fromSupply PartialFulfilment 1 3)
    Assert.Equal<int>(0, DrawRules.fromSupply AllOrNothing 1 3)
    Assert.Equal<int>(3, DrawRules.fromSupply AllOrNothing 3 3)
