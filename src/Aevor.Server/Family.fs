namespace Aevor.Server

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Table
open Aevor.Session
open Aevor.Research

/// Forks, lineage and deletion over HTTP (AV-065, AV-149, AV-150;
/// DF-AEVOR-2026-0011, 0012).
module FamilyEndpoints =
    let private run = Endpoints.run

    /// A practice room is held in memory only (AV-138): it has no durable
    /// family, so forks, lineage and deletion see no store for it.
    let private familyOf (host: SessionHost) (room: RoomId) =
        if Practice.isPractice room then None else host.Family

    let private unavailable (ctx: HttpContext) =
        Http.problem ctx 501 "AEVOR.FAMILY.UNAVAILABLE" "Forks and deletion need the durable store."

    /// The commands that move a fork to a later rules revision, after the
    /// existing migration checks pass on the boundary state (AV-149, AV-015):
    /// the room is paused at the boundary, transitioned, and resumed if it
    /// was running. A refusal here means nothing has been created.
    let private changeRules (host: SessionHost) (access: SeatAccess) (state: TableState) (target: PackageRevision option) =
        match target with
        | None -> Ok []
        | Some revision ->
            let pause = if state.State = Active then [ PauseSession ] else []
            let resume = if state.State = Active then [ ResumeSession ] else []
            let commands = pause @ [ TransitionRules revision ] @ resume
            let decide = host.Pipeline.Decide(host.Pipeline.Context())

            // Dry run on the boundary state; the fork repeats it with real events.
            let rec dry (current: TableState) (remaining: RoomCommand list) =
                match remaining with
                | [] -> Ok commands
                | command :: rest ->
                    let envelope =
                        { CommandId = CommandId(Guid.NewGuid())
                          Room = access.Room
                          Issuer = access.Seat
                          CredentialGeneration = 1
                          BasedOn = current.Sequence
                          Command = command }

                    match decide current envelope with
                    | Error refusal -> Error refusal
                    | Ok decided ->
                        let events =
                            decided
                            |> List.mapi (fun i d ->
                                { Room = access.Room
                                  Sequence = Sequence(Sequence.value current.Sequence + int64 i + 1L)
                                  EventId = EventId(Guid.NewGuid())
                                  CausedBy = envelope.CommandId
                                  Issuer = envelope.Issuer
                                  Audience = d.Audience
                                  Event = d.Event
                                  RecordedAt = DateTimeOffset.UtcNow })

                        dry (List.fold Decider.evolve current events) rest

            dry state commands

    /// A GM forks the room at a sequence into an independent room: same
    /// history up to there, its own events, grants and invitations after.
    let fork (host: SessionHost) (ctx: HttpContext) : Task =
        Endpoints.gameMaster host ctx (fun access ->
            task {
                match familyOf host access.Room with
                | None -> do! unavailable ctx
                | Some family ->
                    match! Http.body<Wire.Fork> ctx host.Limits.RequestBytes with
                    | None -> ()
                    | Some request when String.IsNullOrWhiteSpace request.Change || request.Change.Length > 500 ->
                        do! Http.invalid ctx "Describe the experimental change in 1 to 500 characters."
                    | Some request ->
                        let! history = run (host.Pipeline.Store.ReadAfter access.Room Sequence.zero)

                        let prefix =
                            history |> List.filter (fun e -> Sequence.value e.Sequence <= Sequence.value request.At)

                        let state = Decider.fold prefix

                        let transition = request.Rules |> Option.filter (fun target -> Some target <> state.Rules)

                        match state.Rules with
                        | _ when Sequence.value request.At < 1L || state.Sequence <> request.At ->
                            do! Http.invalid ctx "Fork at a sequence this room has reached."
                        | None -> do! Http.invalid ctx "That point has no room yet."
                        | Some rules when not (host.Available rules) ->
                            do! Http.problem ctx 422 RejectionCode.invalidInput "This host cannot play the room's rules revision."
                        | Some _ when transition |> Option.exists (host.Available >> not) ->
                            do! Http.problem ctx 422 RejectionCode.invalidInput "This host cannot play that rules revision."
                        | Some rules ->
                            match changeRules host access state transition with
                            | Error refusal -> do! Http.problem ctx 422 refusal.Code refusal.Explanation
                            | Ok steps ->
                                let room = RoomId(host.NewId())

                                let lineage: Aevor.Persistence.Lineage =
                                    { Room = room
                                      Parent = access.Room
                                      Boundary = request.At
                                      Rules = rules
                                      Change = request.Change
                                      CreatedBy = access.Seat
                                      CreatedAt = DateTimeOffset.UtcNow }

                                do! run (family.Fork lineage $"{state.Name} (fork)" state)

                                let generation =
                                    state.Seats |> Map.tryFind access.Seat |> Option.map _.CredentialGeneration |> Option.defaultValue 1

                                let! credential = run (Access.issue host.Access room access.Seat generation)

                                // The changed revision is the fork's own first events, so
                                // the parent's history stays exactly as it was played.
                                let mutable based = state.Sequence
                                let mutable failed = None

                                for command in steps do
                                    if failed.IsNone then
                                        let envelope =
                                            { CommandId = CommandId(Guid.NewGuid())
                                              Room = room
                                              Issuer = access.Seat
                                              CredentialGeneration = generation
                                              BasedOn = based
                                              Command = command }

                                        match! run (Pipeline.admit host.Pipeline envelope) with
                                        | Ok handled when handled.Outcome.IsAccepted ->
                                            based <- (handled.Committed |> List.tryLast |> Option.map _.Sequence |> Option.defaultValue based)
                                        | Ok handled -> failed <- Some(Choice1Of2 handled.Outcome)
                                        | Error fault -> failed <- Some(Choice2Of2 fault)

                                match failed with
                                | Some(Choice2Of2 fault) -> do! Http.fault ctx fault
                                | Some(Choice1Of2 outcome) -> do! Http.respond ctx 422 outcome
                                | None ->
                                    let! inviteId, invite = run (Access.createInvite host.Access room)
                                    host.Monitor.Count "room forked"

                                    do!
                                        Http.respond
                                            ctx
                                            201
                                            ({ Room = room
                                               Parent = access.Room
                                               Boundary = request.At
                                               Seat = access.Seat
                                               Credential = credential
                                               InviteId = inviteId
                                               Invite = invite }
                                            : Wire.RoomForked)
            })

    let lineage (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.seat host ctx with
            | None -> ()
            | Some access ->
                match familyOf host access.Room with
                | None -> do! unavailable ctx
                | Some family ->
                    let! found = run (family.Lineage access.Room)
                    let! counts = run (family.Scope access.Room)

                    do!
                        Http.respond
                            ctx
                            200
                            ({ Room = access.Room
                               Parent = found |> Option.map _.Parent
                               Boundary = found |> Option.map _.Boundary
                               Change = found |> Option.map _.Change
                               OwnEvents = counts |> Map.tryFind "events" |> Option.defaultValue 0L }
                            : Wire.LineageView)
        }

    let private notes =
        [ "Backups are not changed; they expire on this deployment's backup retention schedule."
          "No linked identities or research datasets are stored for rooms yet."
          "Devices may keep data they already downloaded until they reconnect or are cleared." ]

    let deletionScope (host: SessionHost) (ctx: HttpContext) : Task =
        Endpoints.gameMaster host ctx (fun access ->
            task {
                match familyOf host access.Room with
                | None -> do! unavailable ctx
                | Some family ->
                    let! counts = run (family.Scope access.Room)
                    do! Http.respond ctx 200 ({ Counts = counts; Notes = notes }: Wire.DeletionScope)
            })

    /// Deletes the room after the GM confirmed exactly the scope shown.
    let delete (host: SessionHost) (ctx: HttpContext) : Task =
        Endpoints.gameMaster host ctx (fun access ->
            task {
                match familyOf host access.Room |> Option.bind (fun f -> f.Purge |> Option.map (fun p -> f, p)) with
                | None -> do! unavailable ctx
                | Some(family, purge) ->
                    match! Http.body<Wire.ConfirmDeletion> ctx host.Limits.RequestBytes with
                    | None -> ()
                    | Some confirmed ->
                        let! counts = run (family.Scope access.Room)

                        if counts <> confirmed.Counts then
                            do! Http.problem ctx 409 "AEVOR.DELETION.SCOPE_CHANGED" "The table changed since you reviewed it; review the scope again."
                        else
                            match! run (purge access.Room access.Seat) with
                            | Ok removed ->
                                host.Monitor.Count "room purged"
                                do! Http.respond ctx 200 ({ Counts = removed; Notes = notes }: Wire.DeletionScope)
                            | Error problem -> do! Http.problem ctx 409 "AEVOR.DELETION.REFUSED" problem
            })

    let map (host: SessionHost) (app: WebApplication) =
        let on (verb: string) (pattern: string) (handler: SessionHost -> HttpContext -> Task) =
            app.MapMethods(pattern, [ verb ], RequestDelegate(handler host)) |> ignore

        on "POST" "/api/rooms/{room}/forks" fork
        on "GET" "/api/rooms/{room}/lineage" lineage
        on "GET" "/api/rooms/{room}/deletion-scope" deletionScope
        on "POST" "/api/rooms/{room}/deletion" delete
