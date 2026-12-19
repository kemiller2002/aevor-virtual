/// Drives the decider the way the session host does, in memory: decide against
/// the folded state, then append the decided events with sequences.
module Aevor.Table.Tests.Harness

open System
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table

let room = RoomId "room-1"
let gm = SeatId "gm"
let ada = SeatId "ada"
let ben = SeatId "ben"
let cy = SeatId "cy"
let at = DateTimeOffset(2026, 11, 30, 20, 0, 0, TimeSpan.Zero)

let private contextAt (now: DateTimeOffset) (events: EventEnvelope list) =
    let counter = ref 0

    { Now = now
      Random = RandomSource.deterministic (uint64 events.Length + 11UL)
      NewId =
        fun () ->
            counter.Value <- counter.Value + 1
            $"id-{events.Length}-{counter.Value}"
      DiceLimits = DiceRules.defaultLimits }

/// The decision context a command would get against `events` (for tests that choose their own catalog).
let contextFor (events: EventEnvelope list) = contextAt at events

let envelope issuer command =
    { CommandId = CommandId(Guid.NewGuid())
      Room = room
      Issuer = issuer
      CredentialGeneration = 1
      BasedOn = Sequence.zero
      Command = command }

let append (events: EventEnvelope list) (issuer: SeatId) (cause: CommandId) (decided: Decided list) =
    let start = Sequence.value (Decider.fold events).Sequence

    events
    @ (decided
       |> List.mapi (fun i d ->
           { Room = room
             Sequence = Sequence(start + int64 i + 1L)
             EventId = EventId(Guid.NewGuid())
             CausedBy = cause
             Issuer = issuer
             RecordedAt = at
             Audience = d.Audience
             Event = d.Event }))

let private revision name = { Package = PackageId name; Revision = 1 }

let private card id =
    { Id = CardDefinitionId id; Name = id; CardType = "universal"; Effect = "Placeholder."; Timing = None; Cost = None; Flavor = None; Art = None; TextOnly = false }

let private rule id occasion source quantity shortage hand =
    { Id = id; Occasion = occasion; Source = source; Quantity = quantity; Mandatory = false
      Shortage = shortage; HandLimit = hand; DealOrder = OneCardPerRound; Uses = None; Offer = None; Bonuses = []; Cost = None; Replacement = None; Visibility = SeatsAndGameMasters Set.empty }

/// One shared card and a player-requested draw from it: the last-draw race.
let lastCard =
    { Presets.starter with
        Revision = revision "last-card"
        Cards = [ card "only" ]
        Decks = [ { Id = "shared"; Label = "Shared"; Kind = SharedDeck; Custody = DigitalCustody; Entries = [ { Card = CardDefinitionId "only"; Copies = 1 } ] } ]
        DrawRules = [ rule "grab" PlayerRequested "shared" (Fixed 1) PartialFulfilment DrawToCapacity ] }

/// A two-card personal deck with a recycling player draw and a GM award rule.
let recycling =
    { Presets.starter with
        Revision = revision "recycling"
        Cards = [ card "a"; card "b" ]
        Decks = [ { Id = "personal"; Label = "Personal"; Kind = PersonalDeck(SeatId ""); Custody = DigitalCustody; Entries = [ { Card = CardDefinitionId "a"; Copies = 1 }; { Card = CardDefinitionId "b"; Copies = 1 } ] } ]
        DrawRules =
          [ rule "deal" OpeningDeal "personal" (Fixed 2) PartialFulfilment DrawToCapacity
            rule "draw" PlayerRequested "personal" (Fixed 1) RecycleDiscards DrawToCapacity
            rule "bonus" GameMasterAward "personal" (Fixed 1) PartialFulfilment DrawToCapacity ] }

/// Reaction priority declared: spends before card plays.
let prioritized =
    { Presets.starter with
        Revision = revision "prioritized"
        Settings = { Presets.starter.Settings with ReactionPolicy = { WhoMayReact = "any-seat"; Priority = Some [ "spend:resolve"; "play-card" ] } } }

