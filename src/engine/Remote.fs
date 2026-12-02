namespace Aevor.Engine

open System
open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.ServerWire

/// The real session server over Limen's Http effect (AV-154): create, join,
/// commands, cursor catch-up, snapshots and the outcome of a command by id.
/// Each call appends a request to the model's outbox; the answer comes back as
/// an HttpResult and is read by `onResponse`. Nothing here decides a rule: the
/// server answers, and `ClientSync` keeps the pending, unknown and confirmed
/// states (AV-046, AV-126).
[<RequireQualifiedAccess>]
module Remote =
    let private pollMs = 2000

    let private headers (model: Model) (body: bool) =
        (if body then [ "Content-Type", "application/json" ] else [])
        @ (model.Remote.Credential |> Option.map (fun c -> [ "Authorization", $"Bearer {c}" ]) |> Option.defaultValue [])

    let private ask (purpose: Purpose) (method: string) (path: string) (body: string option) (model: Model) : Model =
        let model, id = Model.mint "http" model

        { model with
            Remote = { model.Remote with InFlight = model.Remote.InFlight.Add(id, purpose) }
            Outbox = model.Outbox @ [ Http(id, method, api + path, headers model body.IsSome, body) ] }

    let private room (model: Model) = model.Sync.Cursor.Room
    let private roomPath (model: Model) = let (RoomId r) = room model in $"/rooms/{Uri.EscapeDataString r}"
    let private reading (model: Model) = model.Remote.InFlight |> Map.exists (fun _ p -> p = PRead)

    // -- Requests ------------------------------------------------------------

    /// The GM's display name travels with the room; an empty one is left out
    /// and the server labels the seat "Game master" (AV-001).
    let createRoom (name: string) (gmName: string) (model: Model) =
        let display = if gmName = "" then None else Some gmName

        // The default flow names no revision; a chosen one is sent explicitly (decision 14).
        let chosen =
            match model.Draft.Revision.Split '|' with
            | [| package; revision |] when fst (Int32.TryParse revision) -> Some { Package = PackageId package; Revision = int revision }
            | _ -> None

        let body =
            match chosen with
            | Some rules -> Codec.encode ({ Name = name; Rules = rules; DisplayName = display }: CreateRoomWithRulesBody)
            | None -> Codec.encode ({ Name = name; DisplayName = display }: CreateRoomBody)

        ask PCreate "POST" "/rooms" (Some body) model

    /// The next room of the campaign, started from a handoff this room confirmed
    /// (AV-042). Asking again after a lost answer returns the same room.
    let startFromHandoff (handoff: HandoffId) (name: string) (model: Model) =
        let (HandoffId h) = handoff
        let body: CreateRoomBody = { Name = name; DisplayName = None }
        ask PHandoffRoom "POST" $"{roomPath model}/handoffs/{Uri.EscapeDataString h}/room" (Some(Codec.encode body)) model

    /// What confirming a handoff for these characters would record (AV-042).
    let fetchHandoffPreview (characters: EntityId list) (model: Model) =
        let ids = characters |> List.map (fun (EntityId e) -> Uri.EscapeDataString e) |> String.concat ","
        ask PHandoffPreview "GET" $"{roomPath model}/handoff-preview?characters={ids}" None model

    let joinRoom (room: RoomId) (invite: string) (name: string) (model: Model) =
        let (RoomId r) = room
        let id = CommandId(Guid.NewGuid())
        let body: JoinBody = { CommandId = id; Invite = invite; DisplayName = name }
        let m = { model with Sync = ClientSync.start room; Remote = { model.Remote with Invite = Some invite } }
        ask PJoin "POST" $"/rooms/{Uri.EscapeDataString r}/join" (Some(Codec.encode body)) m

    /// One page after the cursor; only one read is in flight at a time.
    let catchUp (model: Model) =
        if reading model then
            model
        else
            let (Sequence after) = model.Sync.Cursor.After
            ask PRead "GET" $"{roomPath model}/events?after={after}&limit=200" None model

    /// The participant statement (AV-064): read once, before anyone joins.
    let fetchPrivacy (model: Model) = ask PPrivacy "GET" "/privacy" None model

    /// Whether this host is the mock table (WI-0210): read once at start; a
    /// host that does not say, or cannot be read, is simply not a mock.
    let fetchHost (model: Model) = ask PHost "GET" "/version" None model
    /// The revisions the create page offers (decision 14).
    let fetchRevisions (model: Model) = ask PRevisions "GET" "/starter-revisions" None model

    let private asking (purpose: Purpose) (model: Model) = model.Remote.InFlight |> Map.exists (fun _ p -> p = purpose)

    /// The room's pinned rules package as this seat may read it (AV-008).
    let fetchRules (model: Model) =
        if asking PRules model then model else ask PRules "GET" $"{roomPath model}/rules" None model

    /// Asks again when the table names a card the served rules do not hold (an
    /// encounter card revealed since), once per such card; and while none has
    /// arrived, after each page that brought events.
    let private rulesCurrent (brought: bool) (model: Model) =
        // A seat reads the advancement options of its own characters, so a character
        // that joins it (the scenario, a build) asks again, once per character (AV-148).
        let own =
            model.Facts.Characters
            |> List.filter (fun c -> model.Seat.IsSome && c.Owner = model.Seat)
            |> List.map (fun c -> let (EntityId id) = c.Id in CardDefinitionId $"character:{id}")
            |> Set.ofList

        let missing = Set.union (Package.missing model) own
        let fresh = Set.difference missing model.RulesAskedFor

        if not fresh.IsEmpty then
            fetchRules { model with RulesAskedFor = model.RulesAskedFor + fresh }
        elif model.Rules.IsNone && brought && model.Seat.IsSome then
            fetchRules model
        else
            model

    /// The game master's session summary (AV-067): asked for only on request.
    let fetchSummary (model: Model) =
        if asking PSummary model then model else ask PSummary "GET" $"{roomPath model}/summary" None { model with Summary = Loading }

    let private snapshot (model: Model) = ask PSnapshot "GET" $"{roomPath model}/snapshot" None model

    let private outcomeOf (id: CommandId) (model: Model) =
        let (CommandId g) = id
        ask (PAsk id) "GET" $"{roomPath model}/outcomes/{g}" None model

    let private post (id: CommandId) (command: RoomCommand) (model: Model) =
        let body: SubmitBody = { CommandId = id; BasedOn = model.Sync.Cursor.After; Command = command }
        ask (PSend id) "POST" $"{roomPath model}/commands" (Some(Codec.encode body)) model

    /// A new command under a fresh id: pending until the server answers.
    let send (label: string) (command: RoomCommand) (model: Model) =
        let id = CommandId(Guid.NewGuid())

        post
            id
            command
            { model with
                Sync = ClientSync.submitted id model.Sync
                LastCommand = Some(id, label)
                Remote = { model.Remote with Envelopes = model.Remote.Envelopes.Add(id, command) } }

    /// The next wake-up of the polling timer (AV-076): the cursor is the
    /// notification, polling only asks whether it moved.
    let schedule (model: Model) =
        if model.Remote.Polling then
            model
        else
            let model, id = Model.mint "wake" model
            { model with Remote = { model.Remote with Polling = true }; Outbox = model.Outbox @ [ Wake(id, pollMs) ] }

    let woke (model: Model) =
        let model, id = Model.mint "wake" model
        let model = { model with Outbox = model.Outbox @ [ Wake(id, pollMs) ] }
        if model.Seat.IsSome && not (reading model) then catchUp model else model

    // -- Persistence of this device's seat and its offline copy --------------

    let persistSeat (model: Model) =
        match model.Seat, model.Remote.Credential with
        | Some(SeatId seat), Some credential ->
            let model, id = Model.mint "seat-set" model
            { model with Outbox = model.Outbox @ [ StorageSet(id, seatKey (room model), $"{seat}|{credential}") ] }
        | _ -> model

    let persistOffline (model: Model) =
        match model.Seat with
        | Some seat ->
            let model, id = Model.mint "offline-set" model
            { model with Outbox = model.Outbox @ [ StorageSet(id, ClientSync.offlineKey (room model) seat, Codec.encode (ClientSync.toOffline model.Sync)) ] }
        | None -> model

    /// A cold start for a room this device was seated in: the stored seat,
    /// then its offline copy, then the server (AV-125).
    let resume (target: RoomId) (model: Model) =
        let model, id = Model.mint "seat-get" model

        { model with
            Sync = ClientSync.start target
            Rules = None
            RulesAskedFor = Set.empty
            Remote = { model.Remote with Resuming = true }
            Outbox = model.Outbox @ [ StorageGet(id, seatKey target) ] }

    let seatRead (value: string option) (model: Model) =
        match value |> Option.map (fun v -> v.Split('|', 2)) with
        | Some [| seat; credential |] ->
            let seat = SeatId seat
            let model, id = Model.mint "offline-get" model
            let seated = { model with Seat = Some seat; Remote = { model.Remote with Credential = Some credential } }
            { seated with Outbox = seated.Outbox @ [ StorageGet(id, ClientSync.offlineKey (room seated) seat) ] }
        | _ -> { model with Remote = { model.Remote with Resuming = false } }

    let offlineRead (value: string option) (model: Model) =
        let restored =
            match value |> Option.map Codec.decode<Snapshot<OfflineView>> with
            | Some(Ok record) ->
                match ClientSync.fromOffline (room model) record with
                | Ok sync -> { model with Sync = sync }
                | Error _ -> model
            | _ -> model

        // Whatever the copy said, the server is authoritative: ask it.
        catchUp (schedule (fetchRules (Play.refresh { restored with Remote = { restored.Remote with Resuming = false } })))

    // -- Answers --------------------------------------------------------------

    let private dropped (model: Model) =
        Play.refresh { model with Sync = ClientSync.disconnected model.Sync }

    /// Any answer from the server after a loss means the connection is back:
    /// resolve what is unknown by its own id, then catch up (AV-048, AV-126).
    let private connectionBack (model: Model) =
        if model.Sync.Connected then
            model
        else
            let back = { model with Sync = ClientSync.reconnected model.Sync }
            ClientSync.unresolved back.Sync |> List.fold (fun m id -> outcomeOf id m) back

    let private problemText (status: int) (body: string) =
        match Codec.decode<ProblemBody> body with
        | Ok p -> p.Message
        | Error _ -> $"The table answered {status}."

    let private withProblem (text: string) (model: Model) = { model with Problem = text }

    let private applyOutcome (id: CommandId) (outcome: CommandOutcome) (model: Model) =
        let answered = { model with Sync = ClientSync.answered id outcome model.Sync; Remote = { model.Remote with Envelopes = model.Remote.Envelopes.Remove id } }
        catchUp (Play.refresh answered)

    /// The outcome of this command id is known: apply it, whatever the status.
    let private outcomeBody (status: int) (body: string) =
        match status with
        | 200
        | 422 -> Codec.decode<CommandOutcome> body |> Result.toOption
        | _ -> None

    /// Where a joined or created seat lands: its credential kept for this
    /// device, a fresh read of the room begun.
    let private seated (room: RoomId) (seat: SeatId) (credential: string) (model: Model) =
        let m =
            { model with
                Seat = Some seat
                Sync = ClientSync.reconnected (ClientSync.start room)
                Facts = Facts.empty
                Rules = None
                RulesAskedFor = Set.empty
                Summary = NotAsked
                Announced = 0L
                Problem = ""
                Remote = { model.Remote with Credential = Some credential } }

        catchUp (schedule (fetchRules (persistSeat m)))

    let onResponse (id: string) (outcome: HttpOutcome) (model: Model) : Model =
        match model.Remote.InFlight.TryFind id with
        | None -> model
        | Some purpose ->
            let model = { model with Remote = { model.Remote with InFlight = model.Remote.InFlight.Remove id } }

            match outcome, purpose with
            // The statement is read-only and says nothing about the table's connection.
            | HttpSucceeded(200, body), PPrivacy ->
                match Codec.decode<PrivacyStatement> body with
                | Ok statement -> { model with Privacy = Some statement; PrivacyFailed = false }
                | Error _ -> { model with PrivacyFailed = true }
            | _, PPrivacy -> { model with PrivacyFailed = true }
            | HttpSucceeded(200, body), PHost ->
                match Codec.decode<HostVersion> body with
                | Ok host -> { model with Mock = host.Mock }
                | Error _ -> model
            // Nothing about the host is lost when this read is: the table's own reads say so.
            | _, PHost -> model
            | HttpSucceeded(200, body), PRevisions ->
                match Codec.decode<StarterRevisions> body with
                | Ok offered -> { model with Revisions = Some offered }
                | Error _ -> model
            // Without the list the page offers only the default, which always works.
            | _, PRevisions -> model
            | HttpSucceeded(200, body), PRules ->
                match Codec.decode<RoomRules> body with
                | Ok rules -> Play.refresh { model with Rules = Some rules }
                | Error _ -> model
            // Unread rules are asked for again after the next page with events.
            | _, PRules -> model
            // A refused or failed summary says so on its own screen; it is no loss of connection.
            | HttpSucceeded(200, body), PSummary ->
                match Codec.decode<SummaryWire.Body> body with
                | Ok summary -> { model with Summary = Loaded summary }
                | Error _ -> { model with Summary = Unavailable "The summary could not be read. Try again." }
            | HttpSucceeded(status, body), PSummary -> { model with Summary = Unavailable(problemText status body) }
            | _, PSummary -> { model with Summary = Unavailable "The table could not be reached. Try again when the connection returns." }
            // Nothing reached the server for these: say so and wait.
            | (HttpFailed _ | HttpCancelled), (PCreate | PJoin | PHandoffRoom) -> withProblem "The table could not be reached. Check your connection and try again." model
            | HttpUnknown _, (PCreate | PJoin | PHandoffRoom) -> withProblem "The table may not have answered. Check your connection and try again." model
            | HttpSucceeded(200, body), PHandoffPreview ->
                match Codec.decode<HandoffPreview> body with
                | Ok shown -> { model with HandoffPreview = Some shown }
                | Error _ -> { model with HandoffPreview = None }
            | _, PHandoffPreview -> { model with HandoffPreview = None }
            | (HttpFailed _ | HttpCancelled | HttpUnknown _), _ -> dropped model
            | HttpSucceeded(status, body), PCreate ->
                match status, Codec.decode<RoomCreatedBody> body with
                | 201, Ok created ->
                    let m = { model with Remote = { model.Remote with Invite = Some created.Invite } }
                    seated created.Room created.Seat created.Credential m
                | _ -> withProblem (problemText status body) model
            | HttpSucceeded(status, body), PHandoffRoom ->
                match status, Codec.decode<HandoffRoomBody> body with
                | (200 | 201), Ok started -> seated started.Room started.Seat started.Credential { model with Remote = { model.Remote with Invite = Some started.Invite } }
                | _ -> withProblem (problemText status body) model
            | HttpSucceeded(status, body), PJoin ->
                match Codec.decode<JoinedBody> body with
                | Ok { Seat = Some seat; Credential = Some credential; Room = joined } when status < 300 -> seated joined seat credential model
                | Ok { Seat = None } when status < 300 -> withProblem "This invitation was already used on another device. Ask the game master for a new one." model
                | _ -> withProblem (problemText status body) model
            | HttpSucceeded(status, body), PSend command ->
                match status with
                | 401
                | 403 -> withProblem "This device's seat is no longer valid at this table." { model with Sync = ClientSync.revoked model.Sync; Seat = None }
                | 503 -> dropped model
                | _ ->
                    match outcomeBody status body with
                    | Some result -> connectionBack (applyOutcome command result model)
                    | None -> { model with Sync = ClientSync.answered command (CommandOutcome.Rejected { Code = "AEVOR.INPUT.INVALID"; Explanation = problemText status body; Current = model.Sync.Cursor.After }) model.Sync } |> Play.refresh
            | HttpSucceeded(status, body), PAsk command ->
                match status with
                | 404 ->
                    // Never committed: the same id is sent again, never a new one (AV-126).
                    let undecided = { model with Sync = ClientSync.notDecided command model.Sync }

                    match model.Remote.Envelopes.TryFind command with
                    | Some cmd -> post command cmd undecided
                    | None -> undecided
                | _ ->
                    match outcomeBody status body with
                    | Some result -> applyOutcome command result model
                    | None -> dropped model
            | HttpSucceeded(status, body), PRead ->
                match status with
                | 401
                | 403 -> withProblem "This device's seat is no longer valid at this table." { model with Sync = ClientSync.revoked model.Sync; Seat = None }
                | 200 ->
                    match Codec.decode<CatchUpResponse> body with
                    | Ok page ->
                        let back = connectionBack model
                        let applied = Play.refresh { back with Sync = ClientSync.applyCatchUp page back.Sync }
                        let saved = rulesCurrent (not page.Events.IsEmpty) (if page.Events.IsEmpty then applied else persistOffline applied)

                        if page.SnapshotRequired then snapshot saved
                        elif page.Events.IsEmpty then saved
                        else catchUp saved
                    | Error _ -> dropped model
                | _ -> dropped model
            | HttpSucceeded(status, body), PSnapshot ->
                match status, Codec.decode<Snapshot<ProjectedEvent list>> body with
                | 200, Ok snap -> catchUp (Play.refresh { model with Sync = ClientSync.applySnapshot snap model.Sync })
                | _ -> dropped model
