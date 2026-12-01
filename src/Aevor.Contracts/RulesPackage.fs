namespace Aevor.Contracts

/// The rules-package schema: mechanics are data, never code paths selected by
/// name (AV-008, AV-010, AV-016). A package revision is immutable once
/// published; a room pins exactly one.
type ResourceDefinition =
    { Id: string
      Label: string
      Minimum: int
      Maximum: int
      Starting: int }

/// A dice preset. A preset may name one degree table of its own package;
/// the table applies to rolls made with that preset and to no others
/// (AV-024, DF-AEVOR-2026-0015). Written to the package JSON only when set.
type DicePreset =
    { Id: string
      Label: string
      Expression: DiceExpression
      DegreeTable: string option }

type DeckEntry =
    { Card: CardDefinitionId
      Copies: int }

/// Whether the server deals a deck or the operator records a physical pile
/// (AV-134).
type DeckCustody =
    | DigitalCustody
    | PhysicalCustody

type DeckDefinition =
    { Id: string
      Label: string
      Kind: PileKind
      Custody: DeckCustody
      Entries: DeckEntry list }

/// When a configurable draw occurs (AV-107).
type DrawOccasion =
    | OpeningDeal
    | StartOfEncounter
    | StartOfExchange
    | EndOfExchange
    | PlayerRequested
    | GameMasterAward

type DrawQuantity =
    | Fixed of int
    | RefillTo of int

/// What happens when the pile runs short (AV-112).
type ShortagePolicy =
    | PartialFulfilment
    | AllOrNothing
    | RecycleDiscards

/// What happens when a draw would exceed the hand limit (AV-111).
type HandLimitPolicy =
    | DrawToCapacity
    | DeclineWholeDraw
    | DrawThenDiscard

/// Where the cards an offer does not keep go, in the order offered (AV-116).
type RemainderDestination =
    | BottomOfSource
    | TopOfSource
    | DiscardRemainder

/// Offer `Quantity` cards and let the recipient keep `Keep` (AV-116).
type OfferPolicy =
    { Keep: int
      Remainder: RemainderDestination }

/// When a draw allowance resets (AV-110).
type UseScope =
    | PerExchange
    | PerEncounter
    | PerSession

/// At most `Limit` awards of the rule per seat per scope. A draw that grants
/// nothing consumes an opportunity only when `CountZeroDraws` (AV-110).
type UsePolicy =
    { Limit: int
      Scope: UseScope
      CountZeroDraws: bool }

/// A bonus draw when its condition holds; bonuses apply in `Priority` order
/// and equal priorities are ambiguous (AV-117).
type BonusCondition =
    | HandAtMost of int
    | ResourceAtLeast of resource: string * amount: int

type DrawBonus =
    { Id: string
      Condition: BonusCondition
      Extra: int
      Priority: int }

type ResourceCost = { Resource: string; Amount: int }

/// How a deal to several recipients is ordered (AV-113). Recipients are
/// taken in ascending seat-id order, so ties are broken by the stable id.
type DealOrder =
    /// One card per recipient per round, in recipient order.
    | OneCardPerRound
    /// Complete each recipient's draw before the next.
    | CompleteEachHand

type DrawRule =
    { Id: string
      Occasion: DrawOccasion
      Source: string
      Quantity: DrawQuantity
      Mandatory: bool
      Shortage: ShortagePolicy
      HandLimit: HandLimitPolicy
      DealOrder: DealOrder
      Uses: UsePolicy option
      Offer: OfferPolicy option
      /// Bounded conditional bonuses, a draw cost and a replacement rule
      /// (AV-117).
      Bonuses: DrawBonus list
      Cost: ResourceCost option
      Replacement: string option
      Visibility: Audience }

/// Who may react, and how simultaneous intentions are ordered (AV-131,
/// AV-132). `None` priority means a recorded GM ruling decides.
type ReactionPolicy =
    { WhoMayReact: string
      Priority: string list option }

/// How participants take turns (AV-037). `Conversational` is the default:
/// nobody waits for a turn. `Initiative` is optional: in an encounter a game
/// master sets the order, and only the entity whose turn it is acts
/// (reactions and game masters excepted).
type TurnOrder =
    | Conversational
    | Initiative