/// Hand sizes one, three and four then a refill to three (AV-108).
let refill =
    { Presets.starter with
        Revision = revision "refill"
        DrawRules = Presets.starter.DrawRules @ [ rule "bonus" GameMasterAward "personal" (Fixed 1) PartialFulfilment DrawToCapacity ] }

let private withSeats seats = { Presets.starter.Settings with Seats = seats }

/// A late joiner receives nothing until the GM deals (AV-109).
let manualJoin =
    { Presets.starter with
        Revision = revision "manual-join"
        Settings = withSeats { LateJoin = NoOpeningDeal; Reclaim = RetainHand; ControllerChange = RetainHand } }

/// A reclaimed seat is dealt a fresh opening hand (AV-109).
let redeal =
    { Presets.starter with
        Revision = revision "redeal"
        Settings = withSeats { LateJoin = DealOpeningOnJoin; Reclaim = RedealOpening; ControllerChange = RetainHand } }

/// One player-requested draw per seat per exchange (AV-110).
let limited =
    { Presets.starter with
        Revision = revision "limited"
        DrawRules =
          Presets.starter.DrawRules
          |> List.map (fun r ->
              if r.Id = "player-draw" then { r with Uses = Some { Limit = 1; Scope = PerExchange; CountZeroDraws = false } } else r) }

/// Offer three from the personal deck, keep one, the rest to the bottom in
/// displayed order (AV-116).
let offering =
    { Presets.starter with
        Revision = revision "offering"
        DrawRules =
          Presets.starter.DrawRules
          @ [ { rule "reward" GameMasterAward "personal" (Fixed 3) PartialFulfilment DrawToCapacity with
                  Offer = Some { Keep = 1; Remainder = BottomOfSource } } ] }

/// As `offering`, but the offer recycles the discards when the draw pile runs
/// short (AV-112, AV-116).
let offeringRecycled =
    { Presets.starter with
        Revision = revision "offering-recycled"
        DrawRules =
          Presets.starter.DrawRules
          @ [ { rule "reward" GameMasterAward "personal" (Fixed 3) RecycleDiscards DrawToCapacity with
                  Offer = Some { Keep = 1; Remainder = BottomOfSource } } ] }

/// A physical shared pile of three cards dealt by hand (AV-134, AV-135).
let physical =
    { lastCard with
        Revision = revision "physical"
        Cards = [ card "p1"; card "p2"; card "p3" ]
        Decks =
          [ { Id = "table"
              Label = "Table pile"
              Kind = SharedDeck
              Custody = PhysicalCustody
              Entries = [ "p1"; "p2"; "p3" ] |> List.map (fun c -> { Card = CardDefinitionId c; Copies = 1 }) } ]
        DrawRules = [ rule "grab" PlayerRequested "table" (Fixed 1) PartialFulfilment DrawToCapacity ] }

let private nextRevision name n = { Package = PackageId name; Revision = n }

/// Revision 9 of the starter (2 is the shipped degrees revision): Resolve's ceiling drops to 2 (clamps live values).
let tighter =
    { Presets.starter with
        Revision = nextRevision "aevor-starter" 9
        BasedOn = Some Presets.starterRevision
        Resources = Presets.starter.Resources |> List.map (fun r -> { r with Maximum = 2; Starting = 2 }) }

/// Revision 8 of the starter without the cards the table already holds (3 is the shipped offer-rule revision).
let withoutCards =
    { Presets.starter with
        Revision = nextRevision "aevor-starter" 8
        BasedOn = Some Presets.starterRevision
        Cards = Presets.starter.Cards |> List.filter (fun c -> c.CardType <> "universal")
        Decks = Presets.starter.Decks |> List.filter (fun d -> d.Id = "encounter")
        DrawRules = [] }

