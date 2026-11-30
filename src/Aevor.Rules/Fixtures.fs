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
          Visibility = Table }

    /// First seat assignment: deal three from each personal deck once.
    let firstSeatDeal = rule "first-seat" OpeningDeal "personal" (Fixed 3)

    /// Start of exchange: refill eligible personal hands to three.
    let exchangeRefill = rule "refill" StartOfExchange "personal" (RefillTo 3)

    /// Shared encounter reveal: draw one to the public slot.
    let encounterReveal = rule "reveal" StartOfEncounter "encounter" (Fixed 1)