/// The optional turn mechanics of a package (AV-037).
type TurnPolicy =
    { Order: TurnOrder
      /// How long a turn lasts. Once it has passed, a game master may end the
      /// turn without its narration; the turn is recorded as timed out.
      TimerSeconds: int option
      /// A narrative prompt each turn must answer before it ends.
      NarrativePrompt: string option }

[<RequireQualifiedAccess>]
module TurnPolicy =
    /// The default: conversational order, no timer, no prompt.
    let conversational =
        { Order = Conversational
          TimerSeconds = None
          NarrativePrompt = None }

/// What a seat that joins after the opening deal receives (AV-109).
type LateJoinPolicy =
    | DealOpeningOnJoin
    | NoOpeningDeal

/// What a reclaimed seat keeps (AV-109). Reclaiming defaults to retaining the
/// existing hand.
type ReclaimPolicy =
    | RetainHand
    | RedealOpening

type SeatPolicies =
    { LateJoin: LateJoinPolicy
      Reclaim: ReclaimPolicy
      /// What a seat is dealt when a character changes controller: keep the
      /// hand with the character or redeal (AV-109).
      ControllerChange: ReclaimPolicy }

/// Who may take a member out of a group. A game master always may. A package
/// that omits the policy keeps the established behaviour: players cannot leave
/// (DF-AEVOR-2026-0020, owner decision 11).
type GroupPolicy =
    { PlayersMayLeave: bool }

[<RequireQualifiedAccess>]
module GroupPolicy =
    /// The default for a package that omits the policy.
    let established = { PlayersMayLeave = false }

type PackageSettings =
    { Seats: SeatPolicies
      HandLimit: int option
      PublicHandCounts: bool
      PublicDiscardFaces: bool
      ReactionPolicy: ReactionPolicy
      /// Turn order, timer and prompt (AV-037).
      Turns: TurnPolicy
      /// Whether players may leave a group (AV-038, DF-AEVOR-2026-0020 item 11).
      Groups: GroupPolicy }

/// A capability a creature or character can have (AV-038, AV-039). It is
/// inactive while any condition in `SuppressedBy` is active on the entity or
/// on a group it belongs to; a compact reference lists only active ones.
type CapabilityDefinition =
    { Id: string
      Label: string
      Summary: string
      SuppressedBy: string list }

[<RequireQualifiedAccess>]
module Capability =
    /// Active unless one of the entity's active conditions suppresses it.
    let isActive (conditions: Set<string>) (capability: CapabilityDefinition) =
        capability.SuppressedBy |> List.forall (conditions.Contains >> not)

/// Occupation guidance for building a character (AV-147).
type Occupation =
    { Id: string
      Label: string
      Abilities: string list
      Allocations: (string * int) list
      Requires: string list
      Conflicts: string list
      StartingDeck: string option }

/// A named degree of success, defined by the package as data (AV-024). A
/// value reaches it when it is at least `AtLeast` and at most `AtMost`; a
/// missing bound is open. Degrees of one table must not overlap, so a value
/// reaches at most one.
type DegreeDefinition =
    { Id: string
      Label: string
      Summary: string
      AtLeast: int option
      AtMost: int option }

/// What a degree table measures (DF-AEVOR-2026-0015).
type DegreeBasis =
    /// The roll's own total: known the moment the roll is made.
    | RollTotal
    /// The total of the roll minus the total of the roll it is compared
    /// with: unknown until an opposed check names both rolls.
    | OpposedMargin
    /// The roll's total minus a fixed target the game master selects: known
    /// once a target is chosen (decision 15).
    | TargetMargin

/// A named table of degrees that dice presets reference (AV-024). A table
/// must have at least one degree; its degrees must not overlap or be
/// inverted. Written to the package JSON only when a package has tables.
type DegreeTable =
    { Id: string
      Label: string
      Basis: DegreeBasis
      Degrees: DegreeDefinition list }

/// Trades `Copies` of one card definition for `Copies` of another (AV-148).
type DeckSwap =
    { Out: CardDefinitionId
      In: CardDefinitionId
      Copies: int }