/// A named pile for a shared hand (AV-032).
let sharedHand =
    { Presets.starter with
        Revision = revision "shared-hand"
        Decks =
          Presets.starter.Decks
          @ [ { Id = "hand"; Label = "Shared hand"; Kind = NamedPile "hand"; Custody = DigitalCustody; Entries = [ { Card = CardDefinitionId "universal-1"; Copies = 1 } ] } ] }

/// Occupations, an advancement, and draws with a bonus, a cost and a
/// replacement (AV-117, AV-147, AV-148).
let builds =
    { Presets.starter with
        Revision = revision "builds"
        Occupations =
          [ { Id = "scout"; Label = "Scout"; Abilities = [ "tracking"; "stealth" ]; Allocations = [ "resolve", 4 ]
              Requires = [ "tracking" ]; Conflicts = [ "brawling" ]; StartingDeck = Some "personal" } ]
        Advancements =
          [ { Id = "keen-eye"; Label = "Keen eye"; Requires = [ "tracking" ]; Grants = [ "marksmanship" ]; ResourceChanges = [ "resolve", 1 ]; Deck = None; Unlocks = []; Approval = NoApproval }
            { Id = "master-tracker"; Label = "Master tracker"; Requires = [ "marksmanship"; "stealth" ]; Grants = [ "mastery" ]; ResourceChanges = []; Deck = None; Unlocks = []; Approval = NoApproval } ]
        DrawRules =
          Presets.starter.DrawRules
          @ [ { rule "bonus-draw" PlayerRequested "personal" (Fixed 1) PartialFulfilment DrawToCapacity with
                  Bonuses = [ { Id = "low"; Condition = HandAtMost 0; Extra = 2; Priority = 1 } ]
                  Cost = Some { Resource = "resolve"; Amount = 1 } }
              { rule "fallback" PlayerRequested "encounter" (Fixed 1) PartialFulfilment DrawToCapacity with Id = "fallback" } ] }

let private entry card copies : DeckEntry = { Card = CardDefinitionId card; Copies = copies }

let private deckRule timing : DeckChangeRule =
    { Additions = [ entry "universal-5" 1 ]
      Removals = [ entry "universal-4" 1; entry "universal-6" 3 ]
      Swaps = [ { Out = CardDefinitionId "universal-1"; In = CardDefinitionId "universal-3"; Copies = 1 } ]
      RequiresCards = [ entry "universal-1" 1 ]
      RequiresAdvancements = []
      MinSize = Some 10
      MaxSize = Some 14
      Timing = timing }

/// `builds` with deck changes (AV-148, DF-AEVOR-2026-0016): "trade" waits for
/// the next session, "trade-now" is the explicit in-session rule, "veteran"
/// needs "trade" taken first. The personal deck is universal-1..6, two each.
let deckBuilds =
    { builds with
        Revision = revision "deck-builds"
        Advancements =
          builds.Advancements
          @ [ { Id = "trade"; Label = "Trade a card"; Requires = []; Grants = [ "tradecraft" ]; ResourceChanges = []; Deck = Some(deckRule NextSession); Unlocks = []; Approval = NoApproval }
              { Id = "trade-now"; Label = "Trade a card now"; Requires = []; Grants = [ "haste" ]; ResourceChanges = []; Deck = Some(deckRule ApplyImmediately); Unlocks = []; Approval = NoApproval }
              { Id = "veteran"; Label = "Veteran"; Requires = []; Grants = []; ResourceChanges = []
                Deck = Some { deckRule NextSession with RequiresAdvancements = [ "trade" ]; Swaps = []; Removals = []; Additions = [ entry "universal-2" 1 ] }
                Unlocks = []; Approval = NoApproval } ] }

