namespace Aevor.Table

open Aevor.Contracts

/// A character or other entity with package-defined resources (AV-034). A
/// resource absent from `Resources` holds its package's starting value.
type Character =
    { Id: EntityId
      Name: string
      Owner: SeatId option
      Resources: Map<string, int>
      Conditions: Map<string, ConditionExpiry>
      Abilities: string list
      Occupation: string option
      /// A creature's package capabilities, active or not (AV-038).
      Capabilities: CapabilityDefinition list
      /// The group whose pool and conditions it shares (AV-038).
      Group: EntityId option
      /// The advancements the character has taken, in order (AV-148); a deck
      /// change may require an earlier one.
      Advancements: string list
      /// What the character holds: card definitions of the pinned package,
      /// in the order gained (AV-042).
      Possessions: CardDefinitionId list }

/// A deck change an advancement chose that takes effect when session
/// `Effective` starts (AV-148, DF-AEVOR-2026-0016): copies to add and to
/// remove by card definition. Nothing has moved yet.
type PendingDeckChange =
    { Entity: EntityId
      Advancement: string
      Effective: int
      Additions: DeckEntry list
      Removals: DeckEntry list }

/// A player's advancement waiting for a game master (AV-148, decision 16).
type PendingAdvancement =
    { Id: AdvancementRequestId
      Entity: EntityId
      Advancement: string
      Choice: DeckChoice
      RequestedBy: SeatId }

/// Why a copy left its deck for good: it stays in `Cards` (zone
/// `RemovedFromPlay`) so the history keeps it, and never returns to play.
type DeckRetirement =
    { Entity: EntityId
      Advancement: string
      Session: int }

/// Entities that share the `Pooled` resources and the group's conditions
/// (AV-038). The group is itself an entity in `Characters`, which holds the
/// pool's balances and the group's conditions.
type Group =
    { Id: EntityId
      Name: string
      Members: EntityId list
      Pooled: string list }

/// The current turn of an encounter under initiative order (AV-037).
type TurnState =
    { Encounter: EncounterId
      Order: EntityId list
      Current: EntityId
      Deadline: System.DateTimeOffset option
      Prompt: string option }

/// A choice, optional effect or proposed detail awaiting a decision, or the
/// decision once made (AV-024, AV-033, AV-041).
type Choice =
    { Id: ChoiceId
      Kind: ChoiceKind
      Text: string
      Subject: RollId option
      Decider: SeatId option
      RaisedBy: SeatId
      Resolution: (ChoiceResolution * SeatId) option }

type NotebookEntry =
    { Id: EntryId
      Author: SeatId
      Text: string
      Kind: NotebookKind
      Links: HandoutId list
      Shared: Audience }

type Encounter =
    { Id: EncounterId
      Name: string
      /// The current exchange, if any has begun (AV-036).
      Exchange: ExchangeId option
      Exchanges: int
      /// The revealed encounter card; stays until replaced (AV-029).
      Card: CardCopy option
      /// `Some outcome` once the encounter has ended.
      Outcome: string option
      /// Objectives and whether each is complete (AV-036, AV-040).
      Objectives: Map<string, bool> }

/// One reaction window and what was submitted into it (AV-131..AV-133). Every
/// intention is preserved, in the order it was recorded.
type ReactionWindow =
    { Id: ReactionWindowId
      Subject: RollId
      Status: ReactionLifecycle.WindowState
      Intentions: (SeatId * ReactionIntent) list
      /// The ruling that closed or reopened the window last, if any.
      Ruling: RulingId option }

/// Cards reserved for a seat to choose from (AV-116).
type Offer =
    { Id: OfferId
      Recipient: SeatId
      Keep: int
      /// In the order offered; the remainder goes on in this order.
      Offered: CardCopyId list
      Remainder: RemainderDestination
      Source: PileId
      Open: bool }

/// One recorded award, with the encounter and exchange it happened in, so
/// allowances can be counted per scope (AV-110).
type DrawEntry =
    { Award: string
      Seat: SeatId
      Rule: string
      Granted: int
      Encounter: EncounterId option
      Exchange: ExchangeId option }

/// A flag of confusion or friction and its later explanation (AV-066).
type Flag =
    { Id: FlagId
      Seat: SeatId
      Kind: FrictionKind
      Place: FlagPlace
      Rules: PackageRevision
      Explanation: string option }

