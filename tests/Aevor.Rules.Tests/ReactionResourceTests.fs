module Aevor.Rules.Tests.ReactionResourceTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

let private play s c = SeatId s, PlayCardReaction(CardCopyId c)
let private spend s = SeatId s, SpendResource(EntityId "e", "resolve", 1)
let private policy priority = { WhoMayReact = "any-seat"; Priority = priority }

let private ordered =
    function
    | ReactionRules.Ordered o -> o
    | ReactionRules.NeedsRuling r -> failwith r

[<Fact>]
let ``one effectful intention needs no priority`` () =
    Assert.Equal<(SeatId * ReactionIntent) list>([ play "a" "c1" ], ordered (ReactionRules.order (policy None) [ (SeatId "b", Pass); play "a" "c1" ]))

[<Fact>]
let ``competing intentions without a priority need a ruling (AV-132)`` () =
    match ReactionRules.order (policy None) [ play "a" "c1"; spend "b" ] with
    | ReactionRules.NeedsRuling _ -> ()
    | _ -> failwith "expected a ruling"

[<Fact>]
let ``the declared priority orders classes whatever the arrival order`` () =
    let p = policy (Some [ "spend:resolve"; "play-card" ])
    let expected = [ spend "b"; play "a" "c1" ]
    Assert.Equal<(SeatId * ReactionIntent) list>(expected, ordered (ReactionRules.order p [ play "a" "c1"; spend "b" ]))
    Assert.Equal<(SeatId * ReactionIntent) list>(expected, ordered (ReactionRules.order p [ spend "b"; play "a" "c1" ]))

[<Fact>]
let ``two seats at the same priority need a ruling, one seat keeps its own order`` () =
    let p = policy (Some [ "play-card" ])

    match ReactionRules.order p [ play "a" "c1"; play "b" "c2" ] with
    | ReactionRules.NeedsRuling _ -> ()
    | _ -> failwith "expected a ruling"

    Assert.Equal<(SeatId * ReactionIntent) list>([ play "a" "c1"; play "a" "c2" ], ordered (ReactionRules.order p [ play "a" "c1"; play "a" "c2" ]))

[<Fact>]
let ``an uncovered class needs a ruling`` () =
    match ReactionRules.order (policy (Some [ "play-card" ])) [ play "a" "c1"; spend "b" ] with
    | ReactionRules.NeedsRuling _ -> ()
    | _ -> failwith "expected a ruling"

let private resolve = { Id = "resolve"; Label = "Resolve"; Minimum = 0; Maximum = 5; Starting = 3 }

[<Fact>]
let ``a legal spend shows the remaining balance (AV-035)`` () =
    match ResourceRules.preview resolve 3 -1 with
    | Ok p -> Assert.Equal((3, -1, 2), (p.Before, p.Delta, p.After))
    | Error e -> failwith e

[<Fact>]
let ``illegal changes are refused with a reason`` () =
    Assert.True((ResourceRules.preview resolve 0 -1).IsError)
    Assert.True((ResourceRules.preview resolve 5 1).IsError)
    Assert.True((ResourceRules.preview resolve 2 0).IsError)

[<Fact>]
let ``resources are found in the package`` () =
    Assert.True((ResourceRules.find Presets.starter "resolve").IsOk)
    Assert.True((ResourceRules.find Presets.starter "grit").IsError)

[<Fact>]
let ``dice expressions describe themselves and unsupported operations are refused`` () =
    let e = { Groups = [ { Count = 2; Sides = 6 }; { Count = 1; Sides = 8 } ]; Modifier = -1; Operation = None }
    Assert.Equal("2d6+d8-1", DiceRules.describe e)
    Assert.True((DiceRules.validate DiceRules.defaultLimits { e with Operation = Some "explode" }).IsError)

[<Fact>]
let ``a reroll links to the original and both survive (AV-022)`` () =
    let e = { Groups = [ { Count = 1; Sides = 20 } ]; Modifier = 0; Operation = None }
    let request = { Expression = e; Audience = Table; ManualFaces = None; Preset = None }
    let source = RandomSource.deterministic 1UL
    let first = DiceRules.roll DiceRules.defaultLimits source (SeatId "a") (RollId "r1") request |> Result.defaultWith failwith
    let again = DiceRules.roll DiceRules.defaultLimits source (SeatId "a") (RollId "r2") request |> Result.map (DiceRules.linkTo first.Roll) |> Result.defaultWith failwith
    Assert.Equal(Some(RollId "r1"), again.Replaces)
    Assert.True(first.Replaces.IsNone)