/// Advancement choices (AV-148, decision 16): an occupational option, an earned
/// one open across occupations, a higher earned one, and one that waits for a
/// game master. Scouts and drifters both start with 4 Resolve.
let choices =
    let option id unlocks approval grants : Advancement =
        { Id = id; Label = id; Requires = []; Grants = grants; ResourceChanges = []; Deck = None; Unlocks = unlocks; Approval = approval }

    { builds with
        Revision = revision "choices"
        Occupations =
          builds.Occupations
          @ [ { Id = "drifter"; Label = "Drifter"; Abilities = [ "wandering" ]; Allocations = [ "resolve", 4 ]; Requires = []; Conflicts = []; StartingDeck = Some "personal" } ]
        Advancements =
          [ option "scout-lore" [ OccupationUnlock "scout" ] NoApproval [ "lore" ]
            option "insight" [ ResourceUnlock("resolve", 4) ] NoApproval [ "insight" ]
            option "deep-insight" [ ResourceUnlock("resolve", 5) ] NoApproval [ "deep" ]
            option "sanctioned" [ ResourceUnlock("resolve", 1) ] GameMasterApproval [ "rank" ] ] }

/// A seat that takes over a character is redealt its opening hand (AV-109).
let redealController =
    { Presets.starter with
        Revision = revision "redeal-controller"
        Settings = withSeats { LateJoin = DealOpeningOnJoin; Reclaim = RetainHand; ControllerChange = RedealOpening } }

/// Three copies in a shared supply and an opening deal of two each, in rounds
/// or completing each hand (AV-113).
let sharedDeal order =
    { Presets.starter with
        Revision = revision (match order with OneCardPerRound -> "shared-rounds" | CompleteEachHand -> "shared-hands")
        Cards = [ card "s1"; card "s2"; card "s3" ]
        Decks =
          [ { Id = "supply"; Label = "Supply"; Kind = SharedDeck; Custody = DigitalCustody
              Entries = [ "s1"; "s2"; "s3" ] |> List.map (fun c -> { Card = CardDefinitionId c; Copies = 1 }) } ]
        DrawRules = [ { rule "deal" OpeningDeal "supply" (Fixed 2) PartialFulfilment DrawToCapacity with DealOrder = order } ] }

/// Only game masters may react (AV-031: a card affects an outcome only when
/// the package permits).
let gmReactions =
    { Presets.starter with
        Revision = revision "gm-reactions"
        Settings = { Presets.starter.Settings with ReactionPolicy = { WhoMayReact = "game-masters"; Priority = None } } }

/// Initiative order with a 30-second timer and a mandatory prompt, and two
/// creature capabilities (AV-037, AV-038).
let initiative =
    { Presets.starter with
        Revision = revision "initiative"
        Capabilities =
          [ { Id = "bite"; Label = "Bite"; Summary = "2 harm at close range"; SuppressedBy = [ "muzzled" ] }
            { Id = "howl"; Label = "Howl"; Summary = "Calls the pack"; SuppressedBy = [ "muzzled"; "silenced" ] }
            { Id = "keen-nose"; Label = "Keen nose"; Summary = "Tracks by scent"; SuppressedBy = [] } ]
        Settings =
          { Presets.starter.Settings with
              Turns = { Order = Initiative; TimerSeconds = Some 30; NarrativePrompt = Some "What does your character do?" }
              Groups = GroupPolicy.established } } 

/// As `initiative`, and players may leave their own group (owner decision 11).
let leaving =
    { initiative with
        Revision = revision "leaving"
        Settings = { initiative.Settings with Groups = { PlayersMayLeave = true } } }

/// Item rules as package data (DF-AEVOR-2026-0017): the lantern cannot be
/// dropped, the rope cannot be given away and has named conditions, the other
/// universal card can be recovered from the scene by a game master only.
let itemful =
    { Presets.starter with
        Revision = revision "itemful"
        Items =
          [ { Card = CardDefinitionId "universal-1"; Restrictions = [ Undroppable ]; Conditions = [] }
            { Card = CardDefinitionId "universal-2"; Restrictions = [ Untransferable ]; Conditions = [ "new"; "worn" ] }
            { Card = CardDefinitionId "universal-3"; Restrictions = [ RecoverByGameMasterOnly ]; Conditions = [] } ] }