/// The authoritative state of one room, rebuilt by folding its events
/// (checkpoint + subsequent events reconstruct the same state, AV-121).
/// Server-side only: it holds hidden information (deck order, private hands)
/// and is never sent to a client; clients receive projections.
type TableState =
    { Room: RoomId option
      Name: string
      State: RoomState
      Rules: PackageRevision option
      AdmissionOpen: bool
      Seats: Map<SeatId, Seat>
      Cards: Map<CardCopyId, CardCopy * Zone>
      /// The piles that exist, including per-seat personal piles and each
      /// pile's discard pile.
      Piles: Map<PileId, Pile>
      /// Order of every pile, top first. ServerOnly (AV-026).
      PileOrder: Map<PileId, CardCopyId list>
      /// The draw pile each copy came from; discards return to its discard
      /// pile (AV-027).
      Homes: Map<CardCopyId, PileId>
      /// Award ids already recorded; a repeated award is refused (AV-115).
      Awards: Set<string>
      Rolls: Map<RollId, DiceResult>
      RollOwners: Map<RollId, SeatId>
      RollAudiences: Map<RollId, Audience>
      /// The opposed checks already resolved, by the first roll (AV-024).
      Opposed: Map<RollId, OpposedResult>
      /// Rolls settled against a fixed difficulty (decision 15).
      Targets: Map<RollId, TargetResult>
      /// The event that settled each roll, so a correction of it reopens the
      /// roll (decision 15).
      Settlements: Map<EventId, RollId>
      Characters: Map<EntityId, Character>
      Encounters: Map<EncounterId, Encounter>
      /// The encounter that has not ended, if any.
      ActiveEncounter: EncounterId option
      Rulings: Map<RulingId, string>
      /// The audience each event was first delivered to, so a correction can
      /// say whether a secret was already disclosed (AV-050).
      EventAudiences: Map<EventId, Audience>
      ReactionWindows: Map<ReactionWindowId, ReactionWindow>
      Offers: Map<OfferId, Offer>
      DrawLog: DrawEntry list
      /// Physical piles whose order is unknown until the operator confirms
      /// them (AV-135).
      UnknownOrder: Set<PileId>
      Scenario: ScenarioRef option
      /// The launched scenario's prepared encounter names (game masters).
      ScenarioEncounters: string list
      /// Full handouts, server-side only; players see revealed portions.
      Handouts: Map<HandoutId, Handout>
      HandoutReveals: Map<HandoutId * string, Audience>
      Scene: Map<SceneField, string>
      Choices: Map<ChoiceId, Choice>
      /// Face-down cards in play and the seat that played each (AV-032).
      FaceDown: Map<CardCopyId, SeatId>
      Notebook: Map<EntryId, NotebookEntry>
      Recap: string
      Reminders: Map<SeatId, string list>
      CarryOvers: CarryOver list
      /// Every item with its units by holder and its history (AV-042,
      /// DF-AEVOR-2026-0017).
      Items: Map<ItemId, ItemRecord>
      /// The campaign this room belongs to once it started from a handoff; a
      /// room that did not is the root of its own campaign.
      Campaign: CampaignId option
      /// Handoffs this room committed, with the room that claimed each.
      Handoffs: Map<HandoffId, CommittedHandoff>
      /// The handoff and source room this room was initialized from, once.
      InitializedFrom: (HandoffId * RoomId) option
      /// What each committed handoff's policy did to injuries, resources and consequences.
      HandoffEffects: Map<HandoffId, HandoffEffects>
      /// The injuries this room carried in, by their kept identity: the character and the condition.
      CarriedInjuries: Map<string, EntityId * string>
      /// The handoff whose effects this room applied, once.
      EffectsApplied: HandoffId option
      Flags: Map<FlagId, Flag>
      /// Each seat's debrief (AV-067).
      Debriefs: Map<SeatId, string>
      /// Each seat's latest research consent (AV-068); absent means never asked.
      Consents: Map<SeatId, ResearchConsent>
      /// The packet version of a declared blind playtest (AV-140).
      BlindPacket: string option
      Groups: Map<EntityId, Group>
      /// The ordinal of the current session: 1 once the room starts, one
      /// more with each reopening (AV-148).
      Sessions: int
      /// Deck changes waiting for their session, oldest first (AV-148).
      PendingDeck: PendingDeckChange list
      /// Advancements waiting for a game master's answer, oldest first (AV-148).
      PendingAdvancements: PendingAdvancement list
      /// Copies retired from a deck by an advancement (AV-148).
      Retired: Map<CardCopyId, DeckRetirement>
      /// The running turn when an encounter uses initiative order (AV-037).
      Turns: TurnState option
      Sequence: Sequence }

[<RequireQualifiedAccess>]
module TableState =
    let empty =
        { Room = None
          Name = ""
          State = Open
          Rules = None
          AdmissionOpen = true
          Seats = Map.empty
          Cards = Map.empty
          Piles = Map.empty
          PileOrder = Map.empty
          Homes = Map.empty
          Awards = Set.empty
          Rolls = Map.empty
          RollOwners = Map.empty
          RollAudiences = Map.empty
          Opposed = Map.empty
          Targets = Map.empty
          Settlements = Map.empty
          Characters = Map.empty
          Encounters = Map.empty
          ActiveEncounter = None
          Rulings = Map.empty
          EventAudiences = Map.empty
          ReactionWindows = Map.empty
          Offers = Map.empty
          DrawLog = []
          UnknownOrder = Set.empty
          Scenario = None
          ScenarioEncounters = []
          Handouts = Map.empty
          HandoutReveals = Map.empty
          Scene = Map.empty
          Choices = Map.empty
          FaceDown = Map.empty
          Notebook = Map.empty
          Recap = ""
          Reminders = Map.empty
          CarryOvers = []
          Items = Map.empty
          Campaign = None
          Handoffs = Map.empty
          InitializedFrom = None
          HandoffEffects = Map.empty
          CarriedInjuries = Map.empty
          EffectsApplied = None
          Flags = Map.empty
          Debriefs = Map.empty
          Consents = Map.empty
          BlindPacket = None
          Groups = Map.empty
          Sessions = 0
          PendingDeck = []
          PendingAdvancements = []
          Retired = Map.empty
          Turns = None
          Sequence = Sequence.zero }

    /// Convention: each draw pile's discards go to its own discard pile.
    let discardOf = Aevor.Rules.Decks.discardOf

    let order (pile: PileId) (state: TableState) =
        state.PileOrder |> Map.tryFind pile |> Option.defaultValue []

    /// The copies in a seat's hand, in no particular order.
    let hand (seat: SeatId) (state: TableState) =
        state.Cards
        |> Map.toList
        |> List.filter (fun (_, (_, zone)) -> zone = InHand seat)
        |> List.map fst

    /// The balance of a resource, falling back to the package's starting value.
    let balance (package: RulesPackage) (character: Character) (resource: string) =
        character.Resources
        |> Map.tryFind resource
        |> Option.orElse (package.Resources |> List.tryFind (fun r -> r.Id = resource) |> Option.map _.Starting)
        |> Option.defaultValue 0
