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
        | SessionStarted
        | SessionResumed -> { state with State = Active }
        | SessionPaused _
        | BreakRequested -> { state with State = Paused }
        | SessionEnded -> { state with State = Ended }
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
        | SeatRemoved seat -> seatEvent state seat (fun s -> { s with State = Removed })
        | SeatRecovered(seat, generation) ->
            seatEvent state seat (fun s ->
                { s with
                    State = Occupied
                    CredentialGeneration = generation })
        | RoleGranted(seat, role) -> seatEvent state seat (fun s -> { s with Roles = s.Roles.Add role })
        | RoleRevoked(seat, role) -> seatEvent state seat (fun s -> { s with Roles = s.Roles.Remove role })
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
                          Resources = Map.empty }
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
                          Outcome = None }
                    ) }
        | ExchangeAdvanced(id, exchange) ->
            updateEncounter state id (fun e ->
                { e with
                    Exchange = Some exchange
                    Exchanges = e.Exchanges + 1 })
        | EncounterEnded(id, outcome) ->
            let state = updateEncounter state id (fun e -> { e with Outcome = Some outcome })

            { state with
                ActiveEncounter = if state.ActiveEncounter = Some id then None else state.ActiveEncounter }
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
        | EventCorrected _ -> state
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
        | ChoiceRaised _
        | ChoiceResolved _
        | RulesTransitioned _
        | CardFaceChanged _
        | ConditionChanged _
        | ObjectiveRecorded _
        | NotebookEntryAdded _
        | NotebookEntryShared _
        | RecapUpdated _
        | ReminderSet _
        | CarryOverSaved _
        | CharacterBuilt _
        | CharacterAdvanced _ -> state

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
