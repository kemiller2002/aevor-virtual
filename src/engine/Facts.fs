namespace Aevor.Engine

open Aevor.Contracts

type SeatInfo =
    { Id: SeatId
      Name: string
      Roles: Set<Role>
      State: SeatState }

type RollRecord =
    { Sequence: int64
      Issuer: SeatId option
      Audience: Audience
      Result: DiceResult
      /// A later roll replaced this one; it stays visible (AV-093).
      Superseded: bool }

type HistoryLine =
    { Sequence: int64
      Text: string
      Audience: Audience option }

type EncounterFact =
    { Id: EncounterId
      Name: string
      Exchange: int
      Card: CardCopy option }

type WindowStatus =
    | WindowCollecting
    | WindowClosed
    | WindowSettled

/// A reaction window and what each seat put into it (AV-131..133).
type WindowFact =
    { Id: ReactionWindowId
      Subject: RollId
      Status: WindowStatus
      Reactions: (SeatId * ReactionIntent) list
      /// The ruling the window was closed or reopened with, if any (AV-132).
      Ruling: RulingId option }

/// Cards reserved for the viewer to choose from (AV-116).
type OfferFact =
    { Id: OfferId
      Seat: SeatId
      Keep: int
      Cards: CardCopy list }

/// A handout: its title always; what each portion says only once it was
/// revealed to this viewer (AV-142, AV-143). A game master also holds the
/// prepared portions.
type HandoutFact =
    { Id: HandoutId
      Title: string
      Prepared: HandoutPortion list
      Shown: (HandoutPortion * Audience) list }

/// A character the table knows (`CharacterAdded` is a table-wide fact): who
/// owns it decides which one a seat spends from.
type CharacterFact =
    { Id: EntityId
      Name: string
      Owner: SeatId option }

/// An encounter's initiative order and the turn running in it (AV-037).
/// Absent under conversational order: nobody waits for a turn.
type TurnFact =
    { Encounter: EncounterId
      Order: EntityId list
      Current: EntityId option
      /// Advisory: when the package times turns.
      Deadline: System.DateTimeOffset option
      /// The narrative prompt the turn answers, when the package has one.
      Prompt: string option }

/// A nonplayer creature and the capabilities the pinned package gave it (AV-038).
type CreatureFact =
    { Id: EntityId
      Name: string
      Capabilities: CapabilityDefinition list }

/// A group whose members share the pooled resources and the group's conditions (AV-038).
type GroupFact =
    { Id: EntityId
      Name: string
      Members: EntityId list
      Pooled: string list }

/// A flag this seat raised, and the note it added later, if any (AV-066, AV-151).
type FlagFact =
    { Id: FlagId
      Kind: FrictionKind
      Note: string option }

/// What the viewer's research projections add up to (AV-068, AV-140, AV-141,
/// AV-071). Each event reaches only the seats the server admits it to, so a
/// player holds their own consent and flags and nothing of a game master's.
type ResearchFacts =
    { /// This seat's latest consent; None before it ever chose.
      Consent: ResearchConsent option
      Flags: FlagFact list
      /// The packet version of a declared blind playtest (game masters).
      Blind: string option
      Assistance: string list
      /// Observed decisions: subject and seconds, None when not observed (game masters).
      Observed: (string * int option) list
      Uncertainties: int
      /// This seat's own debrief, once the table recorded it (AV-067); one per seat.
      Debrief: string option }

