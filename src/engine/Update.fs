namespace Aevor.Engine

open Aevor.Contracts
open Limen.Routing
open Aevor.Engine.Protocol

/// One kernel message in, the model and the requests it asks of the browser
/// out. Pure: the browser performs the effects and reports their outcomes.
[<RequireQualifiedAccess>]
module Update =
    type Step = Model * Request list

    let private pageLocation (page: PageAddress) : PageLocation =
        { Origin = page.Origin; Path = page.Path; Query = ""; Hash = "" }

    let private routed (fragment: string) =
        Location.ofBrowser Routes.mode ({ Origin = ""; Path = ""; Query = ""; Hash = fragment }: PageLocation)

    let private move (model: Model) (effect: NavigationEffect option) : Step =
        match effect with
        | None -> model, []
        | Some(NavigationEffect.Push location) ->
            let model, id = Model.mint "nav" model
            model, [ Push(id, model.Page.Path + Location.href Routes.mode location) ]
        | Some(NavigationEffect.Replace location) ->
            let model, id = Model.mint "nav" model
            model, [ Replace(id, model.Page.Path + Location.href Routes.mode location) ]

    let private persist (model: Model) : Step =
        let model, id = Model.mint "prefs-set" model
        model, [ StorageSet(id, Model.prefsKey, Model.encodePrefs model.Prefs) ]

    /// Enters the room a place names: a rehearsal table opens for any room id
    /// until the server supplies real ones.
    let private ensureRoom (model: Model) (room: RoomId) =
        match model.Server with
        | Some s when s.Room = room -> model
        | _ ->
            let server = Scripted.create room "Rehearsal table" "Marlowe"
            let sync = ClientSync.start room

            Play.deliver
                { model with
                    Server = Some server
                    Seat = None
                    Sync = ClientSync.reconnected sync
                    Facts = Facts.empty
                    Standing = Quiet
                    LastCommand = None
                    Announced = 0L
                    Problem = "" }

    let private redirect (model: Model) (place: Place) : Step =
        match Routes.refine model.Routing model.Router place with
        | Ok(router, effect) -> move { model with Router = router; Place = Ok place } effect
        | Error _ -> model, []

    let rec private settle (model: Model) : Step =
        match model.Place with
        | Ok(Join(room, invite)) ->
            if model.Practice then
                let model = ensureRoom model room
                if model.Seat.IsSome then redirect model (Room room) else model, []
            elif model.Seat.IsSome && model.Sync.Cursor.Room = room then
                redirect model (Room room)
            else
                { model with Remote = { model.Remote with Invite = invite |> Option.orElse model.Remote.Invite } }, []
        | Ok(Room room)
        | Ok(Print room) ->
            if model.Practice then
                let model = ensureRoom model room
                if model.Seat.IsSome then model, [] else redirect model (Join(room, None))
            elif model.Seat.IsSome && model.Sync.Cursor.Room = room then
                model, []
            elif model.Remote.Resuming then
                model, []
            else
                Remote.resume room model, []
        | _ -> model, []

    /// A deep link or Back/Forward: adopted, never pushed.
    let private adopt (model: Model) (fragment: string) : Step =
        let router, place, effect = Routes.adopt model.Routing model.Router (routed fragment)
        let model, requests = move { model with Router = router; Place = place } effect
        let model, more = settle model
        model, requests @ more

    let private go (place: Place) (model: Model) : Step =
        match Routes.navigate model.Routing model.Router place with
        | Ok(router, effect) ->
            let model, requests = move { model with Router = router; Place = Ok place; Problem = "" } effect
            let model, more = settle model
            model, requests @ more
        | Error _ -> { model with Problem = "That address could not be built." }, []

    let private editDraft (change: Draft -> Draft) (model: Model) : Step = { model with Draft = change model.Draft }, []

    let private trim (text: string) = text.Trim()

    // -- Actions -------------------------------------------------------------

    let private createRoom (model: Model) : Step =
        let name, gm = trim model.Draft.SessionName, trim model.Draft.GmName

        if name = "" then { model with Problem = "Name the session before creating the room." }, []
        elif gm = "" && model.Practice then { model with Problem = "Choose the display name the table will see for you." }, []
        elif not model.Practice then { model with Problem = "" } |> Remote.createRoom name gm, []
        else
            let model, id = Model.mint "table" model
            let room = RoomId id
            let server = Scripted.create room name gm
            let sync = ClientSync.start room

            let seated =
                Play.deliver
                    { model with
                        Server = Some server
                        Seat = Some Scripted.gameMasterSeat
                        Sync = ClientSync.reconnected sync
                        Announced = 0L
                        Problem = ""
                        LinkNote = ""
                        LinkText = ""
                        Standing = Settled "Room created." }

            let withNote = { seated with Standing = Settled "Room created. Copy the join link to invite players." }
            let withNote, stored = (let m, i = Model.mint "room-set" withNote in m, [ StorageSet(i, Model.roomKey room, name) ])
            let moved, requests = go (Room room) withNote
            moved, stored @ requests

    let private claimSeat (model: Model) : Step =
        let name = trim model.Draft.JoinName

        if name = "" then
            { model with Problem = "Choose a display name to take a seat." }, []
        elif not model.Practice then
            match model.Place, model.Remote.Invite with
            | Ok(Join(room, _)), Some invite -> Remote.joinRoom room invite name { model with Problem = "" }, []
            | _ -> { model with Problem = "Open the invitation link the game master sent you." }, []
        else
            let after = Play.submit "Taking a seat" (ClaimSeat name) { model with Problem = "" }

            match after.Seat, after.Sync.Submissions |> Map.toList |> List.tryPick (function | _, Refused r -> Some r | _ -> None) with
            | Some _, _ ->
                let room = after.Sync.Cursor.Room
                let m, id = Model.mint "room-set" after
                let moved, requests = go (Room room) m
                moved, StorageSet(id, Model.roomKey room, after.Facts.RoomName |> Option.defaultValue "") :: requests
            | None, Some rejection -> { after with Problem = rejection.Explanation }, []
            | None, None -> after, []

    let private copyLink (model: Model) : Step =
        match model.Place, model.Router.Current with
        | Ok(Room room), _
        | Ok(Join(room, _)), _ ->
            match Routes.format model.Routing (Join(room, (if model.Practice then None else model.Remote.Invite))) with
            | Ok location ->
                let link = Routes.share (pageLocation model.Page) location
                let model, id = Model.mint "copy" model
                { model with LinkText = link; LinkNote = "Copying the join link…" }, [ Copy(id, link) ]
            | Error _ -> { model with LinkNote = "The join link could not be built." }, []
        | _ -> model, []

    /// A command to the table: the real server, or the scripted one at a practice table.
    let private send (model: Model) (label: string) (command: RoomCommand) =
        if model.Practice then Play.submit label command model else Remote.send label command model

    let private guarded (model: Model) (label: string) (command: RoomCommand) : Step =
        match Play.blocked model with
        | Some reason -> { model with Standing = Declined reason }, []
        | None -> send model label command, []

    /// Starting a session is the one action allowed before the session is active.
    let private sendUnguarded (model: Model) (label: string) (command: RoomCommand) : Step =
        if model.Seat.IsNone || not model.Sync.Connected then { model with Standing = Declined "You are not connected to the table." }, []
        else send model label command, []

    let private audienceOf (model: Model) =
        match model.Draft.AudienceChoice, model.Seat with
        | "gm", _ -> GameMasters
        | "me", Some seat -> Seats(Set.singleton seat)
        | _ -> Table

    /// Asks the browser to move focus to a named control, for when the control
    /// that held it has just left the page (WCAG 2.4.3, AV-058).
    let private returnFocus (model: Model) (target: string) (key: string option) =
        let model, id = Model.mint "focus" model
        { model with Outbox = model.Outbox @ [ FocusOn(id, target, key) ] }

    let private rollRequest (model: Model) =
        let preset = Catalogue.tryPreset model.Draft.Preset |> Option.defaultValue Catalogue.presets.Head
        preset, { Expression = preset.Expression; Audience = audienceOf model; ManualFaces = None }

    let private deckOf (model: Model) =
        // The package's personal deck is named by its id; the table finds this seat's pile (AV-107).
        if not model.Practice then PileId "personal" else
        match model.Seat with
        | Some(SeatId seat) -> PileId $"deck-{seat}"
        | None -> PileId "deck-none"

    let private others (model: Model) (action: (Scripted -> SeatId -> CommandEnvelope) option) : Step =
        match model.Server with
        | None -> model, []
        | Some server ->
            let ada, guestId =
                match model.Rehearsal.Guest with
                | Some seat -> server, seat
                | None -> Scripted.guest server "Ada" (CommandId(System.Guid(900, 1s, 1s, Array.zeroCreate 8)))

            let served =
                match action with
                | Some make -> Scripted.submit ada (make ada guestId) |> fst
                | None -> ada

            let next = { model with Server = Some served; Rehearsal = { model.Rehearsal with Guest = Some guestId } }
            (if next.Sync.Connected then Play.deliver next else next), []

    let private lastWindow (server: Scripted) =
        server.Log
        |> List.rev
        |> List.tryPick (fun e -> match e.Event with | ReactionWindowOpened(w, _) -> Some w | _ -> None)

    /// Another seat acts, by the same command a person would send.
    let private actAs (model: Model) (seat: SeatId) (build: Scripted -> RoomCommand option) : Step =
        match model.Server with
        | None -> model, []
        | Some server ->
            match build server with
            | None -> model, []
            | Some command ->
                let envelope =
                    { CommandId = CommandId(System.Guid(2000 + server.Log.Length, 3s, 3s, Array.zeroCreate 8))
                      Room = server.Room
                      Issuer = seat
                      CredentialGeneration = 0
                      BasedOn = Sequence.zero
                      Command = command }

                let served, _ = Scripted.submit server envelope
                let next = { model with Server = Some served }
                (if next.Sync.Connected then Play.deliver next else next), []

    let private guestCommand (command: RoomCommand) (server: Scripted) (seat: SeatId) =
        { CommandId = CommandId(System.Guid(1000 + server.Log.Length, 2s, 2s, Array.zeroCreate 8))
          Room = server.Room
          Issuer = seat
          CredentialGeneration = 0
          BasedOn = Sequence.zero
          Command = command }

    let private encounterId (model: Model) = model.Facts.Encounter |> Option.map _.Id

    let private portionOf (key: string) =
        match key.Split('/', 2) with
        | [| handout; portion |] -> Some(HandoutId handout, portion)
        | _ -> None

    let private windowCommand (model: Model) (key: string option) (label: string) (command: ReactionWindowId -> RoomCommand) : Step =
        match key with
        | Some window -> guarded model label (command (ReactionWindowId window))
        | None -> model, []

    // -- Events --------------------------------------------------------------

    let private ui (model: Model) (name: string) (key: string option) (value: string) (isChecked: bool option) : Step =
        let ruling = model.Draft
        let fact label cmd = guarded model label cmd

        match name with
        | "sessionName" -> editDraft (fun d -> { d with SessionName = value }) model
        | "gmName" -> editDraft (fun d -> { d with GmName = value }) model
        | "joinName" -> editDraft (fun d -> { d with JoinName = value }) model
        | "joinCode" -> editDraft (fun d -> { d with JoinCode = value }) model
        | "rulingText" -> editDraft (fun d -> { d with Ruling = value }) model
        | "createRoom" -> createRoom model
        | "claimSeat" -> claimSeat model
        | "openJoin" ->
            if trim ruling.JoinCode = "" then { model with Problem = "Enter the room code from your invitation." }, []
            else go (Join(RoomId(trim ruling.JoinCode), None)) model
        | "copyLink" -> copyLink model
        | "selectPreset" -> editDraft (fun d -> { d with Preset = value }) model
        | "selectAudience" -> editDraft (fun d -> { d with AudienceChoice = value }) model
        | "rollDice" ->
            let preset, request = rollRequest model
            fact $"Roll {preset.Label}" (RollDice request)
        | "rerollLast" ->
            match model.Seat |> Option.bind (fun me -> model.Facts.Rolls |> List.tryFind (fun r -> r.Issuer = Some me && not r.Superseded)) with
            | Some last -> fact "Reroll" (Reroll(last.Result.Roll, { Expression = last.Result.Expression; Audience = last.Audience; ManualFaces = None }))
            | None -> model, []
        | "drawCard" -> fact "Draw a card" (DrawCards((if model.Practice then None else Some "player-draw"), deckOf model, 1))
        | "startSession" -> sendUnguarded model "Start the session" StartSession
        | "dealOpening" -> fact "Deal the opening hands" (TriggerDraws(OpeningDeal, $"opening-{model.Facts.History.Length}"))
        | "inspectCard" ->
            let chosen = key |> Option.map CardCopyId

            if model.Draft.Inspected = chosen then
                Play.releaseHeld { model with Draft = { model.Draft with Inspected = None } }, []
            else
                { model with Draft = { model.Draft with Inspected = chosen } }, []
        | "closeInspect" ->
            // Closing removes the focused Close button: focus returns to the card that was open.
            let closed = Play.releaseHeld { model with Draft = { model.Draft with Inspected = None } }
            match model.Draft.Inspected with
            | Some(CardCopyId card) -> returnFocus closed "card" (Some card), []
            | None -> closed, []
        | "playCard" ->
            match model.Draft.Inspected with
            | Some card ->
                let sent, requests = fact "Play a card" (PlayCard card)
                returnFocus (Play.releaseHeld { sent with Draft = { sent.Draft with Inspected = None } }) "draw" None, requests
            | None -> model, []
        | "discardCard" ->
            match model.Draft.Inspected with
            | Some card ->
                let sent, requests = fact "Discard a card" (DiscardCard card)
                returnFocus (Play.releaseHeld { sent with Draft = { sent.Draft with Inspected = None } }) "draw" None, requests
            | None -> model, []
        | "startEncounter" -> fact "Start the encounter" (StartEncounter "The Collapsing Gallery")
        | "revealEncounterCard" -> fact "Reveal the encounter card" (RevealEncounterCard(PileId "encounter-deck"))
        | "advanceExchange" ->
            match encounterId model with
            | Some id -> fact "Advance the exchange" (AdvanceExchange id)
            | None -> model, []
        | "endEncounter" ->
            match encounterId model with
            | Some id -> fact "End the encounter" (EndEncounter(id, "Resolved"))
            | None -> model, []
        | "recordRuling" ->
            if trim ruling.Ruling = "" then model, []
            else
                let sent, requests = fact "Record a ruling" (RecordRuling(trim ruling.Ruling))
                { sent with Draft = { sent.Draft with Ruling = "" } }, requests
        | "closeAdmission" -> fact "Close admission" CloseAdmission
        | "reopenAdmission" -> fact "Reopen admission" ReopenAdmission
        | "removeSeat" ->
            match key with
            | Some seat -> fact "Remove a seat" (RemoveSeat(SeatId seat))
            | None -> model, []
        | "pauseSession" -> fact "Pause the session" PauseSession
        | "resumeSession" -> sendUnguarded model "Resume the session" ResumeSession
        | "togglePreview" -> { model with Draft = { model.Draft with Preview = not model.Draft.Preview } }, []
        // Reaction windows (AV-131..133).
        | "openReaction" ->
            match model.Facts.Rolls |> List.tryHead with
            | Some latest -> fact "Open a reaction window" (OpenReactionWindow latest.Result.Roll)
            | None -> model, []
        | "closeRuling" -> editDraft (fun d -> { d with CloseRuling = (if value = "none" then "" else value) }) model
        | "closeWindow" ->
            // A window whose intentions compete needs the GM's ruling to settle (AV-132).
            let ruling = if model.Draft.CloseRuling = "" then None else Some(RulingId model.Draft.CloseRuling)
            let sent, requests = windowCommand model key "Close the reaction window" (fun w -> CloseReactionWindow(w, ruling))
            { sent with Draft = { sent.Draft with CloseRuling = "" } }, requests
        | "resolveWindow" -> windowCommand model key "Resolve the reaction window" ResolveReactionWindow
        | "reactPlay" ->
            match model.Draft.Inspected with
            | Some card -> windowCommand model key "React with a card" (fun w -> SubmitReaction(w, PlayCardReaction card))
            | None -> model, []
        | "reactSpend" ->
            // The spending entity is the character this seat controls, from the
            // table-wide CharacterAdded facts; never another seat's (AV-035).
            match Facts.characterOf model.Facts model.Seat with
            | Some character -> windowCommand model key "Spend Resolve" (fun w -> SubmitReaction(w, SpendResource(character.Id, Catalogue.resolveResource, 1)))
            | None -> model, []
        | "reactPass" -> windowCommand model key "Pass" (fun w -> SubmitReaction(w, Pass))
        // Offers (AV-116).
        | "offerCards" ->
            match key with
            | Some seat -> fact "Offer cards" (OfferCards($"a{model.Sequence}", "offer", SeatId seat))
            | None -> model, []
        | "toggleOfferCard" ->
            match key with
            | Some card ->
                let id = CardCopyId card
                let pick = if List.contains id model.Draft.OfferPick then model.Draft.OfferPick |> List.filter ((<>) id) else model.Draft.OfferPick @ [ id ]
                { model with Draft = { model.Draft with OfferPick = pick } }, []
            | None -> model, []
        | "confirmOffer" ->
            match model.Facts.Offers |> List.tryHead with
            | Some offer when model.Draft.OfferPick.Length = offer.Keep ->
                let sent, requests = fact "Keep the chosen cards" (KeepOffered(offer.Id, model.Draft.OfferPick))
                { sent with Draft = { sent.Draft with OfferPick = [] } }, requests
            | _ -> model, []
        // Handouts (AV-142, AV-143).
        | "handoutAudience" -> editDraft (fun d -> { d with HandoutAudience = value }) model
        | "revealPortion" ->
            match key |> Option.bind portionOf with
            | Some(handout, portion) ->
                let audience = if model.Draft.HandoutAudience = "table" then Table else SeatsAndGameMasters(Set.singleton (SeatId model.Draft.HandoutAudience))
                fact "Reveal a handout portion" (RevealHandoutPortion(handout, portion, audience))
            | None -> model, []
        | "sharePortion" ->
            match key |> Option.bind portionOf with
            | Some(handout, portion) -> fact "Share a handout portion" (ShareHandoutPortion(handout, portion, Table))
            | None -> model, []
        // The scene (AV-144): every changed field in one action.
        | "sceneLocation" -> editDraft (fun d -> { d with SceneLocation = value }) model
        | "scenePeople" -> editDraft (fun d -> { d with ScenePeople = value }) model
        | "scenePressure" -> editDraft (fun d -> { d with ScenePressure = value }) model
        | "updateScene" ->
            let d = model.Draft

            let changes =
                [ SceneField.Location, trim d.SceneLocation; SceneField.People, trim d.ScenePeople; SceneField.Pressure, trim d.ScenePressure ]
                |> List.filter (fun (_, t) -> t <> "")

            match Play.blocked model, changes with
            | Some reason, _ -> { model with Standing = Declined reason }, []
            | None, [] -> model, []
            | None, _ ->
                let sent = changes |> List.fold (fun m change -> send m "Update the scene" (UpdateScene change)) model
                { sent with Draft = { sent.Draft with SceneLocation = ""; ScenePeople = ""; ScenePressure = "" } }, []
        | "assignSlot" ->
            // The key is "slot/seat"; choosing the same pair again clears it.
            match key |> Option.map (fun k -> k.Split('/', 2)) with
            | Some [| slot; seat |] ->
                let pick = model.Draft.LaunchPick
                let next = if pick.TryFind slot = Some seat then pick.Remove slot else pick.Add(slot, seat)
                editDraft (fun d -> { d with LaunchPick = next }) model
            | _ -> model, []
        | "launchScenario" ->
            match Catalogue.scenarios |> List.tryHead with
            | None -> model, []
            | Some scenario ->
                let pick = model.Draft.LaunchPick
                match scenario.Slots |> List.filter (fun (slot, _) -> not (pick.ContainsKey slot)) with
                | [] ->
                    let assignments = scenario.Slots |> List.map (fun (slot, _) -> slot, SeatId pick.[slot])
                    // Launching happens before the session starts, like starting it.
                    let sent, requests = sendUnguarded model "Launch the scenario" (LaunchScenario(scenario.Ref, assignments))
                    { sent with Draft = { sent.Draft with LaunchPick = Map.empty } }, requests
                | missing ->
                    let names = missing |> List.map snd |> String.concat ", "
                    { model with Standing = Declined $"Choose a seat for: {names}." }, []
        | "askEndSession" -> { model with Draft = { model.Draft with ConfirmingEnd = true } }, []
        | "cancelEnd" -> { model with Draft = { model.Draft with ConfirmingEnd = false } }, []
        | "confirmEndSession" ->
            let sent, requests = sendUnguarded model "End the session" EndSession
            { sent with Draft = { sent.Draft with ConfirmingEnd = false } }, requests
        // This participant's own presentation (AV-097, AV-100, AV-056).
        | "themeChoice" ->
            let theme =
                match value with
                | "light" -> Light
                | "dark" -> Dark
                | "high" -> HighContrast
                | _ -> FollowSystem

            persist { model with Prefs = { model.Prefs with Theme = theme } }
        // A theme pack, the density and the hand view are also this participant's own (AV-103..105).
        | "packChoice" -> persist { model with Prefs = { model.Prefs with Pack = value } }
        | "densityChoice" -> persist { model with Prefs = { model.Prefs with Density = (if value = "compact" then Compact else Comfortable) } }
        | "handViewChoice" -> persist { model with Prefs = { model.Prefs with HandView = (if value = "text" then TextFirst else Illustrated) } }
        | "motionChoice" -> persist { model with Prefs = { model.Prefs with ReduceMotion = defaultArg isChecked false } }
        | "muteChoice" ->
            let muted = defaultArg isChecked false
            persist { model with Prefs = { model.Prefs with Muted = muted }; Announcement = "" }
        // The rehearsal table's controls.
        | "rehearseHold" -> { model with Rehearsal = { model.Rehearsal with Hold = true } }, []
        | "rehearseRelease" -> Play.release model, []
        | "rehearseDrop" -> Play.drop model, []
        | "rehearseReconnect" -> Play.reconnect model, []
        | "rehearseRefuseNext" -> { model with Server = model.Server |> Option.map (fun s -> { s with RefuseNext = true }) }, []
        | "rehearseJoin" -> others model None
        | "rehearseGmRolls" ->
            match model.Server with
            | None -> model, []
            | Some server ->
                let secret = RollDice { Expression = Catalogue.presets.Head.Expression; Audience = GameMasters; ManualFaces = None }
                let served, _ = Scripted.submit server (guestCommand secret server Scripted.gameMasterSeat)
                let next = { model with Server = Some served }
                (if next.Sync.Connected then Play.deliver next else next), []
        | "rehearseGmOpensWindow" ->
            // The latest roll anyone made, as the GM sees it.
            actAs model Scripted.gameMasterSeat (fun server ->
                server.Log
                |> List.rev
                |> List.tryPick (fun e -> match e.Event with | DiceRolled r -> Some r.Roll | _ -> None)
                |> Option.map OpenReactionWindow)
        | "rehearseGmClosesWindow" -> actAs model Scripted.gameMasterSeat (fun server -> lastWindow server |> Option.map (fun w -> CloseReactionWindow(w, None)))
        | "rehearseGmOffersCards" ->
            actAs model Scripted.gameMasterSeat (fun _ -> model.Seat |> Option.map (fun seat -> OfferCards($"gm{model.Sequence}", "offer", seat)))
        | "rehearseGmRevealsPortion" ->
            actAs model Scripted.gameMasterSeat (fun _ ->
                model.Seat |> Option.map (fun seat -> RevealHandoutPortion(Catalogue.handout.Id, "greeting", SeatsAndGameMasters(Set.singleton seat))))
        | "rehearseGmUpdatesScene" -> actAs model Scripted.gameMasterSeat (fun _ -> Some(UpdateScene(SceneField.Pressure, "The floor groans underfoot.")))
        | "rehearseAdaReacts" ->
            let ada = model.Rehearsal.Guest |> Option.defaultValue (SeatId "seat-1")
            actAs model ada (fun server -> lastWindow server |> Option.map (fun w -> SubmitReaction(w, Pass)))
        | "rehearseOtherRolls" ->
            others model (Some(fun s seat -> guestCommand (RollDice { Expression = Catalogue.presets.Head.Expression; Audience = Table; ManualFaces = None }) s seat))
        | "rehearseOtherDraws" ->
            others
                model
                (Some(fun s seat ->
                    let (SeatId id) = seat
                    guestCommand (DrawCards(None, PileId $"deck-{id}", 1)) s seat))
        | _ -> invalidOp $"Unknown event name: {name}"

    let private started (model: Model) =
        let model, id = Model.mint "prefs-get" model
        model, [ StorageGet(id, Model.prefsKey) ]

    /// A seated device that is still on the join or create page goes to its table.
    let private arrive (model: Model, requests: Request list) : Step =
        match model.Place, model.Seat with
        | Ok(Join _), Some _
        | Ok Create, Some _ ->
            let m, more = go (Room model.Sync.Cursor.Room) model
            m, requests @ more
        | _ -> model, requests

    /// The requests the model queued join those the step itself asked for.
    let private drain (model: Model, requests: Request list) : Step =
        { model with Outbox = [] }, requests @ model.Outbox

    let private afterStorage (model: Model) (id: string) (value: string option) : Step =
        if id.StartsWith "prefs-get" then
            { model with Prefs = value |> Option.map Model.decodePrefs |> Option.defaultValue model.Prefs }, []
        elif id.StartsWith "seat-get" then
            let m = Remote.seatRead value model

            // No seat kept for this room on this device: the join page, never a blank one.
            match m.Seat, m.Place with
            | None, Ok(Room room)
            | None, Ok(Print room) -> redirect m (Join(room, None))
            | _ -> m, []
        elif id.StartsWith "offline-get" then
            Remote.offlineRead value model, []
        else
            model, []

    let step (model: Model option) (inbound: Inbound) : Step =
        let result =
            match inbound with
            | Initialize(_, _, page, _) ->
                match Routes.define () with
                | Ok routing ->
                    let first = Model.initial routing page
                    let started, requests = started first
                    // A real table's host says what it keeps before anyone joins (AV-064).
                    let started = if started.Practice then started else Remote.fetchPrivacy started
                    let adopted, more = adopt started page.Hash
                    adopted, requests @ more
                | Error problems -> invalidOp $"The route table is invalid: %A{problems}"
            | other ->
                match model with
                | None -> invalidOp "A message arrived before Initialize."
                | Some model ->
                    match other with
                    | Event(name, key, value, isChecked) -> ui model name key (defaultArg value "") isChecked
                    | LocationChanged hash -> adopt model hash
                    | NavigationResult(_, NavigationFailed _) -> { model with Problem = "The browser could not move to that address." }, []
                    | NavigationResult _ -> model, []
                    | ClipboardResult(_, copied) ->
                        { model with
                            LinkNote = if copied then "Join link copied." else "Your browser would not copy the link. Select it below and copy it by hand." },
                        []
                    | StorageResult(id, StorageValue value) -> afterStorage model id value
                    | StorageResult(id, StorageFailed _) -> afterStorage model id None
                    | HttpResult(id, outcome) -> arrive (Remote.onResponse id outcome model, [])
                    | Woke _ -> Remote.woke model, []
                    | Focused _ -> model, []
                    | Initialize _ -> model, []

        drain result
