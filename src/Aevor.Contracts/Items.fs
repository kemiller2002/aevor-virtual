namespace Aevor.Contracts

/// Identity of one item: a stack that keeps its identity as units are dropped,
/// recovered or transferred (DF-AEVOR-2026-0017). Minted by the decider.
type ItemId = ItemId of string

/// The campaign a room belongs to: the id of the room that started it
/// (DF-AEVOR-2026-0013: a campaign is a room and the rooms that continue it).
type CampaignId = CampaignId of string

/// A committed handoff: what one room hands to the next room of its campaign.
type HandoffId = HandoffId of string

/// A restriction a rules package puts on an item definition. Data on the
/// definition, never a code path chosen by name (AV-008, AV-042).
type ItemRestriction =
    /// The holder may not drop it into the scene.
    | Undroppable
    /// The holder may not give it to another character.
    | Untransferable
    /// Only a game master may put a dropped unit back into a character's hands.
    | RecoverByGameMasterOnly

/// What a package says about one of its cards when it is held as an item.
/// A card without a rule has no restriction and a free-text condition.
type ItemRule =
    { Card: CardDefinitionId
      Restrictions: ItemRestriction list
      /// The conditions the package names (for example "worn"). Empty means
      /// the condition is free text.
      Conditions: string list }

/// Where units of an item are. Every unit is in exactly one place, so the
/// units of an item across holders always add up to what was issued.
type ItemHolder =
    | HeldBy of EntityId
    /// Dropped into the room's current scene.
    | InScene
    /// Removed from play by a game master or a ruling; kept on record.
    | Retired
    /// A carried unit whose definition the room's package lacks, held for a
    /// recorded game master ruling; `former` is the character that carried it.
    | AwaitingRuling of former: EntityId

/// Who may see an item held by a character: its owner and the game masters
/// (today's rule), or the game masters alone (an item of an unowned character,
/// kept private when it is carried on).
type ItemVisibility =
    | OwnerAndGameMasters
    | GameMastersOnly

/// An item's stable facts: identity, definition, quantity and condition.
/// `Quantity` is the units the event concerns, not the stack's total.
type ItemFact =
    { Item: ItemId
      Definition: CardDefinitionId
      Quantity: int
      Condition: string option }

type ItemOrigin =
    | GrantedInRoom
    | CarriedFrom of HandoffId

/// One recorded movement of units; the item's history is its list of these.
type ItemMove =
    { At: Sequence
      Kind: string
      Quantity: int
      From: ItemHolder option
      To: ItemHolder option
      By: SeatId option }

/// An item with its units by holder and its history (DF-AEVOR-2026-0017).
type ItemRecord =
    { Id: ItemId
      Definition: CardDefinitionId
      Condition: string option
      Visibility: ItemVisibility
      Origin: ItemOrigin
      /// Units ever brought into the room's ledger.
      Issued: int
      /// Units by holder; a holder with none is absent.
      Holdings: Map<ItemHolder, int>
      History: ItemMove list }

/// One item as a handoff records it.
type HandoffItem =
    { Fact: ItemFact
      Visibility: ItemVisibility }

/// A continuing character as a handoff records it: the same `EntityId` in the
/// next room, its name, its owner at the time and what it carries.
type HandoffCharacter =
    { Character: EntityId
      Name: string
      Owner: SeatId option
      OwnerName: string option
      Items: HandoffItem list }

/// What a game master confirmed in room `Source` for the next room of the
/// campaign (AV-042).
type Handoff =
    { Id: HandoffId
      Campaign: CampaignId
      Source: RoomId
      Rules: PackageRevision
      Characters: HandoffCharacter list }

/// A carried item the next room's package cannot hold: reported and kept for
/// a recorded ruling, never silently lost.
type WithheldItem =
    { Character: EntityId
      Item: HandoffItem
      Reason: string }

/// What initializing a room from a handoff recorded: the items placed with
/// their characters, and the items withheld for a ruling.
type HandoffInitialization =
    { Handoff: HandoffId
      Campaign: CampaignId
      Source: RoomId
      Characters: HandoffCharacter list
      Withheld: WithheldItem list }

/// A game master's ruling on a withheld item.
type HeldRuling =
    /// Out of play, with the reason.
    | RetireHeldItem of reason: string
    /// Becomes this card of the room's package and returns to its character.
    | SubstituteHeldItem of CardDefinitionId * reason: string

/// A committed handoff as a room holds it, with the room that consumed it.
type CommittedHandoff =
    { Handoff: Handoff
      ClaimedBy: RoomId option }
