namespace Aevor.Rules

open Aevor.Contracts

/// The ready-to-play preset (AV-009) as data. Every number, label and card
/// text below is a placeholder an author replaces (AV-010); none is an
/// adopted Aevor mechanic (DF-AEVOR-2026-0008). The decider reads only the
/// package, so changing this value changes no code path.
[<RequireQualifiedAccess>]
module Presets =
    let starterRevision =
        { Package = PackageId "aevor-starter"
          Revision = 1 }

    let private card id name cardType effect =
        { Id = CardDefinitionId id
          Name = name
          CardType = cardType
          Effect = effect
          Timing = None
          Cost = None
          Flavor = None
          Art = None
          TextOnly = false }

    let private universal =
        [ for n in 1..6 -> card $"universal-{n}" $"Provisional card {n}" "universal" $"Placeholder effect {n}: replace with Aevor card text." ]

    let private encounter =
        [ for n in 1..4 -> card $"encounter-{n}" $"Provisional encounter {n}" "encounter" $"Placeholder encounter effect {n}." ]

    /// The game master's offer (AV-116): three cards from the recipient's
    /// personal deck, keep one, the rest to the bottom. It was added to the
    /// starter after revision 1 was in use; it now lives in revision 3
    /// (DF-AEVOR-2026-0014, decision 12), and revision 1 is as first published.
    let private offerRule: DrawRule =
        { Id = "offer"
          Occasion = GameMasterAward
          Source = "personal"
          Quantity = Fixed 3
          Mandatory = false
          Shortage = PartialFulfilment
          HandLimit = DrawToCapacity
          DealOrder = CompleteEachHand
          Uses = None
          Offer = Some { Keep = 1; Remainder = BottomOfSource }
          Bonuses = []
          Cost = None
          Replacement = None
          Visibility = SeatsAndGameMasters Set.empty }

    let starter: RulesPackage =
        { Revision = starterRevision
          Name = "Aevor starter (provisional)"
          BasedOn = None
          Resources =
            [ { Id = "resolve"
                Label = "Resolve"
                Minimum = 0
                Maximum = 5
                Starting = 3 } ]
          DicePresets =
            [ { Id = "d6"
                Label = "One d6"
                Expression = { Groups = [ { Count = 1; Sides = 6 } ]; Modifier = 0; Operation = None }
                DegreeTable = None }
              { Id = "2d6"
                Label = "Two d6"
                Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
                DegreeTable = None }
              { Id = "d20"
                Label = "One d20"
                Expression = { Groups = [ { Count = 1; Sides = 20 } ]; Modifier = 0; Operation = None }
                DegreeTable = None } ]
          Cards = universal @ encounter
          Decks =
            [ { Id = "personal"
                Label = "Personal deck"
                // A template: one pile per seat is created when the seat is
                // first dealt to; the seat id here is a placeholder.
                Kind = PersonalDeck(SeatId "")
                Custody = DigitalCustody
                Entries = universal |> List.map (fun c -> { Card = c.Id; Copies = 2 }) }
              { Id = "encounter"
                Label = "Encounter deck"
                Kind = EncounterDeck
                Custody = DigitalCustody
                Entries = encounter |> List.map (fun c -> { Card = c.Id; Copies = 1 }) } ]
          Occupations = []
          Advancements = []
          Items = []
          Handoff = None
          DegreeTables = []
          Attributions = []
          Capabilities = []
          DrawRules =
            [ { Id = "opening-deal"
                Occasion = OpeningDeal
                Source = "personal"
                Quantity = Fixed 3
                Mandatory = true
                Shortage = PartialFulfilment
                HandLimit = DrawToCapacity
                DealOrder = OneCardPerRound
                Uses = None
                Offer = None
                Bonuses = []
                Cost = None
                Replacement = None
                Visibility = SeatsAndGameMasters Set.empty }
              { Id = "exchange-refill"
                Occasion = StartOfExchange
                Source = "personal"
                Quantity = RefillTo 3
                Mandatory = true
                Shortage = RecycleDiscards
                HandLimit = DrawToCapacity
                DealOrder = OneCardPerRound
                Uses = None
                Offer = None
                Bonuses = []
                Cost = None
                Replacement = None
                Visibility = SeatsAndGameMasters Set.empty }
              { Id = "player-draw"
                Occasion = PlayerRequested
                Source = "personal"
                Quantity = Fixed 1
                Mandatory = false
                Shortage = PartialFulfilment
                HandLimit = DeclineWholeDraw
                DealOrder = CompleteEachHand
                Uses = None
                Offer = None
                Bonuses = []
                Cost = None
                Replacement = None
                Visibility = SeatsAndGameMasters Set.empty }
              { Id = "encounter-reveal"
                Occasion = StartOfEncounter
                Source = "encounter"
                Quantity = Fixed 1
                Mandatory = true
                Shortage = RecycleDiscards
                HandLimit = DrawToCapacity
                DealOrder = CompleteEachHand
                Uses = None
                Offer = None
                Bonuses = []
                Cost = None
                Replacement = None
                Visibility = Table } ]
          Settings =
            { Seats =
                { LateJoin = DealOpeningOnJoin
                  Reclaim = RetainHand
                  ControllerChange = RetainHand }
              HandLimit = Some 5
              PublicHandCounts = true
              PublicDiscardFaces = true
              ReactionPolicy =
                { WhoMayReact = "any-seat"
                  Priority = None }
              Turns = TurnPolicy.conversational
              Groups = GroupPolicy.established } } 

    /// Revision 3 is revision 1 plus the game master's offer rule: the
    /// package revision 1 became when the rule was added to it in place
    /// (commit 6efd17e). Revision 1 is as first published (decision 12).
    let starterR3: RulesPackage =
        { starter with
            Revision = { starterRevision with Revision = 3 }
            BasedOn = Some starterRevision
            DrawRules = starter.DrawRules @ [ offerRule ] }

    /// Revision 2 adds provisional degrees of success (AV-024) as two named
    /// tables that two new presets reference; the three presets it inherits
    /// are plain rolls and stay so (DF-AEVOR-2026-0015). Revision 1 is
    /// untouched: a room pinned to it plays as it always did. Like every
    /// number in the starter, the thresholds are placeholders for an author.
    /// Revision 2 first shipped with package-wide degrees; nothing was
    /// deployed, so its data was reshaped in place (DF-AEVOR-2026-0015).
    let starterR2: RulesPackage =
        { starter with
            DrawRules = starter.DrawRules @ [ offerRule ]
            Revision = { starterRevision with Revision = 2 }
            BasedOn = Some starterRevision
            DicePresets =
              starter.DicePresets
              @ [ { Id = "2d6-check"
                    Label = "Two d6 check, with degrees"
                    Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
                    DegreeTable = Some "check" }
                  { Id = "2d6-contest"
                    Label = "Two d6 contest, with degrees"
                    Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
                    DegreeTable = Some "contest" } ]
            DegreeTables =
              [ { Id = "check"
                  Label = "Check"
                  Basis = RollTotal
                  Degrees =
                    [ { Id = "setback"
                        Label = "Setback"
                        Summary = "It goes wrong; the game master says what it costs."
                        AtLeast = None
                        AtMost = Some 6 }
                      { Id = "partial"
                        Label = "Success at a cost"
                        Summary = "It works, with a complication."
                        AtLeast = Some 7
                        AtMost = Some 9 }
                      { Id = "full"
                        Label = "Full success"
                        Summary = "It works."
                        AtLeast = Some 10
                        AtMost = None } ] }
                { Id = "contest"
                  Label = "Contest"
                  Basis = OpposedMargin
                  Degrees =
                    [ { Id = "lost"
                        Label = "Lost"
                        Summary = "The other side prevails."
                        AtLeast = None
                        AtMost = Some -1 }
                      { Id = "even"
                        Label = "Stalemate"
                        Summary = "Neither side prevails."
                        AtLeast = Some 0
                        AtMost = Some 0 }
                      { Id = "narrow"
                        Label = "Narrow win"
                        Summary = "It works, barely."
                        AtLeast = Some 1
                        AtMost = Some 3 }
                      { Id = "clear"
                        Label = "Clear win"
                        Summary = "It works well."
                        AtLeast = Some 4
                        AtMost = None } ] } ] }

    /// Revision 4 is revision 2 plus a preset that settles against a fixed
    /// difficulty the game master selects (decision 15): its table is on the
    /// target margin. Revision 2 is immutable, so the preset is a new
    /// revision; the default for new rooms stays revision 2 (decision 14).
    let starterR4: RulesPackage =
        { starterR2 with
            Revision = { starterRevision with Revision = 4 }
            BasedOn = Some starterR2.Revision
            DicePresets =
              starterR2.DicePresets
              @ [ { Id = "2d6-versus-target"
                    Label = "Two d6 against a target"
                    Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
                    DegreeTable = Some "difficulty" } ]
            DegreeTables =
              starterR2.DegreeTables
              @ [ { Id = "difficulty"
                    Label = "Difficulty"
                    Basis = TargetMargin
                    Degrees =
                      [ { Id = "missed"; Label = "Missed"; Summary = "Short of the target."; AtLeast = None; AtMost = Some -1 }
                        { Id = "made"; Label = "Just made it"; Summary = "Exactly the target."; AtLeast = Some 0; AtMost = Some 0 }
                        { Id = "cleared"; Label = "Made it"; Summary = "Beat the target."; AtLeast = Some 1; AtMost = Some 3 }
                        { Id = "easily"; Label = "Made it easily"; Summary = "Beat the target by a wide margin."; AtLeast = Some 4; AtMost = None } ] } ] }

    /// Revision 5 is revision 4 plus the handoff policy (decision 17, AV-042):
    /// injuries and outstanding consequences carry into the next room and every
    /// resource is refreshed to the package value, and players may leave a
    /// group (decision 11). Revision 4 is immutable, so this is a new revision;
    /// the default for new rooms stays revision 2 (decision 14).
    let starterR5: RulesPackage =
        { starterR4 with
            Revision = { starterRevision with Revision = 5 }
            BasedOn = Some starterR4.Revision
            Handoff =
              Some
                  { Injuries = Carry
                    Resources = starterR4.Resources |> List.map (fun r -> { Resource = r.Id; Action = Reset })
                    Consequences = Carry }
            Settings = { starterR4.Settings with Groups = { PlayersMayLeave = true } } }

    /// A rules package for showing advancement choices at a real table
    /// (AV-148, decision 16): starter revision 2 plus one advancement, which
    /// waits for the game master and swaps one card of the player's deck for
    /// another at the next session. It is not the default; a room is created
    /// with it on request.
    let advancementDemo: RulesPackage =
        { starterR2 with
            Revision = { Package = PackageId "aevor-advancement-demo"; Revision = 1 }
            BasedOn = Some starterR2.Revision
            Name = "Aevor advancement demo (provisional)"
            Advancements =
              [ { Id = "second-wind"
                  Label = "Second wind"
                  Requires = []
                  Grants = [ "second-wind" ]
                  ResourceChanges = []
                  Unlocks = [ ResourceUnlock("resolve", 1) ]
                  Approval = GameMasterApproval
                  Deck =
                    Some
                      { Additions = []
                        Removals = []
                        Swaps = [ { Out = CardDefinitionId "universal-1"; In = CardDefinitionId "universal-2"; Copies = 1 } ]
                        RequiresCards = []
                        RequiresAdvancements = []
                        MinSize = None
                        MaxSize = None
                        Timing = NextSession } } ] }

    /// Every package this build ships, by revision.
    let builtIn: RulesPackage list = [ starter; starterR2; starterR3; starterR4; starterR5; advancementDemo ]

    let find (revision: PackageRevision) : RulesPackage option =
        builtIn |> List.tryFind (fun p -> p.Revision = revision)
