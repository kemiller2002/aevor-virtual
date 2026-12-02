namespace Aevor.Table

open Aevor.Contracts

/// How each event changes the authoritative state. Total and free of choices:
/// everything an event needs is in the event, so a fold of the stored events
/// rebuilds the same state, hidden pile order included (AV-121).
[<RequireQualifiedAccess>]
module Evolve =
    let private seatEvent (state: TableState) (seat: SeatId) (update: Seat -> Seat) =
        { state with
            Seats = state.Seats |> Map.change seat (Option.map update) }

    let private withOrder pile (update: CardCopyId list -> CardCopyId list) (state: TableState) =
        { state with
            PileOrder = state.PileOrder |> Map.add pile (update (TableState.order pile state)) }

    let private moved (copy: CardCopy) (from: Zone) (toZone: Zone) (state: TableState) =
        let state =
            match from with
            | InPile pile -> withOrder pile (List.filter ((<>) copy.Id)) state
            | _ -> state

        let state =
            match toZone with
            | InPile pile -> withOrder pile (fun order -> copy.Id :: List.filter ((<>) copy.Id) order) state
            | _ -> state

        { state with
            Cards = state.Cards.Add(copy.Id, (copy, toZone)) }

    let private updateWindow (state: TableState) id (update: ReactionWindow -> ReactionWindow) =
        { state with
            ReactionWindows = state.ReactionWindows |> Map.change id (Option.map update) }

    let private updateEncounter (state: TableState) id (update: Encounter -> Encounter) =
        { state with
            Encounters = state.Encounters |> Map.change id (Option.map update) }

    let private prepared (setups: PileSetup list) (state: TableState) =
        setups
        |> List.fold
            (fun (s: TableState) setup ->
                let pile = setup.Pile.Id

                { s with
                    Piles = s.Piles.Add(pile, setup.Pile)
                    PileOrder = s.PileOrder.Add(pile, setup.Order |> List.map _.Id)
                    Cards =
                        setup.Order
                        |> List.fold (fun cards copy -> cards.Add(copy.Id, (copy, InPile pile))) s.Cards
                    Homes = setup.Order |> List.fold (fun homes copy -> homes.Add(copy.Id, pile)) s.Homes })
            state

    /// A deck change taking effect: copies created join the bottom of their
    /// pile, copies retired leave their zone and home for good but stay in
    /// `Cards`, and a scheduled change is settled or left with what is still
    /// outstanding for the next session (AV-148).
    let private deckChangeApplied (entity: EntityId) (advancement: string) (session: int) (timing: DeckChangeTiming) (created: DeckCopyCreated list) (retired: DeckCopyRetired list) (outstanding: DeckEntry list) (state: TableState) =
        let withCreated =
            created
            |> List.fold
                (fun (s: TableState) c ->
                    { withOrder c.Pile (fun order -> order @ [ c.Copy.Id ]) s with
                        Cards = s.Cards.Add(c.Copy.Id, (c.Copy, InPile c.Pile))
                        Homes = s.Homes.Add(c.Copy.Id, c.Pile) })
                state

        let withRetired =
            retired
            |> List.fold
                (fun (s: TableState) r ->
                    let s = match r.From with InPile pile -> withOrder pile (List.filter ((<>) r.Copy.Id)) s | _ -> s

                    { s with
                        Cards = s.Cards.Add(r.Copy.Id, (r.Copy, RemovedFromPlay))
                        Homes = s.Homes.Remove r.Copy.Id
                        FaceDown = s.FaceDown.Remove r.Copy.Id
                        Retired = s.Retired.Add(r.Copy.Id, { Entity = entity; Advancement = advancement; Session = session }) })
                withCreated

        if timing = ApplyImmediately then
            withRetired
        else
            let due (p: PendingDeckChange) = p.Entity = entity && p.Advancement = advancement && p.Effective <= session

            match withRetired.PendingDeck |> List.tryFindIndex due with
            | None -> withRetired
            | Some i ->
                let kept = withRetired.PendingDeck |> List.indexed |> List.filter (fun (j, _) -> j <> i) |> List.map snd
                let left = { withRetired.PendingDeck[i] with Effective = session + 1; Additions = []; Removals = outstanding }
                { withRetired with PendingDeck = if outstanding.IsEmpty then kept else List.insertAt i left kept }

    let private apply (state: TableState) (envelope: EventEnvelope) : TableState =
        match envelope.Event with
        | RoomCreated(name, rules, creator) ->
            { state with
                Room = Some envelope.Room
                Name = name
                Rules = Some rules
                Seats =
                    state.Seats.Add(
                        creator,
                        { Id = creator
                          DisplayName = "Game master"
                          Roles = set [ GameMaster ]
                          State = Occupied
                          CredentialGeneration = 1 }
                    ) }
        | SessionStarted -> { state with State = Active; Sessions = max 1 state.Sessions }
        | SessionResumed -> { state with State = Active }
        | SessionPaused _
        | BreakRequested -> { state with State = Paused }
        | SessionEnded -> { state with State = Ended }
        | SessionReopened -> { state with State = Paused; Sessions = state.Sessions + 1 }
        | AdmissionClosed -> { state with AdmissionOpen = false }
        | AdmissionReopened -> { state with AdmissionOpen = true }
        | SeatClaimed(seat, name) ->
            { state with
                Seats =
                    state.Seats.Add(
                        seat,
                        { Id = seat
                          DisplayName = name
                          Roles = set [ Player ]
                          State = Occupied
                          CredentialGeneration = 1 }
                    ) }
        | GameMasterNamed(seat, name) -> seatEvent state seat (fun s -> { s with DisplayName = name })
        | SeatRemoved seat -> seatEvent state seat (fun s -> { s with State = Removed })
        | SeatRecovered(seat, generation) ->
            seatEvent state seat (fun s ->
                { s with
                    State = Occupied
                    CredentialGeneration = generation })
        | RoleGranted(seat, role) -> seatEvent state seat (fun s -> { s with Roles = s.Roles.Add role })
        | RoleRevoked(seat, role) -> seatEvent state seat (fun s -> { s with Roles = s.Roles.Remove role })
        | OpposedResolved result ->
            { state with
                Opposed = state.Opposed.Add(result.First, result)
                Settlements = state.Settlements.Add(envelope.EventId, result.First) }
        | TargetResolved result ->
            { state with
                Targets = state.Targets.Add(result.Roll, result)
                Settlements = state.Settlements.Add(envelope.EventId, result.Roll) }
        // A corrected settlement stops counting: the roll may be settled
        // again, and the original stays in the history (decision 15).
        | EventCorrected(target, _, _) when state.Settlements.ContainsKey target ->
            let roll = state.Settlements[target]
            { state with
                Opposed = state.Opposed |> Map.remove roll
                Targets = state.Targets |> Map.remove roll
                Settlements = state.Settlements |> Map.remove target }
        | DiceRolled result ->
            { state with
                Rolls = state.Rolls.Add(result.Roll, result)
                // A reveal re-delivers the roll under a wider audience; the
                // first roller and the first audience stay on record.
                RollOwners =
                    if state.RollOwners.ContainsKey result.Roll then state.RollOwners else state.RollOwners.Add(result.Roll, envelope.Issuer)
                RollAudiences =
                    state.RollAudiences
                    |> Map.change result.Roll (fun current ->
                        Some(
                            match current with
                            | Some a -> Audience.widen a envelope.Audience
                            | None -> envelope.Audience
                        )) }
        | RollRevealed(roll, audience) ->
            { state with
                RollAudiences =
                    state.RollAudiences
                    |> Map.change roll (Option.map (fun a -> Audience.widen a audience)) }
        | PileShuffled _ -> state
        | DecksPrepared setups -> prepared setups state
        | PileOrderSet(pile, order) -> { state with PileOrder = state.PileOrder.Add(pile, order) }
        | DrawRecorded(award, seat, rule, _, granted) ->
            let exchange = state.ActiveEncounter |> Option.bind (fun id -> state.Encounters[id].Exchange)

            { state with
                Awards = state.Awards.Add award
                DrawLog =
                    { Award = award
                      Seat = seat
                      Rule = rule
                      Granted = granted
                      Encounter = state.ActiveEncounter
                      Exchange = exchange }
                    :: state.DrawLog }
        | CardMoved(copy, from, toZone) -> moved copy from toZone state
        | DrawShort _ -> state
        | EncounterCardRevealed(copy, pile) ->
            let state = moved copy (InPile pile) InPlay state

            match state.ActiveEncounter with
            | Some id -> updateEncounter state id (fun e -> { e with Card = Some copy })
            | None -> state
        | CharacterAdded(id, name, owner) ->
            { state with
                Characters =
                    state.Characters.Add(
                        id,
                        { Id = id
                          Name = name
                          Owner = owner
                          Resources = Map.empty
                          Conditions = Map.empty
                          Abilities = []
                          Occupation = None
                          Capabilities = []
                          Group = None
                          Advancements = []
                          Possessions = [] }
                    ) }
        | ResourceAdjusted(entity, resource, _, after) ->
            { state with
                Characters =
                    state.Characters
                    |> Map.change entity (Option.map (fun c -> { c with Resources = c.Resources.Add(resource, after) })) }
        | EncounterStarted(id, name) ->
            { state with
                ActiveEncounter = Some id
                Encounters =
                    state.Encounters.Add(
                        id,
                        { Id = id
                          Name = name
                          Exchange = None
                          Exchanges = 0
                          Card = None
                          Outcome = None
                          Objectives = Map.empty }
                    ) }
        | ExchangeAdvanced(id, exchange) ->
            updateEncounter state id (fun e ->
                { e with
                    Exchange = Some exchange
                    Exchanges = e.Exchanges + 1 })
        | EncounterEnded(id, outcome) ->
            let state = updateEncounter state id (fun e -> { e with Outcome = Some outcome })

            { state with
                ActiveEncounter = if state.ActiveEncounter = Some id then None else state.ActiveEncounter
                Turns = state.Turns |> Option.filter (fun t -> t.Encounter <> id) }
        | RulingRecorded(id, text) -> { state with Rulings = state.Rulings.Add(id, text) }
        | ReactionWindowOpened(id, subject) ->
            { state with
                ReactionWindows =
                    state.ReactionWindows.Add(
                        id,
                        { Id = id
                          Subject = subject
                          Status = ReactionLifecycle.Open
                          Intentions = []
                          Ruling = None }
                    ) }
        | ReactionSubmitted(id, seat, intent) ->
            updateWindow state id (fun w -> { w with Intentions = w.Intentions @ [ seat, intent ] })
        | ReactionWindowClosed(id, ruling) ->
            updateWindow state id (fun w ->
                { w with
                    Status = ReactionLifecycle.Closed
                    Ruling = ruling |> Option.orElse w.Ruling })
        | ReactionWindowReopened(id, ruling) ->
            updateWindow state id (fun w ->
                { w with
                    Status = ReactionLifecycle.Open
                    Ruling = Some ruling })
        | ReactionWindowResolved id -> updateWindow state id (fun w -> { w with Status = ReactionLifecycle.Resolved })
        | DeckListSnapshotted _
        | AdvancementOverridden _
        | EventCorrected _
        | FlagLinked _
        | UncertaintyFlagged _
        | AuthorAssisted _
        | DecisionObserved _
        | TurnEnded _ -> state
        | TurnOrderSet _
        | TurnStarted _
        | CreatureAdded _
        | CreatureIntroduced _
        | CreatureCapabilitiesSet _
        | CapabilityRevealed _
        | GroupFormed _
        | GroupDisbanded _
        | GroupMemberRemoved _ -> Entities.apply state envelope.Event
        | FrictionFlagged(id, kind, seat, place, rules) ->
            { state with
                Flags =
                    state.Flags.Add(
                        id,
                        { Id = id
                          Seat = seat
                          Kind = kind
                          Place = place
                          Rules = rules
                          Explanation = None }
                    ) }
        | FlagExplained(id, _, text) ->
            { state with
                Flags = state.Flags |> Map.change id (Option.map (fun f -> { f with Explanation = Some text })) }
        | DebriefSubmitted(seat, text) -> { state with Debriefs = state.Debriefs.Add(seat, text) }
        | TextRevised(FlagExplanationText id, _, text) ->
            { state with
                Flags = state.Flags |> Map.change id (Option.map (fun f -> { f with Explanation = Some text })) }
        | TextRevised(DebriefText seat, _, text) -> { state with Debriefs = state.Debriefs.Add(seat, text) }
        | TextRevised(ObservationText _, _, _)
        | TextReviewed _ -> state
        | ConsentRecorded(seat, consent) -> { state with Consents = state.Consents.Add(seat, consent) }
        | BlindPlaytestDeclared packet -> { state with BlindPacket = Some packet }
        | OfferMade(id, seat, keep, offered, remainder, source) ->
            { state with
                Offers =
                    state.Offers.Add(
                        id,
                        { Id = id
                          Recipient = seat
                          Keep = keep
                          Offered = offered
                          Remainder = remainder
                          Source = source
                          Open = true }
                    ) }
        | OfferResolved(id, _) ->
            { state with
                Offers = state.Offers |> Map.change id (Option.map (fun o -> { o with Open = false })) }
        | PhysicalOrderUnknown pile -> { state with UnknownOrder = state.UnknownOrder.Add pile }
        | PhysicalPileConfirmed(pile, remaining) ->
            { state with
                UnknownOrder = state.UnknownOrder.Remove pile
                PileOrder = state.PileOrder.Add(pile, remaining) }
        | ScenarioLaunched(scenario, _) -> { state with Scenario = Some scenario }
        | HandoutPrepared handout -> { state with Handouts = state.Handouts.Add(handout.Id, handout) }
        | HandoutRevealed(id, portion, audience) ->
            { state with
                HandoutReveals =
                    state.HandoutReveals
                    |> Map.change (id, portion.Id) (fun current ->
                        Some(
                            match current with
                            | Some a -> Audience.widen a audience
                            | None -> audience
                        )) }
        | SceneChanged(field, text) -> { state with Scene = state.Scene.Add(field, text) }
        | ChoiceRaised(id, kind, text, subject, decider, by) ->
            { state with
                Choices =
                    state.Choices.Add(
                        id,
                        { Id = id
                          Kind = kind
                          Text = text
                          Subject = subject
                          Decider = decider
                          RaisedBy = by
                          Resolution = None }
                    ) }
        | ChoiceResolved(id, resolution, by) ->
            { state with
                Choices = state.Choices |> Map.change id (Option.map (fun c -> { c with Resolution = Some(resolution, by) })) }
        | RulesTransitioned(_, after) -> { state with Rules = Some after }
        | CardFaceChanged(card, down) ->
            { state with
                FaceDown = if down then state.FaceDown.Add(card, envelope.Issuer) else state.FaceDown.Remove card }
        | ConditionChanged(entity, condition, active, expiry) ->
            { state with
                Characters =
                    state.Characters
                    |> Map.change entity (
                        Option.map (fun c ->
                            { c with
                                Conditions = if active then c.Conditions.Add(condition, expiry) else c.Conditions.Remove condition })
                    ) }
        | ObjectiveRecorded(encounter, text, completed) ->
            updateEncounter state encounter (fun e -> { e with Objectives = e.Objectives.Add(text, completed) })
        | NotebookEntryAdded(id, author, text, kind, links) ->
            { state with
                Notebook =
                    state.Notebook.Add(
                        id,
                        { Id = id
                          Author = author
                          Text = text
                          Kind = kind
                          Links = links
                          Shared = Seats(set [ author ]) }
                    ) }
        | NotebookEntryShared(id, _, _, _, _, audience) ->
            { state with
                Notebook = state.Notebook |> Map.change id (Option.map (fun n -> { n with Shared = Audience.widen n.Shared audience })) }
        | RecapUpdated text -> { state with Recap = text }
        | ReminderSet(seat, text) ->
            { state with
                Reminders = state.Reminders |> Map.change seat (fun current -> Some((current |> Option.defaultValue []) @ [ text ])) }
        | CarryOverSaved carry -> { state with CarryOvers = carry :: state.CarryOvers }
        | ScenarioEncountersPrepared names -> { state with ScenarioEncounters = names }
        | ControllerChanged(entity, _, seat) ->
            { state with
                Characters = state.Characters |> Map.change entity (Option.map (fun c -> { c with Owner = Some seat })) }
        | PossessionChanged _
        | PossessionGranted _
        | PossessionDropped _
        | PossessionRecovered _
        | PossessionTransferred _
        | HeldPossessionRuled _
        | PossessionsDisclosed _
        | HandoffEffectsRecorded _
        | HandoffEffectsApplied _
        | HandoffCommitted _
        | HandoffClaimed _
        | RoomInitializedFromHandoff _ -> ItemEvolve.apply state envelope
        | CharacterBuilt(id, occupation, abilities) ->
            { state with
                Characters =
                    state.Characters
                    |> Map.change id (Option.map (fun c -> { c with Occupation = Some occupation; Abilities = abilities })) }
        | CharacterAdvanced(id, advancement, grants, _, _, _) ->
            { state with
                Characters =
                    state.Characters
                    |> Map.change id (Option.map (fun c ->
                        { c with
                            Abilities = c.Abilities @ (grants |> List.filter (fun g -> not (List.contains g c.Abilities)))
                            Advancements = c.Advancements @ [ advancement ] })) }
        | AdvancementRequested(id, entity, advancement, choice, by) ->
            { state with
                PendingAdvancements =
                    state.PendingAdvancements
                    @ [ { Id = id; Entity = entity; Advancement = advancement; Choice = choice; RequestedBy = by } ] }
        | AdvancementDecided(id, _, _, _) ->
            { state with PendingAdvancements = state.PendingAdvancements |> List.filter (fun p -> p.Id <> id) }
        | DeckChangeScheduled(entity, advancement, effective, additions, removals, _) ->
            { state with
                PendingDeck =
                    state.PendingDeck
                    @ [ { Entity = entity; Advancement = advancement; Effective = effective; Additions = additions; Removals = removals } ] }
        | DeckChangeApplied(entity, advancement, session, timing, created, retired, outstanding, _) ->
            deckChangeApplied entity advancement session timing created retired outstanding state

    let evolve (state: TableState) (envelope: EventEnvelope) : TableState =
        let next = apply state envelope

        { next with
            Sequence = envelope.Sequence
            EventAudiences = next.EventAudiences.Add(envelope.EventId, envelope.Audience) }

    /// The state after decided-but-not-yet-stored events, so a decision that
    /// makes several steps can plan each against the previous one. Never
    /// stored: it carries no event ids.
    let speculate (issuer: SeatId) (state: TableState) (decided: Decided list) : TableState =
        decided
        |> List.fold
            (fun s d ->
                apply
                    s
                    { Room = state.Room |> Option.defaultValue (RoomId "")
                      Sequence = s.Sequence
                      EventId = EventId System.Guid.Empty
                      CausedBy = CommandId System.Guid.Empty
                      Issuer = issuer
                      RecordedAt = System.DateTimeOffset.MinValue
                      Audience = d.Audience
                      Event = d.Event })
            state

    let fold (events: EventEnvelope list) : TableState = List.fold evolve TableState.empty events
