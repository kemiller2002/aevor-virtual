module Aevor.Rules.Tests.PackageValidationTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

let private card id =
    { Id = CardDefinitionId id
      Name = id
      CardType = "personal"
      Effect = "Add one to a roll."
      Timing = Some "after a roll"
      Cost = None
      Flavor = None
      Art = None
      TextOnly = false }

let private sample =
    { Revision = { Package = PackageId "sample"; Revision = 1 }
      Name = "Sample"
      BasedOn = None
      Occupations = []
      Advancements = []
      Attributions = []
      Capabilities = []
      Items = []
      Handoff = None
      DegreeTables = []
      Resources = [ { Id = "resolve"; Label = "Resolve"; Minimum = 0; Maximum = 5; Starting = 3 } ]
      DicePresets = [ { Id = "check"; Label = "Check"; Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }; DegreeTable = None } ]
      Cards = [ card "steady"; card "push" ]
      Decks =
        [ { Id = "personal"
            Label = "Personal"
            Kind = SharedDeck
            Custody = DigitalCustody
            Entries = [ { Card = CardDefinitionId "steady"; Copies = 2 } ] } ]
      DrawRules =
        [ { Id = "exchange-refill"
            Occasion = StartOfExchange
            Source = "personal"
            Quantity = RefillTo 3
            Mandatory = true
            Shortage = PartialFulfilment
            HandLimit = DrawToCapacity
            DealOrder = OneCardPerRound
            Uses = None
            Offer = None
            Bonuses = []
            Cost = None
            Replacement = None
            Visibility = Table } ]
      Settings =
        { Seats = { LateJoin = NoOpeningDeal; Reclaim = RetainHand; ControllerChange = RetainHand }
          HandLimit = Some 5
          PublicHandCounts = true
          PublicDiscardFaces = true
          ReactionPolicy = { WhoMayReact = "any-seat"; Priority = None }
          Turns = TurnPolicy.conversational
          Groups = GroupPolicy.established } } 

[<Fact>]
let ``a well-formed package has no problems`` () =
    Assert.Empty(PackageValidation.validate sample)

[<Fact>]
let ``problems name the field and the kind (AV-012)`` () =
    let broken =
        { sample with
            Cards = [ card "steady"; card "steady" ]
            Resources = [ { Id = "resolve"; Label = "Resolve"; Minimum = 5; Maximum = 0; Starting = 0 } ]
            Decks =
                [ { Id = "personal"
                    Label = "Personal"
                    Kind = SharedDeck
                    Custody = DigitalCustody
                    Entries = [ { Card = CardDefinitionId "missing"; Copies = 1 } ] } ]
            DrawRules = [ { sample.DrawRules.Head with Source = "nowhere" } ] }

    let problems = PackageValidation.validate broken
    let kinds = problems |> List.map (fun p -> p.Field, p.Kind) |> Set.ofList
    Assert.Contains(("cards", DuplicateIdentifier), kinds)
    Assert.Contains(("resources[resolve]", InvalidRange), kinds)
    Assert.Contains(("decks[personal].entries", MissingReference), kinds)
    Assert.Contains(("drawRules[exchange-refill].source", MissingReference), kinds)

[<Fact>]
let ``a turn timer, a narrative prompt and capability ids are checked (AV-037, AV-038)`` () =
    let cap id = { Id = id; Label = id; Summary = ""; SuppressedBy = [] }

    let broken =
        { sample with
            Capabilities = [ cap "bite"; cap "bite" ]
            Settings = { sample.Settings with Turns = { Order = Initiative; TimerSeconds = Some 0; NarrativePrompt = Some " " } } }

    let fields = PackageValidation.validate broken |> List.map _.Field |> Set.ofList
    Assert.True(fields.Contains "settings.turns.timerSeconds")
    Assert.True(fields.Contains "settings.turns.narrativePrompt")
    Assert.True(fields |> Set.exists (fun f -> f.StartsWith "capabilities"))
    Assert.Empty(PackageValidation.validate { sample with Settings = { sample.Settings with Turns = { Order = Initiative; TimerSeconds = Some 30; NarrativePrompt = Some "Go" } } })

let private degree id atLeast atMost = { Id = id; Label = id; Summary = ""; AtLeast = atLeast; AtMost = atMost }

let private withTable degrees =
    { sample with
        DicePresets = [ { sample.DicePresets.Head with DegreeTable = Some "t" } ]
        DegreeTables = [ { Id = "t"; Label = "T"; Basis = RollTotal; Degrees = degrees } ] }

