namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// The pure decide/evolve pair the session host runs (docs/architecture/
/// command-event-model.md). The foundation implements the room and seat
/// lifecycle and dice; EQ-086 implements the rest and keeps the signatures.
[<RequireQualifiedAccess>]
module Decider =
    let private room (state: TableState) (issuer: SeatId) (command: RoomLifecycle.Command) (event: RoomEvent) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> RoomLifecycle.transition state.State command)
        |> Result.map (fun _ -> [ { Audience = Table; Event = event } ])

    /// The shared piles of the pinned package, created when the session
    /// starts and shuffled once (AV-025, AV-026). Personal piles are created
    /// for each seat when it is first dealt to. A room whose package this
    /// build does not have starts without piles.
    let private prepareShared (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) =
        match Guards.package catalog state with
        | Error _ -> []
        | Ok package ->
            let setups =
                package.Decks
                |> List.filter (fun d -> not (Decks.isPersonal d))
                |> List.collect (fun d -> Decks.build context.Random package.Settings issuer d None)

            if setups.IsEmpty then [] else DrawDecisions.prepared setups

    /// Decides a command against the pinned package from `catalog`. The
    /// session host passes the packages it has stored; `decide` uses the
    /// ones shipped in this build.
    let private decideCommand
        (catalog: DrawDecisions.Catalog)
        (scenarios: ScenarioDecisions.Catalog)
        (context: DecisionContext)
        (state: TableState)
        (envelope: CommandEnvelope)
        : Result<Decided list, Refusal> =
        match envelope.Command with
        | CreateRoom(_, _, Some gameMaster) when state.Room.IsNone && System.String.IsNullOrWhiteSpace gameMaster ->
            Error(Guards.invalid "Choose a display name, or leave it out to be shown as Game master.")
        | CreateRoom(name, rules, gameMaster) when state.Room.IsNone ->
            // The creator's chosen name, a Table fact like every seat name (WI-0061).
            Ok(
                { Audience = Table; Event = RoomCreated(name, rules, envelope.Issuer) }
                :: (gameMaster |> Option.map (fun n -> { Audience = Table; Event = GameMasterNamed(envelope.Issuer, n.Trim()) }) |> Option.toList)
            )
        | CreateRoom _ -> Error(Refusal.illegal "Creating a room" "it already exists")
        | StartSession ->
            room state envelope.Issuer RoomLifecycle.Start SessionStarted
            |> Result.map (fun started ->
                started
                @ prepareShared catalog context state envelope.Issuer
                @ DeckDecisions.applyDue catalog context state envelope.Issuer (max 1 state.Sessions))
        | PauseSession ->
            room state envelope.Issuer RoomLifecycle.Pause (SessionPaused context.Now)
            |> Result.map (fun paused -> paused @ PhysicalDecisions.markUnknown state)
        | ResumeSession -> room state envelope.Issuer RoomLifecycle.Resume SessionResumed
        | EndSession -> room state envelope.Issuer RoomLifecycle.End SessionEnded
        | ReopenSession ->
            room state envelope.Issuer RoomLifecycle.Reopen SessionReopened
            |> Result.map (fun reopened -> reopened @ DeckDecisions.applyDue catalog context state envelope.Issuer (state.Sessions + 1))
        | RequestBreak ->
            // Requester identity stays out of shared views (AV-136): the
            // event names no seat and its envelope issuer is projected away.
            RoomLifecycle.transition state.State RoomLifecycle.Break
            |> Result.map (fun _ -> { Audience = Table; Event = BreakRequested } :: PhysicalDecisions.markUnknown state)
        | ClaimSeat name ->
            SeatDecisions.claim state envelope.Issuer name
            |> Result.map (fun claimed ->
                claimed
                @ SeatPolicyDecisions.afterClaim catalog context (Evolve.speculate envelope.Issuer state claimed) envelope.Issuer)
        | CloseAdmission -> SeatDecisions.closeAdmission state envelope.Issuer
        | ReopenAdmission -> SeatDecisions.reopenAdmission state envelope.Issuer
        | RemoveSeat seat -> SeatDecisions.remove state envelope.Issuer seat
        | RecoverSeat seat ->
            SeatDecisions.recover state envelope.Issuer seat
            |> Result.map (fun recovered ->
                let after = Evolve.speculate envelope.Issuer state recovered
                recovered @ SeatPolicyDecisions.afterRecover catalog context after seat after.Seats[seat].CredentialGeneration)
        | GrantRole(seat, role) -> SeatDecisions.grant state envelope.Issuer seat role
        | RevokeRole(seat, role) -> SeatDecisions.revoke state envelope.Issuer seat role
        | RollDice request -> DiceDecisions.roll catalog context state envelope.Issuer request
        // Settling a roll against a target arrives with its feature PR (decision 15).
        | ResolveAgainstTarget _ -> Error(Guards.invalid "Settling a roll against a target is not available in this build.")
        | ResolveOpposed(first, second) -> DiceDecisions.resolveOpposed catalog state envelope.Issuer first second
        | Reroll(original, request) -> DiceDecisions.reroll catalog context state envelope.Issuer original request
        | RevealRoll(roll, audience) -> DiceDecisions.reveal state envelope.Issuer roll audience
        | Shuffle pile -> CardDecisions.shuffle context state envelope.Issuer pile
        | DrawCards(rule, source, count) ->
            DrawDecisions.request catalog context state envelope.Issuer envelope.CommandId rule source count
        | PlayCard card -> CardDecisions.play state envelope.Issuer card
        | DiscardCard card -> CardDecisions.discard state envelope.Issuer card
        | RevealEncounterCard pile -> CardDecisions.revealEncounter state envelope.Issuer pile
        | TriggerDraws(occasion, occurrence) -> DrawDecisions.trigger catalog context state envelope.Issuer occasion occurrence
        | AwardCards(award, rule, recipient, count) ->
            DrawDecisions.awardTo catalog context state envelope.Issuer award rule recipient count
        | AddCharacter(name, owner) -> CharacterDecisions.add context state envelope.Issuer name owner
        | AdjustResource(entity, resource, delta) -> CharacterDecisions.adjust catalog state envelope.Issuer entity resource delta
        | RecordRuling text -> CharacterDecisions.ruling context state envelope.Issuer text
        | CorrectEvent(target, explanation) -> CharacterDecisions.correct state envelope.Issuer target explanation
        | StartEncounter name -> EncounterDecisions.start catalog context state envelope.Issuer name
        | AdvanceExchange id -> EncounterDecisions.advance catalog context state envelope.Issuer id
        | EndEncounter(id, outcome) -> EncounterDecisions.finish state envelope.Issuer id outcome
        | OpenReactionWindow subject -> ReactionDecisions.open' context state envelope.Issuer subject
        | SubmitReaction(id, intent) -> ReactionDecisions.submit catalog state envelope.Issuer id intent
        | CloseReactionWindow(id, ruling) -> ReactionDecisions.close state envelope.Issuer id ruling
        | ReopenReactionWindow(id, ruling) -> ReactionDecisions.reopen state envelope.Issuer id ruling
        | ResolveReactionWindow id -> ReactionDecisions.resolve catalog state envelope.Issuer id
        | KeepOffered(offer, kept) -> OfferDecisions.keep catalog state envelope.Issuer offer kept
        | OfferCards(award, rule, recipient) -> OfferDecisions.make catalog context state envelope.Issuer award rule recipient
        | RecordPhysicalDraw(pile, recipient, card) -> PhysicalDecisions.draw state envelope.Issuer pile recipient card
        | ConfirmPhysicalPile(pile, remaining) -> PhysicalDecisions.confirm state envelope.Issuer pile remaining
        | LaunchScenario(reference, assignments) ->
            ScenarioDecisions.launch catalog scenarios context state envelope.Issuer reference assignments
        | RevealHandoutPortion(id, portion, audience) -> ScenarioDecisions.reveal state envelope.Issuer id portion audience
        | ShareHandoutPortion(id, portion, audience) -> ScenarioDecisions.share state envelope.Issuer id portion audience
        | UpdateScene(field, text) -> ScenarioDecisions.updateScene state envelope.Issuer field text
        | RaiseChoice(kind, text, subject, decider) -> ChoiceDecisions.raise context state envelope.Issuer kind text subject decider
        | ResolveChoice(id, resolution) -> ChoiceDecisions.resolve state envelope.Issuer id resolution
        | TransitionRules revision -> RulesTransition.transition catalog state envelope.Issuer revision
        | PlayCardFaceDown card -> CardMoveDecisions.playFaceDown state envelope.Issuer card
        | TurnCardUp card -> CardMoveDecisions.turnUp state envelope.Issuer card
        | RemoveCard card -> CardMoveDecisions.remove state envelope.Issuer card
        | RetrieveCard(card, seat) -> CardMoveDecisions.retrieve state envelope.Issuer card seat
        | TransferCard(card, seat) -> CardMoveDecisions.transfer catalog state envelope.Issuer card seat
        | MoveToPile(card, pile) -> CardMoveDecisions.moveToPile state envelope.Issuer card pile
        | SetCondition(entity, condition, active, expiry) -> TableExtrasDecisions.setCondition state envelope.Issuer entity condition active expiry
        | RecordObjective(encounter, text, completed) -> TableExtrasDecisions.objective state envelope.Issuer encounter text completed
        | AddNotebookEntry(text, kind, links) -> TableExtrasDecisions.addNote context state envelope.Issuer text kind links
        | ShareNotebookEntry(id, audience) -> TableExtrasDecisions.shareNote state envelope.Issuer id audience
        | UpdateRecap text -> TableExtrasDecisions.recap state envelope.Issuer text
        | SetReminder text -> TableExtrasDecisions.reminder state envelope.Issuer text
        | SaveCarryOver entities -> TableExtrasDecisions.saveCarry catalog state envelope.Issuer entities
        | BuildCharacter(name, occupation, owner) -> BuildDecisions.build catalog context state envelope.Issuer name occupation owner
        | AdvanceCharacterWithDeck(entity, advancement, choice) -> AdvancementDecisions.choose catalog context state envelope.Issuer entity advancement choice
        | ApproveAdvancement id -> AdvancementDecisions.approve catalog context state envelope.Issuer id
        | RejectAdvancement(id, reason) -> AdvancementDecisions.reject state envelope.Issuer id reason
        | OverrideAdvancement(entity, advancement, choice, reason) ->
            AdvancementDecisions.overrideBy catalog context state envelope.Issuer entity advancement choice reason
        | AdvanceCharacter(entity, advancement) ->
            AdvancementDecisions.choose catalog context state envelope.Issuer entity advancement { Add = []; Remove = []; Swap = [] }
        | FlagFriction kind -> ResearchDecisions.flag context state envelope.Issuer envelope.BasedOn kind
        | ExplainFlag(id, text) -> ResearchDecisions.explain state envelope.Issuer id text
        | SubmitDebrief text -> ResearchDecisions.debrief state envelope.Issuer text
        | ReviseText(text, revised) -> TextReviewDecisions.revise state envelope.Issuer text revised
        | ReviewText decision -> TextReviewDecisions.review state envelope.Issuer decision
        | RecordConsent consent -> ResearchDecisions.consent state envelope.Issuer consent
        | FlagUncertainty(passage, interpretation) -> ResearchDecisions.uncertainty context state envelope.Issuer passage interpretation
        | DeclareBlindPlaytest packet -> ResearchDecisions.declareBlind state envelope.Issuer packet
        | RecordAuthorAssistance note -> ResearchDecisions.assistance state envelope.Issuer note
        | ObserveDecision(subject, seconds) -> ResearchDecisions.observe state envelope.Issuer subject seconds
        | ChangePossession(entity, item, held) -> CharacterDecisions.changePossession catalog state envelope.Issuer entity item held
        // Item instances: the drop feature PR decides these (DF-AEVOR-2026-0017).
        | GrantPossession(entity, card, quantity, condition) -> ItemDecisions.grant catalog context state envelope.Issuer entity card quantity condition
        | DropPossession(item, holder, quantity) -> ItemDecisions.drop catalog state envelope.Issuer item holder quantity
        | RecoverPossession(item, quantity, target) -> ItemDecisions.recover catalog state envelope.Issuer item quantity target
        | TransferPossession(item, from, target, quantity) -> ItemDecisions.transfer catalog state envelope.Issuer item from target quantity
        // Handoff: the handoff feature PR decides these (DF-AEVOR-2026-0017).
        | CommitHandoff entities -> HandoffDecisions.commit context state envelope.Issuer envelope.Room entities
        | ClaimHandoff(id, target) -> HandoffDecisions.claim state envelope.Issuer envelope.Room id target
        | InitializeFromHandoff handoff -> HandoffDecisions.initialize catalog state envelope.Issuer handoff
        | ApplyHandoffEffects _ -> Error(Refusal.illegal "Applying a handoff's effects" "the host does not decide it yet")
        | RuleOnHeldPossession(item, ruling) -> HandoffDecisions.rule catalog context state envelope.Issuer item ruling
        | SetTurnOrder(encounter, order) -> EntityDecisions.setOrder catalog context state envelope.Issuer encounter order
        | EndTurn(encounter, narration) -> EntityDecisions.endTurn catalog context state envelope.Issuer encounter narration
        | AddCreature(name, capabilities) -> EntityDecisions.addCreature catalog context state envelope.Issuer name capabilities
        | FormGroup(name, members, pooled) -> EntityDecisions.formGroup catalog context state envelope.Issuer name members pooled
        | RevealCapability(entity, capability) -> EntityDecisions.revealCapability state envelope.Issuer entity capability
        | RevealCapabilityTo(entity, capability, seats) -> EntityDecisions.revealCapabilityTo state envelope.Issuer entity capability seats
        | DisbandGroup group -> EntityDecisions.disbandGroup state envelope.Issuer group
        | RemoveFromGroup(group, removed) -> EntityDecisions.removeFromGroup state envelope.Issuer group removed
        | LeaveGroup(group, entity) -> EntityDecisions.leaveGroup catalog state envelope.Issuer group entity
        | ChangeController(entity, seat) ->
            CharacterDecisions.changeController state envelope.Issuer entity seat
            |> Result.map (fun changed ->
                let after = Evolve.speculate envelope.Issuer state changed
                changed @ SeatPolicyDecisions.afterControllerChange catalog context after seat)

    /// What an observer-only seat may still do: leave, ask for a break and
    /// keep private notes, flag friction and debrief (research evidence is
    /// everyone's). Everything else changes the table and is refused
    /// before any decision module runs (AV-007).
    let private observerMayNot (state: TableState) (envelope: CommandEnvelope) =
        let observerOnly =
            state.Seats
            |> Map.tryFind envelope.Issuer
            |> Option.exists (fun s ->
                s.State <> Removed
                && s.Roles.Contains Observer
                && not (s.Roles.Contains Player)
                && not (Role.isGameMaster s.Roles))

        match envelope.Command with
        | RequestBreak
        | AddNotebookEntry _
        | SetReminder _
        | FlagFriction _
        | ExplainFlag _
        | SubmitDebrief _
        | ReviseText _
        | RecordConsent _ -> false
        | RemoveSeat seat when seat = envelope.Issuer -> false
        | _ -> observerOnly

    /// Decides a command against the pinned package from `catalog`.
    let decideIn
        (catalog: DrawDecisions.Catalog)
        (scenarios: ScenarioDecisions.Catalog)
        (context: DecisionContext)
        (state: TableState)
        (envelope: CommandEnvelope)
        : Result<Decided list, Refusal> =
        if observerMayNot state envelope then
            Error(Guards.refuse RejectionCode.notAuthorized "An observer watches the table and cannot act on it.")
        else
            EntityDecisions.inTurn state envelope.Issuer envelope.Command
            |> Result.bind (fun () -> decideCommand catalog scenarios context state envelope)

    /// As `decideIn` with the scenarios shipped in this build.
    let decideWith
        (catalog: DrawDecisions.Catalog)
        (context: DecisionContext)
        (state: TableState)
        (envelope: CommandEnvelope)
        : Result<Decided list, Refusal> =
        decideIn catalog Scenarios.find context state envelope

    let decide (context: DecisionContext) (state: TableState) (envelope: CommandEnvelope) : Result<Decided list, Refusal> =
        decideWith Presets.find context state envelope

    let evolve = Evolve.evolve

    let fold = Evolve.fold