/// A handoff policy as package data (DF-AEVOR-2026-0017 v1.1.0): injuries
/// carry, Resolve refreshes to the package value, consequences carry.
let carrying =
    { itemful with
        Revision = revision "carrying"
        Handoff = Some { Injuries = Carry; Resources = [ { Resource = "resolve"; Action = Reset } ]; Consequences = Carry } }

let private known = [ choices; leaving; carrying; itemful; deckBuilds; initiative; sharedDeal OneCardPerRound; sharedDeal CompleteEachHand; gmReactions; redealController; builds; tighter; withoutCards; sharedHand; lastCard; recycling; prioritized; refill; manualJoin; redeal; limited; offering; offeringRecycled; physical ]

let private catalog (r: PackageRevision) =
    known |> List.tryFind (fun p -> p.Revision = r) |> Option.orElse (Presets.find r)

/// The full event list after the command decided at `now`, or its refusal.
let runAt (now: DateTimeOffset) (events: EventEnvelope list) (issuer: SeatId) (command: RoomCommand) : Result<EventEnvelope list, Refusal> =
    let state = Decider.fold events
    let env = envelope issuer command

    Decider.decideWith catalog (contextAt now events) state env
    |> Result.map (append events issuer env.CommandId)

/// The full event list after the command, or its refusal.
let run events issuer command = runAt at events issuer command

let ok =
    function
    | Ok v -> v
    | Error(r: Refusal) -> failwith $"{r.Code}: {r.Explanation}"

let refusalCode =
    function
    | Error(r: Refusal) -> r.Code
    | Ok _ -> failwith "accepted"

let step events issuer command = run events issuer command |> ok

/// A started room on the starter preset with the given seats claimed.
let startedOn (revision: PackageRevision) (seats: SeatId list) =
    let created = step [] gm (CreateRoom("Night one", revision, None))

    seats
    |> List.fold (fun events seat -> step events seat (ClaimSeat $"{seat}")) created
    |> fun events -> step events gm StartSession

let started seats = startedOn Presets.starterRevision seats

let state events = Decider.fold events

/// The events a command added.
let added (before: EventEnvelope list) (after: EventEnvelope list) = after |> List.skip before.Length

let roll audience =
    RollDice
        { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 1; Operation = None }
          Audience = audience
          ManualFaces = None; Preset = None }

/// Every listed seat agrees to all research recording (AV-068).
let consenting (seats: SeatId list) (events: EventEnvelope list) =
    seats |> List.fold (fun ev seat -> step ev seat (RecordConsent { Scopes = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]; Experience = None })) events

/// The full event list after a ready-made envelope (for tests that set `BasedOn`).
let runEnvelope (events: EventEnvelope list) (env: CommandEnvelope) : Result<EventEnvelope list, Refusal> =
    Decider.decideWith catalog (contextAt at events) (Decider.fold events) env
    |> Result.map (append events env.Issuer env.CommandId)

/// Appends events a command would have decided, as the host stores them. For
/// tests that need a state a decider cannot reach yet.
let appendEvents (events: EventEnvelope list) (issuer: SeatId) (decided: (Audience * RoomEvent) list) =
    append events issuer (CommandId(Guid.NewGuid())) (decided |> List.map (fun (audience, event) -> { Audience = audience; Event = event }))

/// The conservation check every item test ends with (DF-AEVOR-2026-0017):
/// the units of each item across characters, the scene, retired and awaiting
/// a ruling equal the units issued, and each item's issued units equal the
/// units the test brought in.
let accounted (events: EventEnvelope list) (issued: (ItemId * int) list) =
    let items = (state events).Items
    Xunit.Assert.Empty(ItemLedger.audit items)

    for (id, quantity) in issued do
        Xunit.Assert.Equal(quantity, items[id].Issued)
