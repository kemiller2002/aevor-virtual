namespace Aevor.Contracts

/// A reaction a participant intends against an open outcome (AV-031,
/// AV-131, AV-132).
type ReactionIntent =
    | PlayCardReaction of CardCopyId
    | SpendResource of entity: EntityId * resource: string * amount: int
    | Pass

/// The commands a client may submit for a room. They are intentions: the
/// session host authorizes them against the issuing seat and the rules decide
/// them; nothing here is trusted because a client sent it (AV-060).
/// Adding a case is a contract change (docs/OWNERSHIP.md).
type RoomCommand =
    // Room lifecycle (Ordo model `room`)
    | CreateRoom of name: string * rules: PackageRevision
    | StartSession
    | PauseSession
    | ResumeSession
    | EndSession
    | RequestBreak
    // Seats and admission (Ordo model `seat`)
    | ClaimSeat of displayName: string
    | CloseAdmission
    | ReopenAdmission
    | RemoveSeat of SeatId
    | RecoverSeat of SeatId
    | GrantRole of SeatId * Role
    | RevokeRole of SeatId * Role
    // Dice
    | RollDice of RollRequest
    | RevealRoll of RollId * Audience
    /// A new roll linked to the roll it replaces; both stay visible (AV-022).
    | Reroll of original: RollId * RollRequest
    // Cards (Ordo model `card-copy`)
    | Shuffle of PileId
    | DrawCards of rule: string option * source: PileId * count: int
    | PlayCard of CardCopyId
    | DiscardCard of CardCopyId
    | RevealEncounterCard of PileId
    | KeepOffered of OfferId * keep: CardCopyId list
    /// A game master triggers every draw rule of an occasion (opening deal,
    /// start of encounter, ...). `occurrence` names this occurrence so a
    /// repeated trigger awards nothing twice (AV-107, AV-115).
    | TriggerDraws of occasion: DrawOccasion * occurrence: string
    /// A game master awards cards under a rule to one seat (AV-107). `award`
    /// is the unique award id (AV-115).
    | AwardCards of award: string * rule: string * recipient: SeatId * count: int
    // Reactions (Ordo model `reaction-window`)
    | OpenReactionWindow of subject: RollId
    | SubmitReaction of ReactionWindowId * ReactionIntent
    | CloseReactionWindow of ReactionWindowId * ruling: RulingId option
    | ReopenReactionWindow of ReactionWindowId * ruling: RulingId
    | ResolveReactionWindow of ReactionWindowId
    // Encounters and adjudication
    | StartEncounter of name: string
    | AdvanceExchange of EncounterId
    | EndEncounter of EncounterId * outcome: string
    | AddCharacter of name: string * owner: SeatId option
    | AdjustResource of entity: EntityId * resource: string * delta: int
    | RecordRuling of text: string
    | CorrectEvent of EventId * explanation: string

/// What a client sends. `CommandId` is generated on the device before the
/// first attempt and reused on every retry, so the host can return the
/// original outcome instead of acting twice (AV-019, AV-046, AV-115, AV-126).
type CommandEnvelope =
    { CommandId: CommandId
      Room: RoomId
      Issuer: SeatId
      CredentialGeneration: int
      /// The last sequence the client had applied when it decided. Used to
      /// explain stale conflicting updates (AV-047); distinct objects still
      /// both succeed.
      BasedOn: Sequence
      Command: RoomCommand }
