namespace Aevor.Server

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Routing
open Aevor.Contracts
open Aevor.Session
open Aevor.Research

/// The session's HTTP surface (docs/architecture/delivery-and-sync.md). Every
/// handler authenticates the seat, then calls the pipeline or one read path;
/// none decides anything about the game.
module Endpoints =
    let run (work: Async<'T>) = Async.StartAsTask work

    let private envelope (access: SeatAccess) (id: CommandId) (basedOn: Sequence) (command: RoomCommand) =
        { CommandId = id
          Room = access.Room
          Issuer = access.Seat
          CredentialGeneration = access.Generation
          BasedOn = basedOn
          Command = command }

    let load (host: SessionHost) room =
        Checkpoints.load host.Pipeline.Checkpoints host.Pipeline.Store room

    /// Credentials follow the seat lifecycle: removal revokes them, recovery
    /// revokes the older generations (AV-004, AV-005).
    let private reactTo (host: SessionHost) (committed: EventEnvelope list) =
        async {
            host.Monitor.Committed committed

            for e in committed do
                match e.Event with
                | SeatRemoved seat -> do! host.Access.RevokeSeat e.Room seat
                | SeatRecovered(seat, generation) -> do! host.Access.RevokeBefore e.Room seat generation
                | _ -> ()
        }

    let private validName (limit: int) (name: string) =
        not (String.IsNullOrWhiteSpace name)
        && name.Length <= limit
        && not (name |> Seq.exists Char.IsControl)

    let private createWith (newRoom: SessionHost -> RoomId) (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.body<Wire.CreateRoom> ctx host.Limits.RequestBytes with
            | None -> ()
            | Some request when not (validName host.Limits.RoomName request.Name) ->
                do! Http.invalid ctx $"A room name is 1 to {host.Limits.RoomName} characters."
            | Some request ->
                let room = newRoom host
                let seat = SeatId $"seat-{host.NewId()}"

                let creation =
                    { CommandId = CommandId(Guid.NewGuid())
                      Room = room
                      Issuer = seat
                      CredentialGeneration = 1
                      BasedOn = Sequence.zero
                      Command = CreateRoom(request.Name, request.Rules, None) }

                match! run (Pipeline.admit host.Pipeline creation) with
                | Error fault -> do! Http.fault ctx fault
                | Ok handled ->
                    match handled.Outcome with
                    | Rejected _ -> do! Http.respond ctx 422 handled.Outcome
                    | Accepted _ ->
                        host.Monitor.Count "room created"
                        host.Monitor.Committed handled.Committed
                        let! credential = run (Access.issue host.Access room seat 1)
                        let! inviteId, invite = run (Access.createInvite host.Access room)

                        do!
                            Http.respond
                                ctx
                                201
                                ({ Room = room
                                   Seat = seat
                                   Credential = credential
                                   InviteId = inviteId
                                   Invite = invite
                                   Outcome = handled.Outcome }
                                : Wire.RoomCreated)
        }

    let createRoom: SessionHost -> HttpContext -> Task = createWith (fun host -> RoomId(host.NewId()))

    /// A practice room: the same room under the reserved prefix, held in
    /// memory only and never written to the durable store (AV-138).
    let createPractice: SessionHost -> HttpContext -> Task =
        createWith (fun host -> Practice.roomOf (host.NewId()))

    /// A new participant takes a new seat with an invite (AV-002, AV-003).
    /// The server chooses the seat id, so an invite can never reclaim a seat.
    let join (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            let room = RoomId(Http.route ctx "room")

            match! Http.body<Wire.Join> ctx host.Limits.RequestBytes with
            | None -> ()
            | Some request when not (validName host.Limits.DisplayName request.DisplayName) ->
                do! Http.invalid ctx $"A display name is 1 to {host.Limits.DisplayName} characters."
            | Some request ->
                match! run (Access.inviteValid host.Access room request.Invite) with
                | false -> do! Http.problem ctx 403 RejectionCode.notAuthorized "This invitation is not valid for this table."
                | true ->
                    match! run (host.Pipeline.Store.ReceiptOf request.CommandId) with
                    | Some receipt when receipt.Room = room && receipt.Outcome.IsAccepted ->
                        do!
                            Http.respond
                                ctx
                                200
                                ({ Room = room
                                   Seat = None
                                   Credential = None
                                   Outcome = receipt.Outcome }
                                : Wire.Joined)
                    | Some _ -> do! Http.invalid ctx "That command id was already used."
                    | None ->
                        let! state = run (load host room)

                        let occupied =
                            state.Seats |> Map.filter (fun _ s -> s.State <> Removed) |> Map.count

                        if state.Room.IsNone then
                            do! Http.problem ctx 404 RejectionCode.invalidInput "There is no such table."
                        elif occupied >= host.Limits.SeatsPerRoom then
                            do! Http.problem ctx 409 RejectionCode.notAuthorized "This table is full."
                        else
                            let seat = SeatId $"seat-{host.NewId()}"

                            let claim =
                                { CommandId = request.CommandId
                                  Room = room
                                  Issuer = seat
                                  CredentialGeneration = 1
                                  BasedOn = state.Sequence
                                  Command = ClaimSeat request.DisplayName }

                            match! run (Pipeline.admit host.Pipeline claim) with
                            | Error fault -> do! Http.fault ctx fault
                            | Ok handled ->
                                match handled.Outcome with
                                | Accepted _ when not handled.Committed.IsEmpty ->
                                    host.Monitor.Count "seat joined"
                                    host.Monitor.Committed handled.Committed
                                    let! credential = run (Access.issue host.Access room seat 1)

                                    do!
                                        Http.respond
                                            ctx
                                            201
                                            ({ Room = room
                                               Seat = Some seat
                                               Credential = Some credential
                                               Outcome = handled.Outcome }
                                            : Wire.Joined)
                                | outcome ->
                                    do!
                                        Http.respond
                                            ctx
                                            (match outcome with
                                             | Accepted _ -> 200
                                             | Rejected _ -> 422)
                                            ({ Room = room
                                               Seat = None
                                               Credential = None
                                               Outcome = outcome }
                                            : Wire.Joined)
        }

    let submit (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.seat host ctx with
            | None -> ()
            | Some access ->
                match! Http.body<Wire.Submit> ctx host.Limits.RequestBytes with
                | None -> ()
                | Some request ->
                    let command = envelope access request.CommandId request.BasedOn request.Command

                    match! run (Pipeline.execute host.Pipeline command) with
                    | Error fault ->
                        host.Monitor.Count $"fault {Faults.code fault}"
                        do! Http.fault ctx fault
                    | Ok handled ->
                        do! run (reactTo host handled.Committed)

                        match handled.Outcome with
                        | Accepted _ -> host.Monitor.Count "command accepted"
                        | Rejected r -> host.Monitor.Count $"command rejected {r.Code}"

                        do!
                            Http.respond
                                ctx
                                (match handled.Outcome with
                                 | Accepted _ -> 200
                                 | Rejected _ -> 422)
                                handled.Outcome
        }

    let private reading (host: SessionHost) (ctx: HttpContext) (read: SeatAccess -> Async<Result<'T, ReadRefusal>>) : Task =
        task {
            match! Http.seat host ctx with
            | None -> ()
            | Some access ->
                match! run (Faults.captureAsync host.Pipeline.Aegis "read" (read access)) with
                | Error fault ->
                    host.Monitor.Count $"fault {Faults.code fault}"
                    do! Http.fault ctx fault
                | Ok(Error NotSeated) ->
                    host.Monitor.Count "read refused not-seated"
                    do! Http.read ctx (Error NotSeated: Result<unit, ReadRefusal>)
                | Ok result ->
                    host.Monitor.Count "read"
                    do! Http.read ctx result
        }

    let events (host: SessionHost) (ctx: HttpContext) : Task =
        let after = Sequence(Http.queryInt64 ctx "after" 0L)
        let limit = int (min (Http.queryInt64 ctx "limit" (int64 host.Limits.PageSize)) 1000L)
        reading host ctx (fun access ->
            async {
                let! page = Reads.catchUp host.Pipeline.Checkpoints host.Pipeline.Store access after limit

                match page with
                | Ok p -> host.Monitor.Delivered(access.Room, p.Events |> List.map _.Sequence, DateTimeOffset.UtcNow)
                | Error _ -> ()

                return page
            })

    let snapshot (host: SessionHost) (ctx: HttpContext) : Task =
        reading host ctx (Reads.snapshot host.Pipeline.Checkpoints host.Pipeline.Store)

    let status (host: SessionHost) (ctx: HttpContext) : Task =
        reading host ctx (Reads.status host.Pipeline.Checkpoints host.Pipeline.Store)

    let outcome (host: SessionHost) (ctx: HttpContext) : Task =
        match Guid.TryParse(Http.route ctx "command") with
        | true, id -> reading host ctx (fun access -> Reads.outcome host.Pipeline.Store access (CommandId id))
        | _ -> Http.invalid ctx "A command id is a GUID."

    /// GM-only operations outside the event log: invites (AV-004).
    let gameMaster (host: SessionHost) (ctx: HttpContext) (work: SeatAccess -> Task) : Task =
        task {
            match! Http.seat host ctx with
            | None -> ()
            | Some access ->
                let! state = run (load host access.Room)

                match Pipeline.viewerOf state access.Seat with
                | Some viewer when Role.isGameMaster viewer.Roles -> do! work access
                | _ -> do! Http.problem ctx 403 RejectionCode.notAuthorized "Only a game master can do that."
        }

    let createInvite (host: SessionHost) (ctx: HttpContext) : Task =
        gameMaster host ctx (fun access ->
            task {
                let! id, secret = run (Access.createInvite host.Access access.Room)
                do! Http.respond ctx 201 ({ InviteId = id; Invite = secret }: Wire.InviteIssued)
            })

    let revokeInvite (host: SessionHost) (ctx: HttpContext) : Task =
        gameMaster host ctx (fun access ->
            task {
                match! run (host.Access.RevokeInvite access.Room (InviteId(Http.route ctx "invite"))) with
                | true -> ctx.Response.StatusCode <- 204
                | false -> do! Http.problem ctx 404 RejectionCode.invalidInput "No such open invitation."
            })

    /// GM-authorized recovery (AV-005): the RecoverSeat command, then a
    /// single-use code for the new generation.
    let authorizeRecovery (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.seat host ctx with
            | None -> ()
            | Some access ->
                match! Http.body<Wire.Submit> ctx host.Limits.RequestBytes with
                | None -> ()
                | Some request ->
                    let seat = SeatId(Http.route ctx "seat")
                    let command = envelope access request.CommandId request.BasedOn (RecoverSeat seat)

                    match! run (Pipeline.execute host.Pipeline command) with
                    | Error fault -> do! Http.fault ctx fault
                    | Ok handled ->
                        do! run (reactTo host handled.Committed)

                        let recovered =
                            handled.Committed
                            |> List.tryPick (fun e ->
                                match e.Event with
                                | SeatRecovered(s, generation) when s = seat -> Some generation
                                | _ -> None)

                        match handled.Outcome, recovered with
                        | Accepted _, Some generation ->
                            let! code = run (Access.authorizeRecovery host.Access access.Room seat generation)

                            do!
                                Http.respond
                                    ctx
                                    200
                                    ({ Seat = seat
                                       Code = Some code
                                       Outcome = handled.Outcome }
                                    : Wire.RecoveryIssued)
                        | outcome, _ ->
                            do!
                                Http.respond
                                    ctx
                                    (match outcome with
                                     | Accepted _ -> 200
                                     | Rejected _ -> 422)
                                    ({ Seat = seat
                                       Code = None
                                       Outcome = outcome }
                                    : Wire.RecoveryIssued)
        }

    let recover (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            let room = RoomId(Http.route ctx "room")

            match! Http.body<Wire.Recover> ctx host.Limits.RequestBytes with
            | None -> ()
            | Some request ->
                match! run (Access.redeemRecovery host.Access room request.Code) with
                | Some(granted, credential) ->
                    do!
                        Http.respond
                            ctx
                            200
                            ({ Room = granted.Room
                               Seat = granted.Seat
                               Credential = credential }
                            : Wire.Recovered)
                | None -> do! Http.problem ctx 403 RejectionCode.notAuthorized "This recovery code is not valid."
        }

    let private matches (query: string option) (status: RoomStatus) =
        match query with
        | Some text when not (String.IsNullOrWhiteSpace text) ->
            status.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)
        | _ -> true

    /// The GM's resumable tables (AV-122): the rooms where the presented
    /// credentials hold a game master seat, with name, state and last save.
    let resumable (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.body<Wire.Resumable> ctx host.Limits.RequestBytes with
            | None -> ()
            | Some request ->
                let! tables =
                    request.Credentials
                    |> List.truncate 50
                    |> List.map (fun token ->
                        async {
                            match! Access.authenticate host.Access token with
                            | None -> return None
                            | Some access ->
                                let! state = load host access.Room

                                match Pipeline.viewerOf state access.Seat with
                                | Some viewer when Role.isGameMaster viewer.Roles ->
                                    let! status = Reads.status host.Pipeline.Checkpoints host.Pipeline.Store access
                                    return Result.toOption status |> Option.filter (matches request.Query)
                                | _ -> return None
                        })
                    |> Async.Sequential
                    |> run

                do! Http.respond ctx 200 (tables |> Array.choose id |> List.ofArray)
        }

    /// Audience-specific replay to a sequence (AV-051).
    let replay (host: SessionHost) (ctx: HttpContext) : Task =
        let upTo = Sequence(Http.queryInt64 ctx "to" Int64.MaxValue)
        reading host ctx (fun access -> Reads.replay host.Pipeline.Checkpoints host.Pipeline.Store access upTo)

    /// The game master's summary of the session (AV-067): the requesting seat
    /// is the viewer, so only a game master receives it, only from events its
    /// audience admits, and a practice room has none.
    let summary (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.seat host ctx with
            | None -> ()
            | Some access ->
                let! state = run (load host access.Room)

                match Pipeline.viewerOf state access.Seat with
                | None -> do! Http.forbidden ctx
                | Some viewer ->
                    let! events = run (host.Pipeline.Store.ReadAfter access.Room Sequence.zero)

                    match SessionSummary.build viewer events with
                    | Ok built -> do! Http.respond ctx 200 built
                    | Error refusal when refusal.Code = RejectionCode.notAuthorized ->
                        do! Http.problem ctx 403 refusal.Code refusal.Explanation
                    | Error refusal -> do! Http.problem ctx 422 refusal.Code refusal.Explanation
        }

    /// Operational counters (AV-078); they name no room, seat or content.
    let metrics (host: SessionHost) (ctx: HttpContext) : Task = Http.respond ctx 200 (host.Monitor.Snapshot())

    let versions (_: SessionHost) (ctx: HttpContext) : Task =
        Http.respond
            ctx
            200
            ({ Wire = Wire.WireVersion
               EventSchema = Aevor.Persistence.Schema.EventSchemaVersion
               Snapshot = Reads.SnapshotVersion
               RecoveryFile = Aevor.Persistence.RecoveryFile.Version }
            : Wire.Versions)

    /// A GM exports the room's encrypted recovery file (AV-130).
    let exportRecoveryFile (host: SessionHost) (ctx: HttpContext) : Task =
        gameMaster host ctx (fun access ->
            task {
                match host.Recovery with
                | _ when Practice.isPractice access.Room -> do! Http.problem ctx 422 RejectionCode.invalidInput "A practice room is not recorded."
                | None -> do! Http.problem ctx 501 "AEVOR.RECOVERY.UNAVAILABLE" "Recovery files need the durable store."
                | Some recovery ->
                    match! Http.body<Wire.RecoveryFileRequest> ctx host.Limits.RequestBytes with
                    | None -> ()
                    | Some request ->
                        match! run (recovery.Export access.Room request.Passphrase) with
                        | Ok file -> do! Http.respond ctx 200 ({ File = file }: Wire.RecoveryFile)
                        | Error problem -> do! Http.invalid ctx problem
            })

    /// Imports a recovery file as a new room: a fresh GM credential and
    /// invitation, nothing reused from the old room's access (AV-130).
    let importRecoveryFile (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match host.Recovery with
            | None -> do! Http.problem ctx 501 "AEVOR.RECOVERY.UNAVAILABLE" "Recovery files need the durable store."
            | Some recovery ->
                match! Http.body<Wire.ImportRecoveryFile> ctx host.Limits.RecoveryFileBytes with
                | None -> ()
                | Some request ->
                    let room = RoomId(host.NewId())

                    match! run (recovery.Import room request.Passphrase request.File) with
                    | Error problem -> do! Http.problem ctx 422 RejectionCode.invalidInput problem
                    | Ok room ->
                        let! state = run (load host room)

                        let master =
                            state.Seats
                            |> Map.values
                            |> Seq.filter (fun s -> s.State <> Removed && s.Roles.Contains GameMaster)
                            |> Seq.sortBy (fun s -> s.Id)
                            |> Seq.tryHead

                        match master with
                        | None -> do! Http.problem ctx 422 RejectionCode.invalidInput "The recovered room has no game master."
                        | Some gm ->
                            let! credential = run (Access.issue host.Access room gm.Id gm.CredentialGeneration)
                            let! inviteId, invite = run (Access.createInvite host.Access room)
                            let source = Aevor.Persistence.RecoveryFile.unseal request.Passphrase request.File

                            do!
                                Http.respond
                                    ctx
                                    201
                                    ({ Room = room
                                       SourceRoom =
                                         match source with
                                         | Ok(id, _, _) -> id
                                         | Error _ -> ""
                                       Seat = gm.Id
                                       Credential = credential
                                       InviteId = inviteId
                                       Invite = invite }
                                    : Wire.RoomRecovered)
        }

    let map (host: SessionHost) (app: WebApplication) =
        let on (verb: string) (pattern: string) (handler: SessionHost -> HttpContext -> Task) =
            app.MapMethods(pattern, [ verb ], RequestDelegate(handler host)) |> ignore

        app.MapGet("/health", Func<string>(fun () -> "ok")) |> ignore
        on "POST" "/api/rooms" createRoom
        on "POST" "/api/practice" createPractice
        on "GET" "/api/rooms/{room}/summary" summary
        on "POST" "/api/resumable" resumable
        on "POST" "/api/rooms/{room}/join" join
        on "POST" "/api/rooms/{room}/recover" recover
        on "POST" "/api/rooms/{room}/commands" submit
        on "GET" "/api/rooms/{room}/events" events
        on "GET" "/api/rooms/{room}/snapshot" snapshot
        on "GET" "/api/rooms/{room}/status" status
        on "GET" "/api/rooms/{room}/outcomes/{command}" outcome
        on "POST" "/api/rooms/{room}/invites" createInvite
        on "DELETE" "/api/rooms/{room}/invites/{invite}" revokeInvite
        on "POST" "/api/rooms/{room}/seats/{seat}/recovery" authorizeRecovery
        on "GET" "/api/version" versions
        on "GET" "/api/metrics" metrics
        on "GET" "/api/rooms/{room}/replay" replay
        on "POST" "/api/rooms/{room}/recovery-file" exportRecoveryFile
        on "POST" "/api/recovery-files" importRecoveryFile
