module Aevor.Rules.Tests.PackageToolsTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

let private starter = Presets.starter

[<Fact>]
let ``a clone is the next revision based on its source (AV-013)`` () =
    let copy = PackageTools.clone starter
    Assert.Equal(2, copy.Revision.Revision)
    Assert.Equal(Some starter.Revision, copy.BasedOn)
    Assert.Empty(PackageTools.diff starter { copy with Revision = starter.Revision; BasedOn = starter.BasedOn })

[<Fact>]
let ``a diff names each added, removed and changed item (AV-013)`` () =
    let edited =
        { PackageTools.clone starter with
            Resources = [ { starter.Resources.Head with Maximum = 9 } ]
            DicePresets = starter.DicePresets |> List.filter (fun p -> p.Id <> "d6")
            DrawRules = starter.DrawRules @ [ { starter.DrawRules.Head with Id = "extra" } ] }

    let changes = PackageTools.diff starter edited |> List.map (fun c -> c.Field, c.Kind)
    Assert.Contains(("resources[resolve]", PackageTools.Changed), changes)
    Assert.Contains(("dicePresets[d6]", PackageTools.Removed), changes)
    Assert.Contains(("drawRules[extra]", PackageTools.Added), changes)
    Assert.Equal(3, changes.Length)

[<Fact>]
let ``publishing requires a valid, newer revision and never replaces one (AV-013)`` () =
    let published = [ starter.Revision ]
    let next = PackageTools.clone starter
    Assert.True((PackageTools.publish published next).IsOk)
    Assert.Equal(DuplicateIdentifier, (PackageTools.publish published starter |> function Error(p :: _) -> p.Kind | _ -> failwith "accepted"))
    let older = { next with Revision = { next.Revision with Revision = 1 }; BasedOn = None }
    Assert.True((PackageTools.publish [ { starter.Revision with Revision = 3 } ] older).IsError)
    let broken = { next with Resources = [ { starter.Resources.Head with Minimum = 9 } ] }
    Assert.True((PackageTools.publish published broken).IsError)

let private grit = { Id = "resolve"; Label = "Grit"; Minimum = 0; Maximum = 9; Starting = 6 }
let private rev2 = { starter.Revision with Revision = 2 }

[<Fact>]
let ``house rules apply over the base and declare it (AV-014)`` () =
    let overrides = [ HouseRules.Resource grit; HouseRules.Remove "drawRules[player-draw]" ]

    match HouseRules.effective starter rev2 overrides Map.empty with
    | Ok effective ->
        Assert.Equal(Some starter.Revision, effective.BasedOn)
        Assert.Equal(rev2, effective.Revision)
        Assert.Equal("Grit", effective.Resources.Head.Label)
        Assert.DoesNotContain(effective.DrawRules, fun r -> r.Id = "player-draw")
        Assert.Empty(PackageValidation.validateWith [ starter.Revision ] effective)
        // Preserved for replay: the effective package round-trips as data.
        Assert.Equal(effective, PackageJson.write effective |> PackageJson.parse |> Result.defaultWith failwith)
    | Error _ -> failwith "conflict"

[<Fact>]
let ``two overrides of one target are a conflict until a person resolves it (AV-014)`` () =
    let other = { grit with Label = "Nerve" }
    let overrides = [ HouseRules.Resource grit; HouseRules.Resource other ]

    match HouseRules.effective starter rev2 overrides Map.empty with
    | Error [ conflict ] ->
        Assert.Equal("resources[resolve]", conflict.Target)
        Assert.Equal<int list>([ 0; 1 ], conflict.Candidates)
    | _ -> failwith "expected a conflict"

    match HouseRules.effective starter rev2 overrides (Map [ "resources[resolve]", 1 ]) with
    | Ok effective -> Assert.Equal("Nerve", effective.Resources.Head.Label)
    | Error _ -> failwith "resolved"

    Assert.True((HouseRules.effective starter rev2 overrides (Map [ "resources[resolve]", 5 ])).IsError)

[<Fact>]
let ``overrides can add items and replace settings`` () =
    let extra = { starter.DicePresets.Head with Id = "d100" }
    let settings = { starter.Settings with HandLimit = Some 7 }

    match HouseRules.effective starter rev2 [ HouseRules.DicePreset extra; HouseRules.Settings settings ] Map.empty with
    | Ok effective ->
        Assert.Equal(starter.DicePresets.Length + 1, effective.DicePresets.Length)
        Assert.Equal(Some 7, effective.Settings.HandLimit)
    | Error _ -> failwith "conflict"

[<Fact>]
let ``a preview shows shortages and competing triggers and touches nothing live (AV-118)`` () =
    let seats = [ SeatId "a", 1; SeatId "b", 3; SeatId "c", 4 ]
    let rules = [ Fixtures.exchangeRefill; { Fixtures.exchangeRefill with Id = "second"; Quantity = Fixed 3 } ]
    let steps = DrawRules.preview (Some 5) 3 0 seats rules
    let counts (plan: DrawRules.DealPlan) = plan.Allocations |> List.map (fun a -> a.Cards.Length)
    Assert.Equal<int list>([ 2; 0; 0 ], counts (snd steps[0]))
    // The second trigger sees the first one's result and a short supply.
    Assert.Equal(1, (snd steps[0]).Supply.Length)
    Assert.Equal<int list>([ 1; 0; 0 ], counts (snd steps[1]))
    Assert.True((snd steps[1]).Allocations.Head.Reason.IsSome)
    // Previews are repeatable: nothing was consumed.
    Assert.True((steps = DrawRules.preview (Some 5) 3 0 seats rules))