let private tableProblems degrees = PackageValidation.validate (withTable degrees)

[<Fact>]
let ``a well-formed degree table that a preset references is valid (AV-024)`` () =
    Assert.Empty(tableProblems [ degree "low" None (Some 6); degree "mid" (Some 7) (Some 9); degree "high" (Some 10) None ])
    Assert.Empty(PackageValidation.validate Presets.starterR2)

[<Fact>]
let ``an item rule names a defined card once and each restriction once (AV-042)`` () =
    let card = sample.Cards.Head.Id
    let rule restrictions = { Card = card; Restrictions = restrictions; Conditions = [] }
    let problems items = PackageValidation.validate { sample with Items = items } |> List.map _.Field
    Assert.DoesNotContain("items", problems [ rule [ Undroppable ] ])
    Assert.Contains("items", problems [ rule []; rule [] ])
    Assert.Contains("items[nothing]", problems [ { rule [] with Card = CardDefinitionId "nothing" } ])
    Assert.Contains($"items[{let (CardDefinitionId id) = card in id}].restrictions", problems [ rule [ Undroppable; Undroppable ] ])

[<Fact>]
let ``a preset naming a table the package does not define is a missing reference (AV-024)`` () =
    let problems = PackageValidation.validate { sample with DicePresets = [ { sample.DicePresets.Head with DegreeTable = Some "nope" } ] }
    Assert.Contains({ Field = "dicePresets[check].degreeTable"; Kind = MissingReference; Detail = "Degree table 'nope' is not defined in this package." }, problems)

[<Fact>]
let ``malformed degree tables are refused with the field named (AV-024)`` () =
    let fields degrees = tableProblems degrees |> List.map _.Field
    let kinds degrees = tableProblems degrees |> List.map _.Kind

    // empty
    Assert.Contains("degreeTables[t]", fields [])
    // overlapping, and touching bounds (both inclusive) overlap
    Assert.Contains("degreeTables[t].degrees", fields [ degree "a" None (Some 7); degree "b" (Some 7) None ])
    Assert.Contains("degreeTables[t].degrees", fields [ degree "a" (Some 1) (Some 9); degree "b" (Some 4) (Some 5) ])
    Assert.Contains("degreeTables[t].degrees", fields [ degree "a" None None; degree "b" None None ])
    // adjacent but not overlapping is fine
    Assert.Empty(fields [ degree "a" None (Some 6); degree "b" (Some 7) None ])
    // inverted
    Assert.Contains("degreeTables[t].degrees[a]", fields [ degree "a" (Some 9) (Some 3) ])
    // no label, duplicate degree ids
    Assert.Contains("degreeTables[t].degrees[a]", fields [ { degree "a" None (Some 3) with Label = " " } ])
    Assert.Contains(DuplicateIdentifier, kinds [ degree "a" None (Some 6); degree "a" (Some 7) None ])

[<Fact>]
let ``duplicate table ids and an unlabelled table are refused (AV-024)`` () =
    let one = (withTable [ degree "a" None None ]).DegreeTables.Head
    let problems = PackageValidation.validate { sample with DegreeTables = [ one; { one with Label = " " } ] }
    Assert.Contains(DuplicateIdentifier, problems |> List.map _.Kind)
    Assert.Contains("degreeTables[t]", problems |> List.map _.Field)

[<Fact>]
let ``a handoff policy is explicit: every resource has a rule, a transform names its target, a resource cannot transform (AV-042)`` () =
    let resource = sample.Resources.Head.Id
    let policy = { Injuries = Carry; Resources = sample.Resources |> List.map (fun r -> { Resource = r.Id; Action = Carry }); Consequences = Expire }
    let problems p = PackageValidation.validate { sample with Handoff = Some p } |> List.map _.Field
    Assert.DoesNotContain("handoff.injuries", problems policy)
    Assert.Empty(problems policy |> List.filter (fun f -> f.StartsWith "handoff"))
    Assert.Contains("handoff.injuries", problems { policy with Injuries = Transform " " })
    Assert.Contains("handoff.consequences", problems { policy with Consequences = Transform "" })
    Assert.Contains("handoff.resources", problems { policy with Resources = [] })
    Assert.Contains("handoff.resources[nothing]", problems { policy with Resources = { Resource = "nothing"; Action = Carry } :: policy.Resources })
    Assert.Contains($"handoff.resources[{resource}]", problems { policy with Resources = [ { Resource = resource; Action = Transform "x" } ] })
    Assert.Contains("handoff.resources", problems { policy with Resources = policy.Resources @ policy.Resources })
