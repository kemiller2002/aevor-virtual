namespace Aevor.Rules

open Aevor.Contracts

/// The example package configurations of docs/requirements.md ("authoring
/// fixtures for tests, not adopted Aevor mechanics"), as rules. Tests drive
/// the planner with these.
[<RequireQualifiedAccess>]
module Fixtures =
    let private rule id occasion source quantity =
        { Id = id
          Occasion = occasion
          Source = source
          Quantity = quantity
          Mandatory = true
          Shortage = PartialFulfilment
          HandLimit = DrawToCapacity
          DealOrder = OneCardPerRound
          Uses = None
          Offer = None
          Bonuses = []
          Cost = None
          Replacement = None
          Visibility = Table }

    /// First seat assignment: deal three from each personal deck once.
    let firstSeatDeal = rule "first-seat" OpeningDeal "personal" (Fixed 3)

    /// Start of exchange: refill eligible personal hands to three.
    let exchangeRefill = rule "refill" StartOfExchange "personal" (RefillTo 3)

    /// Shared encounter reveal: draw one to the public slot.
    let encounterReveal = rule "reveal" StartOfEncounter "encounter" (Fixed 1)

    /// Optional reward: offer three from the shared deck, keep one, place the
    /// other two on the bottom in displayed order (AV-116).
    let offerReward =
        { (rule "reward" GameMasterAward "shared" (Fixed 3)) with
            Mandatory = false
            Offer = Some { Keep = 1; Remainder = BottomOfSource } }

    /// A package holding every example configuration of requirements.md, for
    /// tests and as an authoring sample (not adopted Aevor mechanics).
    let examplePackage: RulesPackage =
        { Presets.starter with
            Revision = { Package = PackageId "requirements-examples"; Revision = 1 }
            Name = "Requirements example configurations (fixture)"
            Decks =
              Presets.starter.Decks
              @ [ { Id = "shared"
                    Label = "Shared deck"
                    Kind = SharedDeck
                    Custody = DigitalCustody
                    Entries = Presets.starter.Cards |> List.truncate 4 |> List.map (fun c -> { Card = c.Id; Copies = 1 }) } ]
            DrawRules = [ firstSeatDeal; exchangeRefill; encounterReveal; offerReward ] }