/// When an advancement's deck change takes effect (AV-148, DF-AEVOR-2026-0016).
/// `NextSession` (the default) leaves every copy where it is and applies the
/// change when the next session starts. `ApplyImmediately` is the package's
/// explicit in-session rule: the change applies now, as a recorded action
/// that names every copy moved.
type DeckChangeTiming =
    | NextSession
    | ApplyImmediately

/// What an advancement permits a character's deck to do, as data (AV-148). A
/// player chooses within it; the table refuses anything outside it. Additions,
/// removals and swaps name the most copies each may move. `RequiresCards` are
/// cards the deck must already hold, `RequiresAdvancements` earlier
/// advancements the character must have taken, and `MinSize`/`MaxSize` bound
/// the deck's copies after the change.
type DeckChangeRule =
    { Additions: DeckEntry list
      Removals: DeckEntry list
      Swaps: DeckSwap list
      RequiresCards: DeckEntry list
      RequiresAdvancements: string list
      MinSize: int option
      MaxSize: int option
      Timing: DeckChangeTiming }

/// What can make an advancement option available to a character (AV-148,
/// DF-AEVOR-2026-0016 v2). An occupation is one optional source among others:
/// experience and relationships are resource balances, training and
/// discoveries are abilities, items or earlier advancements, and a
/// supernatural consequence is an active condition. A character may take an
/// option when it holds any of the option's unlocks (or the option lists none).
type AdvancementUnlock =
    | OccupationUnlock of occupation: string
    | ResourceUnlock of resource: string * atLeast: int
    | AbilityUnlock of ability: string
    | AdvancementTakenUnlock of advancement: string
    | PossessionUnlock of CardDefinitionId
    | ConditionUnlock of condition: string

/// Whether a player's chosen advancement takes effect at once or waits for a
/// game master to approve or reject it (recorded either way).
type AdvancementApproval =
    | NoApproval
    | GameMasterApproval

/// Package-defined advancement, including new horizontal options (AV-148).
/// `Deck` is absent when the advancement cannot change a deck; a package
/// without it keeps its stored JSON byte for byte.
type Advancement =
    { Id: string
      Label: string
      Requires: string list
      Grants: string list
      ResourceChanges: (string * int) list
      Deck: DeckChangeRule option
      /// What makes the option available besides `Requires` (which must all
      /// hold). Empty: any character meeting `Requires` may take it.
      Unlocks: AdvancementUnlock list
      Approval: AdvancementApproval }

type PublicationPermission =
    | Permitted
    | Restricted
    | PermissionUnknown

/// Attribution and publication permission of imported text or art (AV-017).
type Attribution =
    { Subject: string
      Source: string
      Permission: PublicationPermission }

type RulesPackage =
    { Revision: PackageRevision
      Name: string
      /// Base package for house rules (AV-014).
      BasedOn: PackageRevision option
      Resources: ResourceDefinition list
      DicePresets: DicePreset list
      Cards: CardDefinition list
      /// Restrictions and condition names for cards held as items; a card
      /// without a rule is unrestricted (AV-042, DF-AEVOR-2026-0017).
      Items: ItemRule list
      /// What a campaign handoff does with injuries, each resource and
      /// outstanding consequences (AV-042, DF-AEVOR-2026-0017 v1.1.0). `None`
      /// carries only characters and possessions.
      Handoff: HandoffPolicy option
      Decks: DeckDefinition list
      DrawRules: DrawRule list
      Occupations: Occupation list
      Advancements: Advancement list
      /// Named degree tables that dice presets reference (AV-024). A roll
      /// carries a degree only when its preset names one of these; an empty
      /// list means no preset does (DF-AEVOR-2026-0015).
      DegreeTables: DegreeTable list
      Attributions: Attribution list
      /// The capabilities creatures may be given (AV-038).
      Capabilities: CapabilityDefinition list
      Settings: PackageSettings }

/// A validation problem names the field and the problem (AV-012).
type PackageProblemKind =
    | MissingReference
    | InvalidRange
    | DuplicateIdentifier
    | IncompatibleVersion
    | UnsupportedOperation

type PackageProblem =
    { Field: string
      Kind: PackageProblemKind
      Detail: string }
