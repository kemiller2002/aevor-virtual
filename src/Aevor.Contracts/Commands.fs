namespace Aevor.Contracts

/// A reaction a participant intends against an open outcome (AV-031,
/// AV-131, AV-132).
type ReactionIntent =
    | PlayCardReaction of CardCopyId
    | SpendResource of entity: EntityId * resource: string * amount: int
    | Pass

/// What a participant found hard at the table (AV-066): they did not
/// understand something, or something got in the way.
type FrictionKind =
    | Confusion
    | Friction
    /// A step that needed a rule looked up (AV-151).
    | RuleLookup
    /// A step the digital table performed that a game master would otherwise
    /// do by hand (AV-151).
    | AutomatedOperation
    /// A step that is cumbersome on paper, so digital timing can be read
    /// beside physical-table effort (AV-151).
    | CumbersomeOnPaper

/// The deck change a player chooses with an advancement (AV-148): copies to
/// add, copies to remove and swaps, each within what the advancement's
/// `DeckChangeRule` permits. All empty means no deck change.
type DeckChoice =
    { Add: DeckEntry list
      Remove: DeckEntry list
      Swap: DeckSwap list }

/// What a participant agrees to share for research (AV-068). An empty list is
/// a decline; gameplay never depends on it.
type ConsentScope =
    | ShareFlags
    | ShareDebrief
    | ShareTiming
    | ShareInExport

/// A passage of free text a participant wrote that a research export could
/// carry (DF-AEVOR-2026-0019 item 3). A reference names the passage, not one
/// version of it: the author can revise it, and each revision has its own
/// version hash.
type TextRef =
    | FlagExplanationText of FlagId
    | DebriefText of SeatId
    /// The subject a game master wrote when observing a decision: the id is
    /// the `DecisionObserved` event's.
    | ObservationText of EventId

/// What the designated reviewer decided about one version of a passage.
/// `RevisionRequested` asks the author for a revised version; nothing is ever
/// redacted automatically (DF-AEVOR-2026-0019 item 3).
type ReviewOutcome =
    | Approved
    | Omitted
    | RevisionRequested

/// The export an approval is bound to. An approval for one scope says nothing
/// about another.
type ReviewScope = ResearchExportText of ConsentScope

/// The designated reviewer's decision, bound to the exact version they read
/// (DF-AEVOR-2026-0019 item 3). `Version` is the lowercase SHA-256 hex of the
/// passage's UTF-8 text, so an edit gives a different version and the earlier
/// approval no longer applies. `Reviewer` is the identifier the host
/// configures and the consent statement names; it is never a seat.
type TextReview =
    { Text: TextRef
      Version: string
      Reviewer: string
      Scope: ReviewScope
      Outcome: ReviewOutcome
      At: System.DateTimeOffset }

/// How familiar a participant says they are with the game (AV-072). Optional
/// and self-described.
type Experience =
    | Newcomer
    | Familiar
    | Veteran

type ResearchConsent =
    { Scopes: ConsentScope list
      Experience: Experience option }

/// Where a passage of the rules, a card or a scenario comes from (AV-141).
type PassageKind =
    | RulePassage
    | CardPassage
    | ScenarioPassage

/// The exact text a game master was unsure about, kept with the revision it
/// came from so a later revision of the packet cannot change what was read
/// (AV-141).
type Passage =
    { Kind: PassageKind
      Reference: string
      Revision: PackageRevision
      Text: string }

