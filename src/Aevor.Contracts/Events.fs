namespace Aevor.Contracts

open System

/// Where a flag was raised: the encounter and exchange in progress, if any
/// (AV-066).
type FlagPlace =
    { Encounter: EncounterId option
      Exchange: ExchangeId option }

/// A copy created into a character owner's draw pile by a deck change.
type DeckCopyCreated = { Copy: CardCopy; Pile: PileId }

/// A copy retired from a character owner's deck by a deck change, and the
/// zone it left. A retired copy stays in the room's history and never returns
/// to play.
type DeckCopyRetired = { Copy: CardCopy; From: Zone }

/// Durable, append-only facts about a room (AV-043, AV-121). An event is
/// never edited or deleted; a correction is a new linked event (AV-050).
/// Adding a case is a contract change; changing a case's meaning requires a
/// new case plus an upcaster (AV-080).
type RoomEvent =
    | RoomCreated of name: string * rules: PackageRevision * creator: SeatId
    | SessionStarted
    | SessionPaused of lastSaved: DateTimeOffset
    | SessionResumed
    | SessionEnded
    | SessionReopened
    | BreakRequested
    | SeatClaimed of SeatId * displayName: string
    | AdmissionClosed
    | AdmissionReopened
    | SeatRemoved of SeatId
    | SeatRecovered of SeatId * credentialGeneration: int
    | RoleGranted of SeatId * Role
    | RoleRevoked of SeatId * Role
    | DiceRolled of DiceResult
    | RollRevealed of RollId * Audience
    /// The comparison of two rolls for an opposed check, with the degree it
    /// reached, copied from the first roll's own table (AV-023, AV-024,
    /// DF-AEVOR-2026-0015). Delivered to the audience both rolls share.
    | OpposedResolved of OpposedResult
    /// A roll settled against a fixed difficulty, with the degree it reached
    /// (decision 15). Delivered to the audience the roll and the game
    /// master's reveal choice share.
    | TargetResolved of TargetResult
    | PileShuffled of PileId
    /// The piles of the pinned package with their copies in order, created
    /// when the session starts. `ServerOnly` (AV-025, AV-026).
    | DecksPrepared of PileSetup list
    /// The exact draw order of a pile after a shuffle or a recycle, top first.
    /// `ServerOnly`: the order never reaches a client (AV-026, AV-077).
    | PileOrderSet of PileId * CardCopyId list
    /// One award of a draw rule to one seat, recorded once under its unique
    /// award id so retries and repeated triggers cannot duplicate it (AV-114,
    /// AV-115). The audience follows the package's hand-count visibility.
    | DrawRecorded of award: string * seat: SeatId * rule: string * requested: int * granted: int
    | CardMoved of CardCopy * from: Zone * toZone: Zone
    | DrawShort of seat: SeatId * requested: int * granted: int * reason: string
    | EncounterCardRevealed of CardCopy * PileId
    /// Cards reserved for a recipient to choose from (AV-116). The offered
    /// copies are `Offered` and stay reserved, with their order, until the
    /// offer is resolved, across pause and reconnect.
    | OfferMade of OfferId * SeatId * keep: int * offered: CardCopyId list * remainder: RemainderDestination * source: PileId
    | OfferResolved of OfferId * kept: CardCopyId list
    /// A save or pause marks a physical pile's order unknown (AV-135).
    | PhysicalOrderUnknown of PileId
    | PhysicalPileConfirmed of PileId * remaining: CardCopyId list
    | ScenarioLaunched of ScenarioRef * gmNotes: string
    /// A handout's full content for game masters: the event is delivered to
    /// `GameMasters` only (since PR #38) so a GM can reveal from it; players
    /// receive only revealed portions, through `HandoutRevealed` (AV-142).
    | HandoutPrepared of Handout
    | HandoutRevealed of HandoutId * HandoutPortion * Audience
    | SceneChanged of SceneField * text: string
    | ReactionWindowOpened of ReactionWindowId * subject: RollId
    | ReactionSubmitted of ReactionWindowId * SeatId * ReactionIntent
    | ReactionWindowClosed of ReactionWindowId * RulingId option
    | ReactionWindowReopened of ReactionWindowId * RulingId
    | ReactionWindowResolved of ReactionWindowId
    | EncounterStarted of EncounterId * name: string
    | ExchangeAdvanced of EncounterId * ExchangeId
    | EncounterEnded of EncounterId * outcome: string
    | CharacterAdded of EntityId * name: string * owner: SeatId option
    | ResourceAdjusted of EntityId * resource: string * before: int * after: int
    | RulingRecorded of RulingId * text: string
    | ChoiceRaised of ChoiceId * ChoiceKind * text: string * subject: RollId option * decider: SeatId option * raisedBy: SeatId
    | ChoiceResolved of ChoiceId * ChoiceResolution * decidedBy: SeatId
    | RulesTransitioned of before: PackageRevision * after: PackageRevision
    | CardFaceChanged of CardCopyId * faceDown: bool
    | ConditionChanged of EntityId * condition: string * active: bool * ConditionExpiry
    | ObjectiveRecorded of EncounterId * text: string * completed: bool
    | NotebookEntryAdded of EntryId * author: SeatId * text: string * NotebookKind * links: HandoutId list
    /// Carries the entry so a newly admitted viewer receives it (AV-145).
    | NotebookEntryShared of EntryId * author: SeatId * text: string * NotebookKind * links: HandoutId list * Audience
    | RecapUpdated of text: string
    | ReminderSet of SeatId * text: string
    | CarryOverSaved of CarryOver
    /// The launched scenario's prepared encounter names, for the game master
    /// (AV-137).
    | ScenarioEncountersPrepared of string list
    | ControllerChanged of EntityId * before: SeatId option * after: SeatId
    | CharacterBuilt of EntityId * occupation: string * abilities: string list
    | CharacterAdvanced of EntityId * advancement: string * grants: string list * before: (string * int) list * after: (string * int) list * PackageRevision
    /// The character's deck list, every card definition with its copies as
    /// the character's owner holds them, before and after an advancement,
    /// with the session the change takes effect in (the next one by default,
    /// the current one under an explicit in-session rule) and the rules
    /// revision (AV-148, DF-AEVOR-2026-0016). A pending change counts in
    /// `after` and in a later advancement's `before`.
    /// Owner and game masters (composition only, never order or zone).
    | DeckListSnapshotted of EntityId * advancement: string * session: int * before: DeckEntry list * after: DeckEntry list * PackageRevision
    /// A deck change an advancement chose, waiting for `effective`, the
    /// session it takes effect in: the copies to add and to remove by card
    /// definition (a swap is both). No copy moves yet: the hand, draw pile and
    /// offers are untouched until then (AV-148, DF-AEVOR-2026-0016). Owner and
    /// game masters.
    | DeckChangeScheduled of EntityId * advancement: string * effective: int * additions: DeckEntry list * removals: DeckEntry list * PackageRevision
    /// A deck change taking effect, in `session`: every copy created and every
    /// copy retired with the zone it left, and the removals that could not be
    /// met yet (their copies were in a hand, in play or in an offer), which
    /// stay pending. `timing` says whether this is the scheduled start of a
    /// session or the package's explicit in-session rule (AV-148). Owner and
    /// game masters.
    | DeckChangeApplied of EntityId * advancement: string * session: int * timing: DeckChangeTiming * created: DeckCopyCreated list * retired: DeckCopyRetired list * outstanding: DeckEntry list * PackageRevision
    /// A player chose an advancement the package makes wait for a game master
    /// (AV-148, DF-AEVOR-2026-0016 v2). Nothing about the character changes
    /// yet. Owner and game masters.
    | AdvancementRequested of AdvancementRequestId * EntityId * advancement: string * DeckChoice * requestedBy: SeatId
    /// A game master's decision on a waiting advancement, with the reason on
    /// a rejection. Owner and game masters.
    | AdvancementDecided of AdvancementRequestId * approved: bool * reason: string option * decidedBy: SeatId
    /// A game master advanced a character past the package's eligibility or
    /// approval rules: the reason and what was unmet (AV-148). Owner and
    /// game masters.
    | AdvancementOverridden of EntityId * advancement: string * reason: string * unmet: string list * decidedBy: SeatId
    /// A character gains or loses a possession (AV-042). Owner and game
    /// masters.
    | PossessionChanged of EntityId * item: CardDefinitionId * held: bool
    // Item instances (DF-AEVOR-2026-0017). A held item is visible to its
    // owner and the game masters; every unit is in exactly one place.
    /// New units of an item brought to a character (a stack keeps its id).
    /// Owner and game masters.
    | PossessionGranted of ItemFact * holder: EntityId
    /// Units a character dropped into the current scene (`scene` is the
    /// location text then). The fact carries the definition and condition so
    /// everyone who sees the scene can name what lies there. Table.
    | PossessionDropped of ItemFact * from: EntityId * by: SeatId * scene: string option
    /// Units picked up from the scene into a character's hands. Table.
    | PossessionRecovered of ItemFact * toEntity: EntityId * by: SeatId
    /// Units given from one character to another. The two owners and the
    /// game masters.
    | PossessionTransferred of ItemFact * from: EntityId * toEntity: EntityId * by: SeatId
    /// A game master's recorded ruling on a carried item the room's package
    /// cannot hold. Game masters.
    | HeldPossessionRuled of ItemId * HeldRuling * RulingId
    /// The items a character holds, disclosed to a seat that newly controls
    /// it. Replaces nothing: it only lets that seat's view catch up.
    | PossessionsDisclosed of EntityId * ItemFact list
    /// What the package's handoff policy did to the confirmed characters'
    /// injuries, resources and outstanding consequences, recorded with the
    /// handoff it belongs to. Game masters.
    | HandoffEffectsRecorded of HandoffEffects
    /// The next room applied those effects once: injuries as lasting
    /// conditions under their carried identity, resource values, consequences
    /// under their scope. Game masters.
    | HandoffEffectsApplied of HandoffEffects
    /// A game master confirmed what the next room of the campaign starts
    /// with. Game masters.
    | HandoffCommitted of Handoff
    /// A committed handoff was claimed by one target room, once; a second
    /// target is refused. Game masters.
    | HandoffClaimed of HandoffId * target: RoomId
    /// This room started from a committed handoff of its campaign, once.
    /// Game masters.
    | RoomInitializedFromHandoff of HandoffInitialization
    | EventCorrected of EventId * explanation: string * alreadyDisclosed: bool
    /// A participant's flag, linked to the exchange and the rules revision in
    /// force when it was raised. Visible to the flagging seat and game masters
    /// (AV-066).
    | FrictionFlagged of FlagId * FrictionKind * seat: SeatId * FlagPlace * rules: PackageRevision
    | FlagExplained of FlagId * seat: SeatId * text: string
    /// An optional debrief by one participant, for them and game masters
    /// (AV-067).
    | DebriefSubmitted of seat: SeatId * text: string
    /// An author revised a passage of their own free text; the revision is a
    /// new version and replaces the text everywhere the room reads it
    /// (DF-AEVOR-2026-0019 item 3). Seat and game masters.
    | TextRevised of TextRef * seat: SeatId * text: string
    /// The designated reviewer's decision about one version of an author's
    /// text, bound to that version, the reviewer, the time and the export
    /// scope (DF-AEVOR-2026-0019 item 3). The author and game masters.
    | TextReviewed of TextReview
    /// A seat's research consent as of now; the latest one per seat counts
    /// (AV-068). Visible to the seat and game masters.
    | ConsentRecorded of SeatId * ResearchConsent
    /// The sequence the flagging participant had applied when raising `FlagId`:
    /// the table action the flag is linked to (AV-151). Seat and game masters.
    | FlagLinked of FlagId * basedOn: Sequence
    /// A game master's uncertainty about a passage and the ruling that records
    /// the interpretation used (AV-141). Game masters only.
    | UncertaintyFlagged of FlagId * seat: SeatId * Passage * RulingId * FlagPlace
    /// The room is a blind playtest of the packet version (AV-140). Game masters.
    | BlindPlaytestDeclared of packet: string
    /// Author assistance during a blind playtest (AV-140). Game masters.
    | AuthorAssisted of SeatId * note: string
    /// An observed decision duration; `None` means not observed (AV-071).
    /// Game masters.
    | DecisionObserved of SeatId * subject: string * seconds: int option
    /// The display name the creating game master chose, recorded right after
    /// `RoomCreated` when `CreateRoom` carries one (AV-001, WI-0061). Without
    /// it the creator's seat keeps the default label "Game master". Table
    /// audience, like every other seat name.
    | GameMasterNamed of seat: SeatId * displayName: string
    /// An encounter's initiative order (AV-037). Table audience.
    | TurnOrderSet of EncounterId * order: EntityId list
    /// A turn begins, with its deadline when the package times turns and the
    /// prompt it must answer when the package has one (AV-037). Table.
    | TurnStarted of EncounterId * EntityId * deadline: DateTimeOffset option * prompt: string option
    /// A turn ends with its narration, if any; `timedOut` when a game master
    /// ended it after its deadline (AV-037). Table.
    | TurnEnded of EncounterId * EntityId * narration: string option * timedOut: bool
    /// A nonplayer creature and its capabilities, resolved from the pinned
    /// package so a client can show the compact reference without it
    /// (AV-038). Table, like `CharacterAdded`.
    | CreatureAdded of EntityId * name: string * capabilities: CapabilityDefinition list
    /// A group entity whose members share the `pooled` resources and the
    /// group's conditions (AV-038). Table.
    | GroupFormed of group: EntityId * name: string * members: EntityId list * pooled: string list
    /// A nonplayer creature joins the table by name only (AV-038). Table. A
    /// creature's capabilities are the game master's knowledge until shown:
    /// they follow in `CreatureCapabilitiesSet` (game masters) and reach the
    /// table one at a time in `CapabilityRevealed`. Decided by
    /// DF-AEVOR-2026-0020; `CreatureAdded` keeps its earlier meaning and is
    /// only read, never produced, for new creatures.
    | CreatureIntroduced of EntityId * name: string
    /// The package capabilities a game master gave a creature (AV-038,
    /// AV-039). Game masters only: eligibility is decided on the server from
    /// them, and a player's client never receives them until revealed.
    | CreatureCapabilitiesSet of EntityId * capabilities: CapabilityDefinition list
    /// A game master shows the table one of a creature's capabilities, because
    /// the table has observed it (AV-038). Table. Nothing is un-disclosed
    /// (AV-050).
    | CapabilityRevealed of EntityId * CapabilityDefinition
    /// A game master ends a group; its members keep their own balances and
    /// conditions, and the pooled balance and group conditions end with it
    /// (AV-038). Table.
    | GroupDisbanded of group: EntityId
    /// A game master takes one member out of a group (AV-038). Table.
    | GroupMemberRemoved of group: EntityId * removed: EntityId

/// The stored and delivered form of an event. `Audience` is decided by the
/// rules when the event is produced and enforced by the session host on every
/// read path (AV-060, AV-061).
type EventEnvelope =
    { Room: RoomId
      Sequence: Sequence
      EventId: EventId
      CausedBy: CommandId
      Issuer: SeatId
      RecordedAt: DateTimeOffset
      Audience: Audience
      Event: RoomEvent }
