/// The table domain as the session tests compose it: Package A's decider over
/// the starter preset plus one test package with a small shared deck, so the
/// session's properties (ordering, idempotency, visibility) are exercised
/// against the real rules (AV-077).
module Aevor.Tests.TestRules

open Aevor.Contracts
open Aevor.Rules
open Aevor.Table

let revision =
    { Package = PackageId "aevor-session-test"
      Revision = 1 }

/// A one-copy shared pile any player may draw from: the contested last card.
let sharedDeck = PileId "shared"

/// Built by copying the starter's own deck and rule, so a field Package A
/// adds to the package schema needs no change here.
let package: RulesPackage =
    let template = Presets.starter.Decks |> List.find (fun d -> not (Decks.isPersonal d))
    let rule = Presets.starter.DrawRules |> List.find (fun r -> r.Occasion = PlayerRequested)

    { Presets.starter with
        Revision = revision
        Name = "Session test package"
        Decks =
            Presets.starter.Decks
            @ [ { template with
                    Id = "shared"
                    Label = "Shared deck"
                    Kind = SharedDeck
                    Entries = [ { Card = CardDefinitionId "universal-1"; Copies = 1 } ] } ]
        DrawRules =
            Presets.starter.DrawRules
            @ [ { rule with
                    Id = "shared-draw"
                    Source = "shared"
                    Quantity = Fixed 1
                    Shortage = PartialFulfilment
                    Visibility = SeatsAndGameMasters Set.empty } ] }

/// A later revision of the same package that narrows Resolve to 0..4, so a
/// character holding 5 migrates by clamping (AV-149).
let laterRevision = { revision with Revision = 2 }

let laterPackage: RulesPackage =
    { package with
        Revision = laterRevision
        Resources = package.Resources |> List.map (fun r -> { r with Maximum = 4 }) }

/// A later revision that drops every card, so no card can migrate to it.
let cardlessRevision = { revision with Revision = 3 }

let cardlessPackage: RulesPackage = { package with Revision = cardlessRevision; Cards = [] }

/// Initiative order with a timer and a prompt, and creature capabilities
/// (AV-037, AV-038).
let initiativeRevision = { revision with Revision = 4 }

let initiativePackage: RulesPackage =
    { package with
        Revision = initiativeRevision
        Capabilities = [ { Id = "bite"; Label = "Bite"; Summary = "2 harm"; SuppressedBy = [ "muzzled" ] } ]
        Settings =
            { package.Settings with
                Turns = { Order = Initiative; TimerSeconds = Some 60; NarrativePrompt = Some "What do you do?" }
                Groups = GroupPolicy.established } } 

/// A package whose handoff policy carries injuries and consequences and
/// refreshes every resource (DF-AEVOR-2026-0017 v1.1.0).
let carryingRevision = { revision with Revision = 8 }

let carryingPackage: RulesPackage =
    { package with
        Revision = carryingRevision
        Handoff = Some { Injuries = Carry; Resources = package.Resources |> List.map (fun r -> { Resource = r.Id; Action = Reset }); Consequences = Carry } }

let catalog (wanted: PackageRevision) =
    if wanted = revision then Some package
    elif wanted = initiativeRevision then Some initiativePackage
    elif wanted = laterRevision then Some laterPackage
    elif wanted = cardlessRevision then Some cardlessPackage
    elif wanted = carryingRevision then Some carryingPackage
    else Presets.find wanted

let decide: DecisionContext -> TableState -> CommandEnvelope -> Result<Decided list, Refusal> =
    Decider.decideWith catalog

/// A player's draw from their own personal deck.
let personalDraw = DrawCards(Some "player-draw", PileId "personal", 1)

let sharedDraw = DrawCards(Some "shared-draw", sharedDeck, 1)

/// The cards in a seat's hand.
let hand (seat: SeatId) (state: TableState) = TableState.hand seat state
