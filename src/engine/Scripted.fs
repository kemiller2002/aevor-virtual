namespace Aevor.Engine

open System
open Aevor.Contracts

/// The rehearsal table: a scripted stand-in for the shared session server,
/// speaking the `Aevor.Contracts` command, outcome and projection types, so the
/// client is built against the real wire shapes before Package B's server
/// lands. It is a transport double, not a rules engine (the rules live in
/// Aevor.Rules and Aevor.Table): it decides just enough to give the client
/// accepted, rejected, pending and recovered outcomes. Replacing it with an
/// Http transport changes `Submit` and `CatchUp` only.
type Scripted =
    { Room: RoomId
      Log: EventEnvelope list
      Rolls: int
      Copies: int
      Seats: int
      RefuseNext: bool
      /// The browser's clock when the latest command was sent: the scripted
      /// table's stand-in for server time, for turn deadlines only.
      Clock: DateTimeOffset }

[<RequireQualifiedAccess>]
module Scripted =
    let private gm = SeatId "seat-gm"
    let gameMasterSeat = gm
    /// The practice table's encounter deck, standing in for the package's.
    let encounterPile = PileId "encounter"

    let private pile (SeatId seat) = PileId $"deck-{seat}"
    let private epoch = DateTimeOffset(2026, 10, 1, 18, 0, 0, TimeSpan.Zero)
    let private revision = { Package = PackageId "aevor-reference"; Revision = 1 }

    /// The rehearsal package's name, shown in play (AV-008).
    let packageName = "Aevor reference"


    /// The rehearsal package's turn mechanics (AV-037): initiative, a timer and
    /// a prompt, so a game master can rehearse them. Real tables follow the
    /// pinned package, whose default is conversational order.
    let turns: TurnPolicy =
        { Order = Initiative
          TimerSeconds = Some 90
          NarrativePrompt = Some "What does your character do, in a sentence?" }

    /// The capabilities the rehearsal package lets a game master give a
    /// creature (AV-038), with the conditions that suppress each.
    let capabilities: CapabilityDefinition list =
        [ { Id = "bite"; Label = "Bite"; Summary = "Harms someone within reach."; SuppressedBy = [] }
          { Id = "pounce"; Label = "Pounce"; Summary = "Closes the distance and knocks a target down."; SuppressedBy = [ "prone" ] }
          { Id = "howl"; Label = "Howl"; Summary = "Calls the rest of the pack."; SuppressedBy = [ "silenced" ] } ]

    let private sequenceOf (log: EventEnvelope list) =
        log |> List.tryLast |> Option.map (fun e -> Sequence.value e.Sequence) |> Option.defaultValue 0L

    let private append (s: Scripted) (command: CommandId) (issuer: SeatId) (events: (Audience * RoomEvent) list) =
        let start = sequenceOf s.Log

        let added =
            events
            |> List.mapi (fun i (audience, event) ->
                let n = start + int64 i + 1L

                { Room = s.Room
                  Sequence = Sequence n
                  EventId = EventId(Guid(int n, 0s, 0s, Array.zeroCreate 8))
                  CausedBy = command
                  Issuer = issuer
                  RecordedAt = epoch.AddMinutes(float n)
                  Audience = audience
                  Event = event })

        { s with Log = s.Log @ added }, added

    let private events (s: Scripted) = s.Log |> List.map _.Event

    let private rolesOf (s: Scripted) (seat: SeatId) =
        let granted =
            events s |> List.fold (fun roles e -> match e with | RoleGranted(x, r) when x = seat -> Set.add r roles | _ -> roles) Set.empty

        if granted.IsEmpty then Set.singleton Player else granted

    let private seatPresent (s: Scripted) (seat: SeatId) =
        events s |> List.exists (function | SeatClaimed(x, _) -> x = seat | _ -> false)

    let private roomState (s: Scripted) =
        events s
        |> List.fold
            (fun state e ->
                match e with
                | SessionStarted
                | SessionResumed -> Active
                | SessionPaused _ -> Paused
                | SessionEnded -> Ended
                | _ -> state)
            Open

    let private admissionOpen (s: Scripted) =
        events s |> List.fold (fun open' e -> match e with | AdmissionClosed -> false | AdmissionReopened -> true | _ -> open') true

    let private handOf (s: Scripted) (seat: SeatId) =
        events s
        |> List.fold
            (fun hand e ->
                match e with
                | CardMoved(copy, _, InHand x) when x = seat -> hand @ [ copy ]
                | CardMoved(copy, InHand x, _) when x = seat -> hand |> List.filter (fun c -> c.Id <> copy.Id)
                | _ -> hand)
            []

    let private drawn (s: Scripted) (seat: SeatId) =
        events s |> List.filter (function | CardMoved(_, InPile p, InHand x) -> x = seat && p = pile seat | _ -> false) |> List.length

    let private balance (s: Scripted) (entity: EntityId) (resource: string) =
        // A group's pool starts at the package's starting value, as on the host.
        let start = if events s |> List.exists (function | GroupFormed(g, _, _, pooled) -> g = entity && List.contains resource pooled | _ -> false) then 3 else 0
        events s
        |> List.fold (fun v e -> match e with | ResourceAdjusted(x, r, _, after) when x = entity && r = resource -> after | _ -> v) start

    let private refusal (s: Scripted) code text =
        Rejected { Code = code; Explanation = text; Current = Sequence(sequenceOf s.Log) }

    let private accepted (command: CommandId) (added: EventEnvelope list) =
        Accepted
            { CommandId = command
              First = (List.head added).Sequence
              Last = (List.last added).Sequence }

    let private publicLog (s: Scripted) (command: CommandId) =
        match s.Log |> List.filter (fun e -> e.CausedBy = command) with
        | [] -> None
        | found -> Some(accepted command found)

    /// A table that has started: the game master's seat, the session open.
    let create (room: RoomId) (name: string) (gmName: string) =
        let s0 = { Room = room; Log = []; Rolls = 0; Copies = 0; Seats = 0; RefuseNext = false; Clock = epoch }
        let setup = CommandId(Guid(0, 0s, 0s, Array.zeroCreate 8))

        let s, _ =
            append
                s0
                setup
                gm
                [ Table, RoomCreated(name, revision, gm)
                  Table, RoleGranted(gm, GameMaster)
                  Table, SeatClaimed(gm, gmName)
                  Table, SessionStarted
                  GameMasters, HandoutPrepared Catalogue.handout ]

        s

    let private claim (s: Scripted) (command: CommandId) (name: string) =
        if not (admissionOpen s) then
            s, refusal s RejectionCode.notAuthorized "Admission is closed. Ask the game master to reopen it."
        elif String.IsNullOrWhiteSpace name then
            s, refusal s RejectionCode.invalidInput "Choose a display name first."
        else
            let n = s.Seats + 1
            let seat = SeatId $"seat-{n}"
            let s = { s with Seats = n }
            // Duplicate names stay distinguishable by a number (AV-002).
            let taken = events s |> List.filter (function | SeatClaimed(_, other) -> other = name || other.StartsWith(name + " (") | _ -> false) |> List.length
            let shown = if taken = 0 then name else $"{name} ({taken + 1})"

            let deal =
                Catalogue.deckOrder
                |> List.truncate 3
                |> List.mapi (fun i def ->
                    SeatsAndGameMasters(Set.singleton seat),
                    CardMoved({ Id = CardCopyId $"copy-{n}-{i + 1}"; Definition = CardDefinitionId def }, InPile(pile seat), InHand seat))

            let s, added =
                append
                    { s with Copies = s.Copies + 3 }
                    command
                    seat
                    ([ Table, SeatClaimed(seat, shown) ] @ deal @ (let (SeatId x) = seat in [ Table, CharacterAdded(EntityId x, shown, Some seat); Table, ResourceAdjusted(EntityId x, Catalogue.resolveResource, 0, 3) ]))

            s, accepted command added

    let private faces (s: Scripted) (request: RollRequest) =
        let cycle = [ 4; 3; 6; 2; 5; 1; 6; 4 ]
        let groups = request.Expression.Groups |> List.collect (fun g -> List.replicate g.Count g.Sides)
        groups |> List.mapi (fun i sides -> { Sides = sides; Face = ((cycle[(s.Rolls + i) % cycle.Length] - 1) % sides) + 1 })

    let private roll (s: Scripted) (command: CommandId) (issuer: SeatId) (request: RollRequest) (replaces: RollId option) =
        let rolled = faces s request
        let total = (rolled |> List.sumBy _.Face) + request.Expression.Modifier
        let n = s.Rolls + 1

        let result =
            { Roll = RollId $"roll-{n}"
              Expression = request.Expression
              Faces = rolled
              Modifier = request.Expression.Modifier
              Total = total
              Interpretation = None
              Degree = None
              Source = ServerSampled
              Replaces = replaces }

        let s, added = append { s with Rolls = s.Rolls + rolled.Length } command issuer [ request.Audience, DiceRolled result ]
        s, accepted command added

    let private gmOnly (s: Scripted) (issuer: SeatId) (run: unit -> Scripted * CommandOutcome) =
        if Role.isGameMaster (rolesOf s issuer) then
            run ()
        else
            s, refusal s RejectionCode.notAuthorized "Only a game master can do that."

    let private emit (s: Scripted) command issuer events =
        let s, added = append s command issuer events
        s, accepted command added

    let private play (s: Scripted) (command: CommandId) (issuer: SeatId) (run: unit -> Scripted * CommandOutcome) =
        match roomState s with
        | Paused -> s, refusal s RejectionCode.roomPaused "The session is paused. Play resumes when the game master resumes it."
        | Ended -> s, refusal s RejectionCode.illegalTransition "The session has ended."
        | _ -> run ()

    type private WindowState =
        | WindowOpen
        | WindowClosed
        | WindowResolved

    let private windowState (s: Scripted) (w: ReactionWindowId) =
        events s
        |> List.fold
            (fun state e ->
                match e with
                | ReactionWindowOpened(x, _) when x = w -> Some WindowOpen
                | ReactionWindowClosed(x, _) when x = w -> Some WindowClosed
                | ReactionWindowReopened(x, _) when x = w -> Some WindowOpen
                | ReactionWindowResolved x when x = w -> Some WindowResolved
                | _ -> state)
            None

    let private offerFor (s: Scripted) (offer: OfferId) =
        events s |> List.tryPick (function | OfferMade(x, seat, keep, cards, _, source) when x = offer -> Some(seat, keep, cards, source) | _ -> None)

    let private offerResolved (s: Scripted) (offer: OfferId) =
        events s |> List.exists (function | OfferResolved(x, _) -> x = offer | _ -> false)

    let private copyById (s: Scripted) (id: CardCopyId) =
        events s |> List.tryPick (function | CardMoved(c, _, _) when c.Id = id -> Some c | _ -> None)

    /// Every portion a seat has been shown, with the audience it went to.
    let private shownTo (s: Scripted) (viewer: Viewer) (handout: HandoutId) (portion: string) =
        s.Log
        |> List.exists (fun e ->
            match e.Event with
            | HandoutRevealed(h, p, _) -> h = handout && p.Id = portion && Audience.admits viewer e.Audience
            | _ -> false)

    let private portionOf (s: Scripted) (handout: HandoutId) (portion: string) =
        events s
        |> List.tryPick (function
            | HandoutPrepared h when h.Id = handout -> h.Portions |> List.tryFind (fun p -> p.Id = portion)
            | _ -> None)

    /// The running turn: encounter, order, current entity, deadline and prompt.
    let private turnState (s: Scripted) =
        events s
        |> List.fold
            (fun state e ->
                match e, state with
                | TurnOrderSet(enc, order), _ -> Some(enc, order, None, None, None)
                | TurnStarted(enc, entity, deadline, prompt), Some(x, order, _, _, _) when x = enc -> Some(enc, order, Some entity, deadline, prompt)
                | EncounterEnded(enc, _), Some(x, _, _, _, _) when x = enc -> None
                | _ -> state)
            None

    let private ownerOf (s: Scripted) (entity: EntityId) =
        events s |> List.tryPick (function | CharacterAdded(x, _, owner) when x = entity -> Some owner | _ -> None) |> Option.flatten

    let private nameOf (s: Scripted) (entity: EntityId) =
        events s
        |> List.tryPick (function | CharacterAdded(x, name, _) | CreatureAdded(x, name, _) when x = entity -> Some name | _ -> None)
        |> Option.defaultValue "another participant"

    /// The controller of an entity: its owner, else the game masters.
    let private controls (s: Scripted) (issuer: SeatId) (entity: EntityId) =
        match ownerOf s entity with
        | Some owner -> owner = issuer
        | None -> Role.isGameMaster (rolesOf s issuer)

    let private started (s: Scripted) (encounter: EncounterId) (entity: EntityId) =
        Table, TurnStarted(encounter, entity, turns.TimerSeconds |> Option.map (fun t -> s.Clock.AddSeconds(float t)), turns.NarrativePrompt)

    /// In-turn actions wait for the acting entity's controller (AV-037);
    /// game masters and reactions are not held.
    let private inTurn (s: Scripted) (issuer: SeatId) (run: unit -> Scripted * CommandOutcome) =
        match turnState s with
        | Some(_, _, Some current, _, _) when not (Role.isGameMaster (rolesOf s issuer)) && not (controls s issuer current) ->
            s, refusal s "AEVOR.TURN.NOT_YOUR_TURN" $"It is {nameOf s current}'s turn. You can still react when a window is open."
        | _ -> run ()

    let private dispatchEntities (s: Scripted) (id: CommandId) (issuer: SeatId) (command: RoomCommand) =
        match command with
        | SetTurnOrder(encounter, order) ->
            gmOnly s issuer (fun () ->
                let entities = events s |> List.choose (function | CharacterAdded(x, _, _) | CreatureAdded(x, _, _) -> Some x | _ -> None)
                let known = order |> List.forall (fun e -> List.contains e entities)

                if order.IsEmpty || not known || (List.distinct order).Length <> order.Length then
                    s, refusal s RejectionCode.invalidInput "Every entry of the initiative order must be a character at this table, once."
                else
                    emit s id issuer [ Table, TurnOrderSet(encounter, order); started s encounter order.Head ])
        | EndTurn(encounter, narration) ->
            play s id issuer (fun () ->
                match turnState s with
                | Some(enc, order, Some current, deadline, prompt) when enc = encounter ->
                    let gm = Role.isGameMaster (rolesOf s issuer)
                    let controller = controls s issuer current
                    let late = deadline |> Option.exists (fun d -> s.Clock > d)
                    let narration = narration |> Option.map (fun n -> n.Trim()) |> Option.filter ((<>) "")

                    if not controller && not gm then
                        s, refusal s "AEVOR.TURN.NOT_YOUR_TURN" $"It is {nameOf s current}'s turn."
                    elif controller && prompt.IsSome && narration.IsNone && not (gm && late) then
                        s, refusal s RejectionCode.invalidInput $"Answer the prompt before ending the turn: {prompt.Value}"
                    else
                        let next =
                            match order |> List.tryFindIndex ((=) current) with
                            | Some i when i + 1 < order.Length -> order[i + 1]
                            | _ -> order.Head

                        emit s id issuer [ Table, TurnEnded(encounter, current, narration, gm && not controller && late); started s encounter next ]
                | _ -> s, refusal s RejectionCode.invalidInput "No turn is running in that encounter.")
        | AddCreature(name, ids) ->
            gmOnly s issuer (fun () ->
                let defs = ids |> List.choose (fun i -> capabilities |> List.tryFind (fun c -> c.Id = i))

                if String.IsNullOrWhiteSpace name then s, refusal s RejectionCode.invalidInput "A creature needs a name."
                elif defs.Length <> ids.Length then s, refusal s RejectionCode.invalidInput "The package defines no such capability."
                else emit s id issuer [ Table, CreatureAdded(EntityId $"creature-{sequenceOf s.Log + 1L}", name.Trim(), defs) ])
        | FormGroup(name, members, pooled) ->
            gmOnly s issuer (fun () ->
                if String.IsNullOrWhiteSpace name then s, refusal s RejectionCode.invalidInput "A group needs a name."
                elif members.IsEmpty then s, refusal s RejectionCode.invalidInput "A group names each member once and has at least one."
                else emit s id issuer [ Table, GroupFormed(EntityId $"group-{sequenceOf s.Log + 1L}", name.Trim(), members, pooled) ])
        | SetCondition(entity, condition, active, expiry) ->
            gmOnly s issuer (fun () -> emit s id issuer [ Table, ConditionChanged(entity, condition, active, expiry) ])
        | _ -> s, refusal s RejectionCode.invalidInput "The rehearsal table does not run that command."

    let private dispatch (s: Scripted) (envelope: CommandEnvelope) =
        let id, issuer = envelope.CommandId, envelope.Issuer

        match envelope.Command with
        | ClaimSeat name -> claim s id name
        | RollDice request -> play s id issuer (fun () -> inTurn s issuer (fun () -> roll s id issuer request None))
        | Reroll(original, request) -> play s id issuer (fun () -> inTurn s issuer (fun () -> roll s id issuer request (Some original)))
        | SetTurnOrder _
        | EndTurn _
        | AddCreature _
        | FormGroup _
        | SetCondition _ -> dispatchEntities s id issuer envelope.Command
        | DrawCards(_, source, count) ->
            play s id issuer (fun () ->
              inTurn s issuer (fun () ->
                let n = drawn s issuer
                let available = Catalogue.deckOrder.Length - n

                if source <> pile issuer then
                    s, refusal s RejectionCode.wrongOwner "That pile belongs to another seat."
                elif available < 1 then
                    s, refusal s RejectionCode.invalidInput "Your deck is empty."
                else
                    let (SeatId seat) = issuer
                    let take = min count available

                    let moves =
                        [ 0 .. take - 1 ]
                        |> List.map (fun i ->
                            SeatsAndGameMasters(Set.singleton issuer),
                            CardMoved({ Id = CardCopyId $"copy-{seat}-{n + i + 1}"; Definition = CardDefinitionId Catalogue.deckOrder[n + i] }, InPile source, InHand issuer))

                    emit s id issuer moves))
        | PlayCard card ->
            play s id issuer (fun () ->
              inTurn s issuer (fun () ->
                match handOf s issuer |> List.tryFind (fun c -> c.Id = card) with
                | None -> s, refusal s RejectionCode.wrongSourceZone "That card is not in your hand."
                | Some copy -> emit s id issuer [ Table, CardMoved(copy, InHand issuer, InPlay) ]))
        | DiscardCard card ->
            play s id issuer (fun () ->
                match handOf s issuer |> List.tryFind (fun c -> c.Id = card) with
                | None -> s, refusal s RejectionCode.wrongSourceZone "That card is not in your hand."
                | Some copy -> emit s id issuer [ Table, CardMoved(copy, InHand issuer, InPile(PileId "discard")) ])
        | StartEncounter name -> gmOnly s issuer (fun () -> emit s id issuer [ Table, EncounterStarted(EncounterId "enc-1", name) ])
        | RevealEncounterCard source ->
            gmOnly s issuer (fun () -> emit s id issuer [ Table, EncounterCardRevealed({ Id = CardCopyId "enc-card"; Definition = CardDefinitionId "collapsing-gallery" }, source) ])
        | AdvanceExchange encounter -> gmOnly s issuer (fun () -> emit s id issuer [ Table, ExchangeAdvanced(encounter, ExchangeId "ex") ])
        | EndEncounter(encounter, outcome) -> gmOnly s issuer (fun () -> emit s id issuer [ Table, EncounterEnded(encounter, outcome) ])
        | AdjustResource(entity, resource, delta) ->
            gmOnly s issuer (fun () ->
                let before = balance s entity resource
                emit s id issuer [ Table, ResourceAdjusted(entity, resource, before, max 0 (before + delta)) ])
        | RecordRuling text -> gmOnly s issuer (fun () -> emit s id issuer [ Table, RulingRecorded(RulingId $"ruling-{sequenceOf s.Log}", text) ])
        | PauseSession -> gmOnly s issuer (fun () -> emit s id issuer [ Table, SessionPaused(epoch.AddMinutes(float (sequenceOf s.Log))) ])
        | ResumeSession -> gmOnly s issuer (fun () -> emit s id issuer [ Table, SessionResumed ])
        | EndSession -> gmOnly s issuer (fun () -> emit s id issuer [ Table, SessionEnded ])
        | CloseAdmission -> gmOnly s issuer (fun () -> emit s id issuer [ Table, AdmissionClosed ])
        | ReopenAdmission -> gmOnly s issuer (fun () -> emit s id issuer [ Table, AdmissionReopened ])
        | RemoveSeat seat ->
            gmOnly s issuer (fun () ->
                if seat = gm then s, refusal s RejectionCode.lastGameMaster "The last game master cannot be removed."
                else emit s id issuer [ Table, SeatRemoved seat ])
        | OpenReactionWindow subject ->
            gmOnly s issuer (fun () ->
                let n = events s |> List.filter (function | ReactionWindowOpened _ -> true | _ -> false) |> List.length
                emit s id issuer [ Table, ReactionWindowOpened(ReactionWindowId $"window-{n + 1}", subject) ])
        | SubmitReaction(window, intent) ->
            play s id issuer (fun () ->
                match windowState s window with
                | Some WindowOpen ->
                    let (SeatId me) = issuer

                    match intent with
                    | PlayCardReaction card ->
                        match handOf s issuer |> List.tryFind (fun c -> c.Id = card) with
                        | None -> s, refusal s RejectionCode.wrongSourceZone "That card is not in your hand."
                        | Some copy -> emit s id issuer [ Table, ReactionSubmitted(window, issuer, intent); Table, CardMoved(copy, InHand issuer, InPlay) ]
                    | SpendResource(entity, resource, amount) ->
                        let before = balance s entity resource

                        if amount < 1 || before < amount then s, refusal s RejectionCode.invalidInput $"You have {before} {resource}; that needs {amount}."
                        else emit s id issuer [ Table, ReactionSubmitted(window, issuer, intent); Table, ResourceAdjusted(entity, resource, before, before - amount) ]
                    | Pass -> ignore me; emit s id issuer [ Table, ReactionSubmitted(window, issuer, intent) ]
                | _ -> s, refusal s RejectionCode.windowClosed "The reaction window is closed. The game master's decision stands.")
        | CloseReactionWindow(window, ruling) -> gmOnly s issuer (fun () -> emit s id issuer [ Table, ReactionWindowClosed(window, ruling) ])
        | ResolveReactionWindow window -> gmOnly s issuer (fun () -> emit s id issuer [ Table, ReactionWindowResolved window ])
        | OfferCards(award, _, recipient) ->
            gmOnly s issuer (fun () ->
                let n = drawn s recipient
                let available = Catalogue.deckOrder.Length - n
                let (SeatId seat) = recipient
                let source = pile recipient

                if not (seatPresent s recipient) then s, refusal s RejectionCode.invalidInput "That seat is not at the table."
                elif available < 2 then s, refusal s RejectionCode.invalidInput "Not enough cards left to make an offer."
                else
                    let take = min 3 available
                    let offer = OfferId $"offer-{award}"

                    let copies =
                        [ 0 .. take - 1 ] |> List.map (fun i -> { Id = CardCopyId $"copy-{seat}-{n + i + 1}"; Definition = CardDefinitionId Catalogue.deckOrder[n + i] })

                    let audience = SeatsAndGameMasters(Set.singleton recipient)

                    emit
                        s
                        id
                        issuer
                        ((audience, OfferMade(offer, recipient, 1, copies |> List.map _.Id, BottomOfSource, source))
                         :: (copies |> List.map (fun c -> audience, CardMoved(c, InPile source, Offered offer)))))
        | KeepOffered(offer, keep) ->
            play s id issuer (fun () ->
                match offerFor s offer with
                | None -> s, refusal s RejectionCode.invalidInput "There is no such offer."
                | Some(seat, _, _, _) when seat <> issuer -> s, refusal s RejectionCode.wrongOwner "That offer is for another seat."
                | Some _ when offerResolved s offer -> s, refusal s RejectionCode.illegalTransition "That offer was already answered."
                | Some(_, count, cards, source) ->
                    if keep.Length <> count || keep |> List.exists (fun k -> not (List.contains k cards)) then
                        s, refusal s RejectionCode.invalidInput $"Choose exactly {count} of the offered cards."
                    else
                        let audience = SeatsAndGameMasters(Set.singleton issuer)

                        let moves =
                            cards
                            |> List.choose (fun cid -> copyById s cid)
                            |> List.map (fun c ->
                                if List.contains c.Id keep then audience, CardMoved(c, Offered offer, InHand issuer)
                                else audience, CardMoved(c, Offered offer, InPile source))

                        emit s id issuer (moves @ [ audience, OfferResolved(offer, keep) ]))
        | RevealHandoutPortion(handout, portion, audience) ->
            gmOnly s issuer (fun () ->
                match portionOf s handout portion with
                | None -> s, refusal s RejectionCode.invalidInput "That handout portion does not exist."
                | Some p -> emit s id issuer [ audience, HandoutRevealed(handout, p, audience) ])
        | ShareHandoutPortion(handout, portion, audience) ->
            if not (shownTo s { Seat = issuer; Roles = rolesOf s issuer } handout portion) then
                s, refusal s RejectionCode.wrongOwner "You can share only what you were shown."
            else
                match portionOf s handout portion with
                | None -> s, refusal s RejectionCode.invalidInput "That handout portion does not exist."
                | Some p -> emit s id issuer [ audience, HandoutRevealed(handout, p, audience) ]
        | UpdateScene(field, text) -> gmOnly s issuer (fun () -> emit s id issuer [ Table, SceneChanged(field, text) ])
        | _ -> s, refusal s RejectionCode.invalidInput "The rehearsal table does not run that command."

    /// A command: committed at most once per id, answered with its outcome
    /// (AV-126). `RefuseNext` makes the next one a refusal, to rehearse it.
    let submit (s: Scripted) (envelope: CommandEnvelope) =
        match publicLog s envelope.CommandId with
        | Some outcome -> s, outcome
        | None when s.RefuseNext ->
            { s with RefuseNext = false }, refusal s RejectionCode.notAuthorized "The table did not accept that. Nothing changed."
        | None -> dispatch s envelope

    /// The viewer's projection of the log after `cursor`: the server's single
    /// visibility check, as Aevor.Session.Projection applies it.
    let catchUp (s: Scripted) (viewer: Viewer) (cursor: Cursor) : CatchUpResponse =
        let page = s.Log |> List.filter (fun e -> Sequence.value e.Sequence > Sequence.value cursor.After)

        let project (e: EventEnvelope) : ProjectedEvent =
            let visible = Audience.admits viewer e.Audience

            { Sequence = e.Sequence
              CausedBy = e.CausedBy
              Event = if visible then Some e.Event else None
              Audience = if visible then Some e.Audience else None
              Issuer = if visible then Some e.Issuer else None }

        { Events = page |> List.map project
          Next = { cursor with After = page |> List.tryLast |> Option.map _.Sequence |> Option.defaultValue cursor.After }
          SnapshotRequired = false }

    let viewerFor (s: Scripted) (seat: SeatId) : Viewer = { Seat = seat; Roles = rolesOf s seat }

    /// Another seat joins by the same command a person would send.
    let guest (s: Scripted) (name: string) (command: CommandId) =
        let s, _ = claim s command name
        let seat = SeatId $"seat-{s.Seats}"
        s, seat

    let seatCount (s: Scripted) = s.Seats

    let isPresent = seatPresent