/// What the viewer's authorized projections add up to. Derived only from the
/// events the server sent; nothing here is a rule (AV-061, AV-075).
type Facts =
    { RoomName: string option
      RoomState: RoomState
      AdmissionOpen: bool
      Seats: Map<SeatId, SeatInfo>
      Hand: CardCopy list
      InPlay: CardCopy list
      HandCounts: Map<SeatId, int>
      Encounter: EncounterFact option
      Rolls: RollRecord list
      /// (entity, resource) -> (now, before).
      Resources: Map<EntityId * string, int * int>
      Characters: CharacterFact list
      History: HistoryLine list
      /// Sequences the viewer knows happened but may not read.
      Hidden: int
      Windows: WindowFact list
      Offers: OfferFact list
      /// Copies moved into an offer's reserve so far, by offer: the host moves
      /// the cards before it announces the offer, the rehearsal after.
      Reserved: Map<OfferId, CardCopy list>
      Handouts: HandoutFact list
      /// The shared scene, one entry per field, latest text (AV-144).
      Scene: (SceneField * string) list
      /// The scenario the game master launched at this table, if any (AV-137).
      Launched: ScenarioRef option
      /// Rulings the game master recorded, in order (AV-132).
      Rulings: (RulingId * string) list
      /// The initiative order, when a game master set one (AV-037).
      Turn: TurnFact option
      Creatures: CreatureFact list
      Groups: GroupFact list
      /// Each entity's own active conditions (AV-038, AV-039).
      Conditions: Map<EntityId, Set<string>>
      /// What each character holds, from PossessionChanged: the game master's and the owner's to know (AV-042).
      Possessions: Map<EntityId, CardDefinitionId list>
      Items: Map<ItemId, ItemRecord>
      Handoffs: Map<HandoffId, CommittedHandoff>
      Research: ResearchFacts }

