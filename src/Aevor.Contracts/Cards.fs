namespace Aevor.Contracts

/// The kind of pile, which determines default ownership and visibility
/// (AV-025, AV-032).
type PileKind =
    | PersonalDeck of SeatId
    | SharedDeck
    | EncounterDeck
    | DiscardPile
    | NamedPile of string

/// Whether the server deals from a pile or a designated operator records what
/// happened at the physical table (AV-134, AV-135).
type Custody =
    | Digital
    | Physical of operator: SeatId

type Pile =
    { Id: PileId
      Kind: PileKind
      Custody: Custody
      /// Who may see the faces in this pile; the order of a digital draw pile
      /// is always ServerOnly (AV-026, AV-077).
      FaceAudience: Audience }

/// The zone a card copy occupies. Each copy is in exactly one zone at a time
/// (AV-027). These are the states of the Ordo `card-copy` model.
type Zone =
    | InPile of PileId
    | InHand of SeatId
    | InPlay
    | Offered of OfferId
    | RemovedFromPlay

/// A physical copy, distinct from its definition (AV-025, AV-017: art or
/// text replacement never changes the copy's identity).
type CardCopy =
    { Id: CardCopyId
      Definition: CardDefinitionId }

/// Card anatomy shared by rules, projection and the interface (AV-090).
type CardDefinition =
    { Id: CardDefinitionId
      Name: string
      CardType: string
      Effect: string
      Timing: string option
      Cost: string option
      Flavor: string option
      /// Replacement art or a text-only presentation never changes the
      /// card's identity (AV-017).
      Art: string option
      TextOnly: bool }

/// A card as a particular viewer may see it after projection: the face or an
/// indistinguishable back (AV-061, AV-091).
type CardView =
    | Face of CardCopyId * CardDefinitionId
    | Back of PileId

/// One pile and its copies in order, top first. `DecksPrepared` carries these
/// so the deck order is part of the durable event history and a fold rebuilds
/// it exactly (AV-026, AV-121). Always `ServerOnly`.
type PileSetup =
    { Pile: Pile
      Order: CardCopy list }
