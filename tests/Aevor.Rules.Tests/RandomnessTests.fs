module Aevor.Rules.Tests.RandomnessTests

open Xunit
open Aevor.Contracts

[<Fact>]
let ``a deterministic shuffle is a permutation and repeatable (AV-077)`` () =
    let cards = [ 1..20 ]
    let a = RandomSource.shuffle (RandomSource.deterministic 9UL) cards
    let b = RandomSource.shuffle (RandomSource.deterministic 9UL) cards
    Assert.Equal<int list>(a, b)
    Assert.Equal<int list>(cards, List.sort a)
    Assert.NotEqual<int list>(cards, a)

[<Fact>]
let ``faces stay within the die`` () =
    let source = RandomSource.deterministic 3UL
    let faces = List.init 500 (fun _ -> RandomSource.face source 6)
    Assert.True(faces |> List.forall (fun f -> f >= 1 && f <= 6))
    Assert.Equal<int>(6, faces |> List.distinct |> List.length)
