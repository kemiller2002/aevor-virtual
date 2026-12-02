/// A later revision may run an older scenario only when compatibility is
/// declared and validated (decision 13, DF-AEVOR-2026-0014): ancestry alone
/// proves nothing, because a descendant can remove what the scenario needs.
module Aevor.Rules.Tests.ScenarioCompatibilityTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

let private seats = set [ SeatId "a"; SeatId "b" ]
let private both = [ "first", SeatId "a"; "second", SeatId "b" ]
let private revision n = { Presets.starterRevision with Revision = n }

/// A descendant of the starter, based on revision 1, under a new revision.
let private descendant n (change: RulesPackage -> RulesPackage) = change { Presets.starterR2 with Revision = revision n; BasedOn = Some Presets.starterRevision }

/// The starter scenario, declared compatible with revision `n` as well.
let private declaring n = { Scenarios.starter with Compatible = revision n :: Scenarios.starter.Compatible }

let private problems package scenario = ScenarioRules.validate package seats both scenario

[<Fact>]
let ``the scenario written for revision 1 runs on revision 2 and revision 3, which it declares and which still provide what it needs (decision 13)`` () =
    for p in [ Presets.starter; Presets.starterR2; Presets.starterR3 ] do
        Assert.Empty(problems p Scenarios.starter)

[<Fact>]
let ``a compatible descendant that adds to the rules still runs the scenario (decision 13)`` () =
    let richer = descendant 6 (fun p -> { p with Capabilities = [ { Id = "bite"; Label = "Bite"; Summary = "2 harm"; SuppressedBy = [] } ] })
    Assert.Empty(problems richer (declaring 6))

[<Fact>]
let ``ancestry alone is not compatibility: a descendant the scenario does not declare is refused (decision 13)`` () =
    let undeclared = descendant 6 id
    Assert.Equal(Some Presets.starterRevision, undeclared.BasedOn)
    let found = problems undeclared Scenarios.starter
    let one = Assert.Single found
    Assert.Equal("rules", one.Field)
    Assert.Equal(IncompatibleVersion, one.Kind)

[<Fact>]
let ``a declared descendant that removes a required capability is refused, naming it (decision 13)`` () =
    let needing = { declaring 6 with Requires = { Scenarios.starter.Requires with Capabilities = [ "bite" ] } }
    let with' = descendant 6 (fun p -> { p with Capabilities = [ { Id = "bite"; Label = "Bite"; Summary = "2 harm"; SuppressedBy = [] } ] })
    let without = descendant 6 (fun p -> { p with Capabilities = [] })
    Assert.Empty(problems with' needing)
    let found = problems without needing |> List.exactlyOne
    Assert.Equal("requires.capabilities", found.Field)
    Assert.Contains("bite", found.Detail)

[<Fact>]
let ``a declared descendant that removes a card, a deck, a trigger or a resource is refused (decision 13)`` () =
    let scenario = declaring 6
    let fields change = problems (descendant 6 change) scenario |> List.map _.Field
    Assert.Equal<string list>([ "requires.cards" ], fields (fun p -> { p with Cards = p.Cards |> List.filter (fun c -> c.Id <> CardDefinitionId "universal-1") }))
    Assert.Contains("requires.decks", fields (fun p -> { p with Decks = p.Decks |> List.filter (fun d -> d.Id <> "personal") }))
    Assert.Equal<string list>([ "requires.drawRules" ], fields (fun p -> { p with DrawRules = p.DrawRules |> List.filter (fun r -> r.Id <> "opening-deal") }))
    Assert.Contains("requires.resources", fields (fun p -> { p with Resources = [] }))

[<Fact>]
let ``a changed trigger that now draws from a missing deck invalidates the scenario (decision 13)`` () =
    let broken = descendant 6 (fun p -> { p with DrawRules = p.DrawRules |> List.map (fun r -> if r.Id = "opening-deal" then { r with Source = "gone" } else r) })
    let found = problems broken (declaring 6) |> List.exactlyOne
    Assert.Equal("requires.drawRules", found.Field)
