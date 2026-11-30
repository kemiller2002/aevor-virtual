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

type DicePreset =
    { Id: string
      Label: string
      Expression: DiceExpression }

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
      Visibility: Audience }

/// Who may react, and how simultaneous intentions are ordered (AV-131,
/// AV-132). `None` priority means a recorded GM ruling decides.
type ReactionPolicy =
    { WhoMayReact: string
      Priority: string list option }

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
      Reclaim: ReclaimPolicy }

type PackageSettings =
    { Seats: SeatPolicies
      HandLimit: int option
      PublicHandCounts: bool
      PublicDiscardFaces: bool
      ReactionPolicy: ReactionPolicy }

type RulesPackage =
    { Revision: PackageRevision
      Name: string
      /// Base package for house rules (AV-014).
      BasedOn: PackageRevision option
      Resources: ResourceDefinition list
      DicePresets: DicePreset list
      Cards: CardDefinition list
      Decks: DeckDefinition list
      DrawRules: DrawRule list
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