/// The commands a client may submit for a room. They are intentions: the
/// session host authorizes them against the issuing seat and the rules decide
/// them; nothing here is trusted because a client sent it (AV-060).
/// Adding a case is a contract change (docs/OWNERSHIP.md).
type RoomCommand =
    // Room lifecycle (Ordo model `room`)
    /// `gameMaster` is the display name the creating GM chose for their seat;
    /// `None` keeps the default label "Game master" (AV-001, WI-0061).
    | CreateRoom of name: string * rules: PackageRevision * gameMaster: string option
    | StartSession
    | PauseSession
    | ResumeSession
    | EndSession
    /// The GM reopens an ended (archived) session; it returns paused, at a
    /// durable boundary, with every earlier event and value unchanged (AV-081).
    | ReopenSession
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
    /// Compares two stored rolls for an opposed check and records the margin
    /// and, when the first roll's preset names an opposed-margin degree table,
    /// the degree (AV-023, AV-024, DF-AEVOR-2026-0015). The issuer must be able
    /// to read both rolls.
    | ResolveOpposed of first: RollId * second: RollId
    /// Settles a roll against a fixed difficulty the game master selects,
    /// using the degree table its preset declares on the target margin; the
    /// outcome goes to the audience both the roll and `reveal` allow
    /// (decision 15, DF-AEVOR-2026-0015). Game masters only.
    | ResolveAgainstTarget of roll: RollId * target: int * reveal: Audience
    // Cards (Ordo model `card-copy`)
    | Shuffle of PileId
    | DrawCards of rule: string option * source: PileId * count: int
    | PlayCard of CardCopyId
    | DiscardCard of CardCopyId
    | RevealEncounterCard of PileId
    | KeepOffered of OfferId * keep: CardCopyId list
    /// A game master offers cards under a rule with an offer policy to a seat
    /// (AV-116). `award` is the unique award id (AV-115).
    | OfferCards of award: string * rule: string * recipient: SeatId
    /// The operator of a physical pile records an actual draw (AV-134).
    | RecordPhysicalDraw of pile: PileId * recipient: SeatId * card: CardCopyId
    /// The operator confirms the physical pile's remaining cards, top first,
    /// after a resume (AV-135).
    | ConfirmPhysicalPile of pile: PileId * remaining: CardCopyId list
    /// Launches a versioned scenario into the room, assigning its character
    /// slots to seats (AV-137).
    | LaunchScenario of ScenarioRef * assignments: (string * SeatId) list
    /// A game master reveals a portion of a handout to an audience (AV-142,
    /// AV-143).
    | RevealHandoutPortion of HandoutId * portion: string * Audience
    /// A recipient shares a portion they were given with a wider audience.
    | ShareHandoutPortion of HandoutId * portion: string * Audience
    /// A game master updates one part of the shared scene in one action
    /// (AV-144).
    | UpdateScene of SceneField * text: string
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
    // Turns (AV-037): only under a package with initiative order
    /// A game master sets an encounter's initiative order; the first turn
    /// starts.
    | SetTurnOrder of EncounterId * order: EntityId list
    /// The acting entity's controller, or a game master, ends the current
    /// turn; the next one starts. `narration` answers the package's prompt.
    | EndTurn of EncounterId * narration: string option
    // Creatures and groups (AV-038)
    /// A game master adds a nonplayer creature with package capabilities.
    | AddCreature of name: string * capabilities: string list
    /// A game master forms a group of entities that share the `pooled`
    /// resources and the group's conditions.
    | FormGroup of name: string * members: EntityId list * pooled: string list
    /// A game master shows the table one capability of a creature (AV-038).
    | RevealCapability of entity: EntityId * capability: string
    /// A game master ends a group (AV-038).
    | DisbandGroup of group: EntityId
    /// A game master takes a member out of a group (AV-038).
    | RemoveFromGroup of group: EntityId * removed: EntityId
    /// A game master shows selected seats one capability of a creature; the
    /// event is `CapabilityRevealed` with those seats and the game masters as
    /// its audience (DF-AEVOR-2026-0020, owner decision 10).
    | RevealCapabilityTo of entity: EntityId * capability: string * seats: Set<SeatId>
    /// A player takes their own character out of its group, when the pinned
    /// package permits it (DF-AEVOR-2026-0020, owner decision 11). A game
    /// master's removal stays `RemoveFromGroup`.
    | LeaveGroup of group: EntityId * entity: EntityId
    // Experiments and campaign (WI-0003, WI-0005)
    | RaiseChoice of ChoiceKind * text: string * subject: RollId option * decider: SeatId option
    | ResolveChoice of ChoiceId * ChoiceResolution
    | TransitionRules of PackageRevision
    | PlayCardFaceDown of CardCopyId
    | TurnCardUp of CardCopyId
    | RemoveCard of CardCopyId
    | RetrieveCard of CardCopyId * SeatId
    | TransferCard of CardCopyId * SeatId
    | MoveToPile of CardCopyId * PileId
    | SetCondition of EntityId * condition: string * active: bool * ConditionExpiry
    | RecordObjective of EncounterId * text: string * completed: bool
    | AddNotebookEntry of text: string * NotebookKind * links: HandoutId list
    | ShareNotebookEntry of EntryId * Audience
    | UpdateRecap of text: string
    | SetReminder of text: string
    | SaveCarryOver of EntityId list
    | BuildCharacter of name: string * occupation: string * owner: SeatId option
    | AdvanceCharacter of EntityId * advancement: string
    /// `AdvanceCharacter` with the player's chosen deck change (AV-148,
    /// DF-AEVOR-2026-0016). The character advancement and the deck change are
    /// validated and committed together, or refused together.
    | AdvanceCharacterWithDeck of EntityId * advancement: string * DeckChoice
    /// A game master decides a player's waiting advancement (AV-148,
    /// DF-AEVOR-2026-0016 v2). Approval applies it like the original command,
    /// checked again against the table as it is now.
    | ApproveAdvancement of AdvancementRequestId
    | RejectAdvancement of AdvancementRequestId * reason: string
    /// A game master advances a character past the package's eligibility and
    /// approval rules, with the reason recorded (AV-148).
    | OverrideAdvancement of EntityId * advancement: string * DeckChoice * reason: string
    /// A game master gives a character a possession or takes it away. A
    /// possession is a card definition of the pinned package (AV-042).
    | ChangePossession of EntityId * item: CardDefinitionId * held: bool
    // Item instances and handoff (DF-AEVOR-2026-0017)
    /// A game master brings `quantity` units of a card of the pinned package
    /// to a character, in an optional condition.
    | GrantPossession of EntityId * CardDefinitionId * quantity: int * condition: string option
    /// A player drops `quantity` units of an item their character holds into
    /// the current scene. The server authorizes it; a duplicate command id
    /// returns the original outcome.
    | DropPossession of ItemId * holder: EntityId * quantity: int
    /// A game master (or, where the package allows, the character's
    /// controller) takes units from the scene into a character's hands.
    | RecoverPossession of ItemId * quantity: int * toEntity: EntityId
    /// The holder's controller or a game master gives units to another
    /// character.
    | TransferPossession of ItemId * from: EntityId * toEntity: EntityId * quantity: int
    /// A game master confirms what the chosen characters carry into the next
    /// room of the campaign.
    | CommitHandoff of EntityId list
    /// Host only: a committed handoff is claimed by the room created for it.
    | ClaimHandoff of HandoffId * target: RoomId
    /// Host only: a new room starts from the committed handoff it names. The
    /// host reads the handoff from its source room; a client cannot send it.
    | InitializeFromHandoff of Handoff
    /// Host only: the new room applies the effects its handoff recorded.
    | ApplyHandoffEffects of HandoffEffects
    /// A game master rules on a carried item the room's package cannot hold.
    | RuleOnHeldPossession of ItemId * HeldRuling
    /// A game master hands a character to another seat (AV-109).
    | ChangeController of EntityId * SeatId
    // Playtest evidence (WI-0010)
    /// A participant flags confusion or friction in one action; the host links
    /// it to the current exchange and the pinned rules revision (AV-066).
    | FlagFriction of FrictionKind
    /// The flagging participant explains a flag later, optionally (AV-066).
    | ExplainFlag of FlagId * text: string
    /// A participant's optional debrief of the session (AV-067).
    | SubmitDebrief of text: string
    /// The author revises a passage of their own free text (an explanation or
    /// a debrief), for example after the reviewer asked for a revised version.
    /// The revision is a new version; an earlier approval does not carry over
    /// (DF-AEVOR-2026-0019 item 3).
    | ReviseText of TextRef * text: string
    /// The designated reviewer records a decision about one version of an
    /// author's text. Host only: the reviewer is not a seat, and no seat's
    /// credential can issue it (DF-AEVOR-2026-0019 item 3).
    | ReviewText of TextReview
    // Experiments (WI-0011)
    /// A participant records, changes or withdraws research consent and its
    /// scope; an empty scope is a decline (AV-068).
    | RecordConsent of ResearchConsent
    /// A game master flags a passage as uncertain, records the interpretation
    /// used and keeps playing; the interpretation becomes a ruling (AV-141).
    | FlagUncertainty of Passage * interpretation: string
    /// A game master declares this room a blind playtest of the named
    /// customer-facing packet version (AV-140).
    | DeclareBlindPlaytest of packet: string
    /// Someone from the author side helped; the run is then an assisted run
    /// (AV-140).
    | RecordAuthorAssistance of note: string
    /// A game master records how long a decision was observed to take, or that
    /// it was not observed (AV-071).
    | ObserveDecision of subject: string * seconds: int option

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