[<RequireQualifiedAccess>]
module Facts =
    let noResearch =
        { Consent = None; Flags = []; Blind = None; Assistance = []; Observed = []; Uncertainties = 0; Debrief = None }

    let empty =
        { RoomName = None
          RoomState = Open
          AdmissionOpen = true
          Seats = Map.empty
          Hand = []
          InPlay = []
          HandCounts = Map.empty
          Encounter = None
          Rolls = []
          Resources = Map.empty
          Characters = []
          History = []
          Hidden = 0
          Windows = []
          Offers = []
          Reserved = Map.empty
          Handouts = []
          Scene = []
          Launched = None
          Rulings = []
          Turn = None
          Creatures = []
          Groups = []
          Conditions = Map.empty
          Possessions = Map.empty
          Items = Map.empty
          Research = noResearch; Handoffs = Map.empty }

    let seatName (facts: Facts) (seat: SeatId) =
        match facts.Seats.TryFind seat with
        | Some info -> info.Name
        | None -> "A guest"

    /// The character a seat controls, if the table has been told of one.
    let characterOf (facts: Facts) (seat: SeatId option) =
        seat |> Option.bind (fun me -> facts.Characters |> List.tryFind (fun c -> c.Owner = Some me))

    /// Whose a resource row is: the character's, creature's or group's name when it is known.
    let ownerLabel (facts: Facts) (entity: EntityId) =
        match facts.Characters |> List.tryFind (fun c -> c.Id = entity), facts.Groups |> List.tryFind (fun g -> g.Id = entity) with
        | Some c, _ -> c.Name
        | None, Some g -> g.Name
        | None, None ->
            let (EntityId id) = entity
            seatName facts (SeatId id)

    let groupOf (facts: Facts) (entity: EntityId) =
        facts.Groups |> List.tryFind (fun g -> List.contains entity g.Members)

    /// Active conditions: the entity's own and its group's (AV-038).
    let conditionsOf (facts: Facts) (entity: EntityId) =
        let own e = facts.Conditions.TryFind e |> Option.defaultValue Set.empty
        own entity + (groupOf facts entity |> Option.map (fun g -> own g.Id) |> Option.defaultValue Set.empty)

    let isGameMaster (facts: Facts) (seat: SeatId) =
        facts.Seats.TryFind seat |> Option.exists (fun s -> Role.isGameMaster s.Roles)

    let sceneLabel (field: SceneField) =
        match field with
        | Location -> "the location"
        | People -> "who is present"
        | Pressure -> "the pressure"
        | EstablishedFact key -> $"the fact {key}"

    let private cardName (cards: CardDefinitionId -> CardDefinition option) (copy: CardCopy) =
        cards copy.Definition |> Option.map _.Name |> Option.defaultValue "a card"

    let describeFaces (result: DiceResult) =
        let faces = result.Faces |> List.map (fun f -> string f.Face) |> String.concat ", "
        let modifier = if result.Modifier = 0 then "" else sprintf " %+d" result.Modifier
        $"faces {faces}{modifier}, total {result.Total}"

    let private adjustCount (seat: SeatId) (delta: int) (counts: Map<SeatId, int>) =
        counts.Add(seat, max 0 ((counts.TryFind seat |> Option.defaultValue 0) + delta))

    let private describe (cards: CardDefinitionId -> CardDefinition option) (facts: Facts) (issuer: SeatId option) (event: RoomEvent) : string option =
        let who = issuer |> Option.map (seatName facts) |> Option.defaultValue "The table"

        match event with
        | RoomCreated(name, _, _) -> Some $"Room {name} was created."
        | SessionStarted -> Some "The session started."
        | SessionPaused _ -> Some $"{who} paused the session."
        | SessionResumed -> Some $"{who} resumed the session."
        | SessionEnded -> Some $"{who} ended the session."
        | SessionReopened -> Some $"{who} reopened the session; it is paused."
        | SeatClaimed(_, name) -> Some $"{name} took a seat."
        | AdmissionClosed -> Some $"{who} closed admission."
        | AdmissionReopened -> Some $"{who} reopened admission."
        | SeatRemoved seat -> Some $"{seatName facts seat} was removed from the table."
        | DiceRolled r ->
            let label =
                match r.Replaces with
                | Some _ -> "rerolled"
                | None -> "rolled"

            Some $"{who} {label}: {describeFaces r}."
        | RollRevealed(_, _) -> Some $"{who} revealed a roll to a wider audience."
        | OpposedResolved r ->
            let degree = r.Degree |> Option.map (fun d -> $" Degree: {d.Label}.") |> Option.defaultValue ""
            let margin = sprintf "%+d" r.Margin
            Some $"{who} compared two rolls: margin {margin}.{degree}"
        | CardMoved(copy, _, InHand seat) -> Some $"{seatName facts seat} drew {cardName cards copy}."
        | CardMoved(copy, InHand seat, InPlay) -> Some $"{seatName facts seat} played {cardName cards copy}."
        | CardMoved(copy, InHand seat, _) -> Some $"{seatName facts seat} discarded {cardName cards copy}."
        | DrawShort(seat, requested, granted, _) -> Some $"{seatName facts seat} drew {granted} of {requested} cards: the deck ran short."
        | EncounterCardRevealed(copy, _) -> Some $"{who} revealed the encounter card {cardName cards copy}."
        | EncounterStarted(_, name) -> Some $"{who} started the encounter {name}."
        | ExchangeAdvanced(_, _) -> Some $"{who} advanced the exchange."
        | EncounterEnded(_, outcome) -> Some $"The encounter ended: {outcome}."
        | ResourceAdjusted(_, resource, before, after) ->
            let change = after - before
            let direction = if change >= 0 then "up" else "down"
            Some $"{Catalogue.resourceLabel resource} is {after} (was {before}, {direction} {abs change})."
        | PossessionChanged(entity, item, held) ->
            let name = cards item |> Option.map _.Name |> Option.defaultValue "an item"
            let verb = if held then "now has" else "no longer has"
            Some $"{ownerLabel facts entity} {verb} {name}."
        | e when ItemFacts.handles e -> ItemFacts.describe cards (ownerLabel facts) event
        | DeckListSnapshotted(entity, advancement, session, _, after, revision) ->
            let copies = after |> List.sumBy _.Copies
            let (PackageId package) = revision.Package
            Some $"The deck list of {ownerLabel facts entity} was kept for {advancement}: {after.Length} cards, {copies} copies (session {session}, rules {package} revision {revision.Revision})."
        | e when HandoffFacts.handles e -> HandoffFacts.describe event
        | DeckChangeScheduled(entity, advancement, session, _, _, _) -> Some $"A deck change for {ownerLabel facts entity} ({advancement}) takes effect in session {session}."
        | DeckChangeApplied(entity, advancement, session, _, created, retired, outstanding, _) ->
            Some $"The deck of {ownerLabel facts entity} changed in session {session} ({advancement}): {created.Length} added, {retired.Length} retired, {outstanding.Length} still pending."
        | RulingRecorded(_, text) -> Some $"Ruling: {text}"
        | EventCorrected(_, explanation, _) -> Some $"Correction: {explanation}"
        | ReactionWindowOpened(_, _) -> Some $"{who} opened a reaction window on a roll."
        | ReactionSubmitted(_, seat, intent) ->
            let what =
                match intent with
                | PlayCardReaction _ -> "reacted with a card"
                | SpendResource(_, resource, amount) -> $"spent {amount} {Catalogue.resourceLabel resource}"
                | Pass -> "passed"

            Some $"{seatName facts seat} {what}."
        | ReactionWindowClosed _ -> Some "The reaction window closed."
        | ReactionWindowReopened _ -> Some "The reaction window reopened."
        | ReactionWindowResolved _ -> Some "The reaction window was resolved."
        | OfferMade(_, seat, keep, offered, _, _) -> Some $"{seatName facts seat} was offered {offered.Length} cards to keep {keep}."
        | OfferResolved(_, kept) -> Some $"{who} kept {kept.Length} of the offered cards."
        | HandoutRevealed(handout, portion, _) ->
            let title = facts.Handouts |> List.tryFind (fun h -> h.Id = handout) |> Option.map _.Title |> Option.defaultValue "a handout"
            Some $"{who} revealed part of {title}."
        | ScenarioLaunched(scenario, _) -> Some $"{who} launched the scenario {Catalogue.scenarioName scenario}."
        | SceneChanged(field, text) -> Some $"Scene: {sceneLabel field} is now {text}"
        | CreatureAdded(_, name, _) -> Some $"{who} added the creature {name}."
        | GroupFormed(_, name, members, pooled) ->
            let names = members |> List.map (ownerLabel facts) |> String.concat ", "
            let shared = if pooled.IsEmpty then "" else " They share " + (pooled |> List.map Catalogue.resourceLabel |> String.concat ", ") + "."
            Some $"{who} formed the group {name}: {names}.{shared}"
        | ConditionChanged(entity, condition, true, _) -> Some $"{ownerLabel facts entity} is now {condition}."
        | ConditionChanged(entity, condition, false, _) -> Some $"{ownerLabel facts entity} is no longer {condition}."
        | TurnOrderSet(_, order) ->
            let names = order |> List.map (ownerLabel facts) |> String.concat ", "
            Some $"{who} set the turn order: {names}."
        | TurnStarted(_, entity, _, _) -> Some $"It is {ownerLabel facts entity}'s turn."
        | TurnEnded(_, entity, _, true) -> Some $"{ownerLabel facts entity}'s turn ran out of time; {who} ended it."
        | TurnEnded(_, entity, Some narration, _) -> Some $"{ownerLabel facts entity} ended the turn: {narration}"
        | TurnEnded(_, entity, None, _) -> Some $"{ownerLabel facts entity}'s turn ended."
        | _ -> None

    let private apply (cards: CardDefinitionId -> CardDefinition option) (facts: Facts) (viewer: SeatId) (line: ProjectedEvent) (event: RoomEvent) =
        let sequence = Sequence.value line.Sequence

        let facts =
            match event with
            | RoomCreated(name, _, creator) ->
                { facts with
                    RoomName = Some name
                    Seats = facts.Seats.Add(creator, { Id = creator; Name = "Game master"; Roles = Set.singleton GameMaster; State = Occupied }) }
            | SessionStarted
            | SessionResumed -> { facts with RoomState = Active }
            | SessionReopened
            | SessionPaused _ -> { facts with RoomState = Paused }
            | SessionEnded -> { facts with RoomState = Ended }
            | SeatClaimed(seat, name) ->
                let roles = facts.Seats.TryFind seat |> Option.map _.Roles |> Option.defaultValue (Set.singleton Player)
                { facts with Seats = facts.Seats.Add(seat, { Id = seat; Name = name; Roles = roles; State = Occupied }) }
            // The creating GM's chosen name replaces the default label; the seat keeps its roles (AV-001).
            | GameMasterNamed(seat, displayName) ->
                { facts with Seats = facts.Seats |> Map.change seat (Option.map (fun s -> { s with Name = displayName })) }
            | RoleGranted(seat, role) ->
                { facts with Seats = facts.Seats |> Map.change seat (Option.map (fun s -> { s with Roles = s.Roles.Add role })) }
            | RoleRevoked(seat, role) ->
                { facts with Seats = facts.Seats |> Map.change seat (Option.map (fun s -> { s with Roles = s.Roles.Remove role })) }
            | SeatRemoved seat -> { facts with Seats = facts.Seats |> Map.change seat (Option.map (fun s -> { s with State = Removed })) }
            | AdmissionClosed -> { facts with AdmissionOpen = false }
            | AdmissionReopened -> { facts with AdmissionOpen = true }
            | DiceRolled result ->
                let record =
                    { Sequence = sequence
                      Issuer = line.Issuer
                      Audience = line.Audience |> Option.defaultValue Table
                      Result = result
                      Superseded = false }

                let earlier =
                    facts.Rolls
                    |> List.map (fun r -> if Some r.Result.Roll = result.Replaces then { r with Superseded = true } else r)

                { facts with Rolls = record :: earlier }
            | RollRevealed(roll, audience) ->
                { facts with
                    Rolls = facts.Rolls |> List.map (fun r -> if r.Result.Roll = roll then { r with Audience = Audience.widen r.Audience audience } else r) }
            | CardMoved(copy, from, destination) ->
                let hand =
                    match destination, from with
                    | InHand seat, _ when seat = viewer -> facts.Hand @ [ copy ]
                    | _, InHand seat when seat = viewer -> facts.Hand |> List.filter (fun c -> c.Id <> copy.Id)
                    | _ -> facts.Hand

                let counts =
                    match from, destination with
                    | InHand a, InHand b -> facts.HandCounts |> adjustCount a -1 |> adjustCount b 1
                    | InHand a, _ -> facts.HandCounts |> adjustCount a -1
                    | _, InHand b -> facts.HandCounts |> adjustCount b 1
                    | _ -> facts.HandCounts

                let played =
                    match destination with
                    | InPlay -> facts.InPlay @ [ copy ]
                    | _ -> facts.InPlay |> List.filter (fun c -> c.Id <> copy.Id)

                let offers =
                    match destination with
                    | Offered offer -> facts.Offers |> List.map (fun o -> if o.Id = offer then { o with Cards = o.Cards @ [ copy ] } else o)
                    | _ -> facts.Offers

                let reserved =
                    match destination with
                    | Offered offer -> facts.Reserved.Add(offer, (facts.Reserved.TryFind offer |> Option.defaultValue []) @ [ copy ])
                    | _ -> facts.Reserved

                { facts with Hand = hand; HandCounts = counts; InPlay = played; Offers = offers; Reserved = reserved }
            | DeckChangeApplied(_, _, _, _, _, retired, _, _) ->
                // A retired copy leaves the hand and play it was in (AV-148).
                let gone = retired |> List.map _.Copy.Id |> Set.ofList
                { facts with Hand = facts.Hand |> List.filter (fun c -> not (gone.Contains c.Id)); InPlay = facts.InPlay |> List.filter (fun c -> not (gone.Contains c.Id)) }
            | EncounterStarted(id, name) -> { facts with Encounter = Some { Id = id; Name = name; Exchange = 1; Card = None } }
            | EncounterCardRevealed(copy, _) ->
                { facts with Encounter = facts.Encounter |> Option.map (fun e -> { e with Card = Some copy }) }
            | ExchangeAdvanced(_, _) -> { facts with Encounter = facts.Encounter |> Option.map (fun e -> { e with Exchange = e.Exchange + 1 }) }
            | EncounterEnded(_, _) -> { facts with Encounter = None; Turn = None }
            // A creature is an entity like a character, with no owning seat: names,
            // turn order and resources find it the same way (AV-038).
            | CreatureAdded(id, name, capabilities) ->
                { facts with
                    Characters = (facts.Characters |> List.filter (fun c -> c.Id <> id)) @ [ { Id = id; Name = name; Owner = None } ]
                    Creatures = (facts.Creatures |> List.filter (fun c -> c.Id <> id)) @ [ { Id = id; Name = name; Capabilities = capabilities } ] }
            | GroupFormed(id, name, members, pooled) ->
                { facts with Groups = (facts.Groups |> List.filter (fun g -> g.Id <> id)) @ [ { Id = id; Name = name; Members = members; Pooled = pooled } ] }
            | ConditionChanged(entity, condition, active, _) ->
                let now = facts.Conditions.TryFind entity |> Option.defaultValue Set.empty
                { facts with Conditions = facts.Conditions.Add(entity, (if active then now.Add condition else now.Remove condition)) }
            | PossessionChanged(entity, item, held) ->
                let now = facts.Possessions.TryFind entity |> Option.defaultValue []
                let next = if held then now @ (if List.contains item now then [] else [ item ]) else now |> List.filter ((<>) item)
                { facts with Possessions = facts.Possessions.Add(entity, next) }
            | TurnOrderSet(encounter, order) ->
                { facts with Turn = Some { Encounter = encounter; Order = order; Current = None; Deadline = None; Prompt = None } }
            | TurnStarted(encounter, entity, deadline, prompt) ->
                { facts with
                    Turn =
                        facts.Turn
                        |> Option.filter (fun t -> t.Encounter = encounter)
                        |> Option.map (fun t -> { t with Current = Some entity; Deadline = deadline; Prompt = prompt }) }
            | TurnEnded(encounter, _, _, _) ->
                { facts with Turn = facts.Turn |> Option.map (fun t -> if t.Encounter = encounter then { t with Current = None; Deadline = None; Prompt = None } else t) }
            | CharacterAdded(id, name, owner) ->
                { facts with Characters = (facts.Characters |> List.filter (fun c -> c.Id <> id)) @ [ { Id = id; Name = name; Owner = owner } ] }
            | ResourceAdjusted(entity, resource, before, after) -> { facts with Resources = facts.Resources.Add((entity, resource), (after, before)) }
            | ReactionWindowOpened(id, subject) ->
                { facts with Windows = facts.Windows @ [ { Id = id; Subject = subject; Status = WindowCollecting; Reactions = []; Ruling = None } ] }
            | ReactionSubmitted(id, seat, intent) ->
                { facts with Windows = facts.Windows |> List.map (fun w -> if w.Id = id then { w with Reactions = w.Reactions @ [ seat, intent ] } else w) }
            | ReactionWindowClosed(id, ruling) -> { facts with Windows = facts.Windows |> List.map (fun w -> if w.Id = id then { w with Status = WindowClosed; Ruling = ruling } else w) }
            | ReactionWindowReopened(id, ruling) -> { facts with Windows = facts.Windows |> List.map (fun w -> if w.Id = id then { w with Status = WindowCollecting; Ruling = Some ruling } else w) }
            | RulingRecorded(id, text) -> { facts with Rulings = facts.Rulings @ [ id, text ] }
            | ReactionWindowResolved id -> { facts with Windows = facts.Windows |> List.map (fun w -> if w.Id = id then { w with Status = WindowSettled } else w) }
            | OfferMade(id, seat, keep, _, _, _) ->
                if seat = viewer then
                    let cards = facts.Reserved.TryFind id |> Option.defaultValue []
                    { facts with Offers = facts.Offers @ [ { Id = id; Seat = seat; Keep = keep; Cards = cards } ] }
                else
                    facts
            | OfferResolved(id, _) -> { facts with Offers = facts.Offers |> List.filter (fun o -> o.Id <> id); Reserved = facts.Reserved.Remove id }
            | HandoutPrepared h ->
                { facts with Handouts = facts.Handouts @ [ { Id = h.Id; Title = h.Title; Prepared = h.Portions; Shown = [] } ] }
            | HandoutRevealed(id, portion, audience) ->
                { facts with
                    Handouts =
                        (if facts.Handouts |> List.exists (fun h -> h.Id = id) then facts.Handouts
                         else facts.Handouts @ [ { Id = id; Title = "Handout"; Prepared = []; Shown = [] } ])
                        |> List.map (fun h ->
                            if h.Id <> id then h
                            elif h.Shown |> List.exists (fun (p, _) -> p.Id = portion.Id) then
                                { h with Shown = h.Shown |> List.map (fun (p, a) -> if p.Id = portion.Id then p, Audience.widen a audience else p, a) }
                            else { h with Shown = h.Shown @ [ portion, audience ] }) }
            | ScenarioLaunched(scenario, _) -> { facts with Launched = Some scenario }
            | SceneChanged(field, text) ->
                { facts with Scene = (facts.Scene |> List.filter (fun (f, _) -> f <> field)) @ [ field, text ] }
            | ConsentRecorded(seat, consent) when seat = viewer -> { facts with Research = { facts.Research with Consent = Some consent } }
            | FrictionFlagged(id, kind, seat, _, _) when seat = viewer ->
                { facts with Research = { facts.Research with Flags = facts.Research.Flags @ [ { Id = id; Kind = kind; Note = None } ] } }
            | FlagExplained(id, seat, note) when seat = viewer ->
                let flags = facts.Research.Flags |> List.map (fun f -> if f.Id = id then { f with Note = Some note } else f)
                { facts with Research = { facts.Research with Flags = flags } }
            | DebriefSubmitted(seat, text) when seat = viewer -> { facts with Research = { facts.Research with Debrief = Some text } }
            | BlindPlaytestDeclared packet -> { facts with Research = { facts.Research with Blind = Some packet } }
            | AuthorAssisted(_, note) -> { facts with Research = { facts.Research with Assistance = facts.Research.Assistance @ [ note ] } }
            | DecisionObserved(_, subject, seconds) ->
                { facts with Research = { facts.Research with Observed = facts.Research.Observed @ [ subject, seconds ] } }
            | UncertaintyFlagged _ -> { facts with Research = { facts.Research with Uncertainties = facts.Research.Uncertainties + 1 } }
            | _ -> facts

        let facts = { facts with Items = ItemFacts.fold line event facts.Items; Handoffs = HandoffFacts.fold event facts.Handoffs }

        match describe cards facts line.Issuer event with
        | Some text -> { facts with History = { Sequence = sequence; Text = text; Audience = line.Audience } :: facts.History }
        | None -> facts

    /// Folds the events the viewer was sent, in sequence order; card names
    /// come from `cards`, the pinned package's definitions (AV-008).
    let ofEventsWith (cards: CardDefinitionId -> CardDefinition option) (viewer: SeatId) (events: ProjectedEvent list) =
        events
        |> List.fold
            (fun facts line ->
                match line.Event with
                | Some event -> apply cards facts viewer line event
                | None -> { facts with Hidden = facts.Hidden + 1 })
            empty

    /// The same, naming cards from the practice table's reference package.
    let ofEvents (viewer: SeatId) (events: ProjectedEvent list) = ofEventsWith Catalogue.tryFind viewer events

    /// Every card definition the viewer's facts name.
    let definitions (facts: Facts) =
        let copies =
            facts.Hand @ facts.InPlay @ (facts.Encounter |> Option.bind _.Card |> Option.toList) @ (facts.Offers |> List.collect _.Cards)

        copies |> List.map _.Definition |> Set.ofList
