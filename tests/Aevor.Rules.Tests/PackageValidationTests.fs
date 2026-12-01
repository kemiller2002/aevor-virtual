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
      Resources = [ { Id = "resolve"; Label = "Resolve"; Minimum = 0; Maximum = 5; Starting = 3 } ]
      DicePresets = [ { Id = "check"; Label = "Check"; Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None } } ]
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
          Turns = TurnPolicy.conversational } }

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
