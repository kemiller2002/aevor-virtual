namespace Aevor.Server

open System
open System.Security.Cryptography
open System.Text
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Session
open Aevor.Table

/// Starting the next room of a campaign from a committed handoff (AV-042;
/// DF-AEVOR-2026-0017). The handoff is claimed once in its source room, which
/// fixes the target room; the target's creation, seat and initialization use
/// ids derived from (handoff, target), so a retried request after a lost
/// acknowledgement finds each step already done and never grants an item twice.
module HandoffEndpoints =
    let private run = Endpoints.run

    let private digest (text: string) = SHA256.HashData(Encoding.UTF8.GetBytes text)

    /// A command id every retry of the same step shares.
    let private commandId (step: string) (HandoffId handoff) (RoomId target) =
        CommandId(Guid(Array.sub (digest $"{step}:{handoff}:{target}") 0 16))

    let private seatFor (HandoffId handoff) (RoomId target) =
        let bytes = digest ("seat:" + handoff + ":" + target)
        SeatId("seat-" + Convert.ToHexString(Array.sub bytes 0 12).ToLowerInvariant())

    let private unavailable (ctx: HttpContext) (status: int) (message: string) =
        Http.problem ctx status RejectionCode.handoffUnavailable message

    /// A step the host runs for the room: an admission-style command with ids it chose.
    let private step (host: SessionHost) (room: RoomId) (seat: SeatId) (generation: int) (id: CommandId) (basedOn: Sequence) (command: RoomCommand) =
        async {
            let envelope =
                { CommandId = id
                  Room = room
                  Issuer = seat
                  CredentialGeneration = generation
                  BasedOn = basedOn
                  Command = command }

            match! Pipeline.admit host.Pipeline envelope with
            | Error fault -> return Error(Choice1Of2 fault)
            | Ok handled when handled.Outcome.IsAccepted ->
                host.Monitor.Committed handled.Committed
                return Ok handled
            | Ok handled -> return Error(Choice2Of2 handled.Outcome)
        }

    /// POST /api/rooms/{room}/handoffs/{handoff}/room, as a game master of the source room.
    let startRoom (host: SessionHost) (ctx: HttpContext) : Task =
        Endpoints.gameMaster host ctx (fun access ->
            task {
                let handoff = HandoffId(Http.route ctx "handoff")

                match! run (Endpoints.notCampaign host access.Room) with
                | true -> do! unavailable ctx 422 "Only the room that continues the campaign hands its characters on: not a fork, an experimental room or a practice room."
                | false ->
                    match! Http.bodyWith Wire.decodeCreateRoom ctx host.Limits.RequestBytes with
                    | None -> ()
                    | Some request when not (Creation.validName host.Limits.RoomName request.Name) ->
                        do! Http.invalid ctx $"A room name is 1 to {host.Limits.RoomName} characters."
                    | Some request when not (request.DisplayName |> Option.forall (Creation.validName host.Limits.DisplayName)) ->
                        do! Http.invalid ctx $"A display name is 1 to {host.Limits.DisplayName} characters."
                    | Some request ->
                      // The next room is pinned like any new room: the revision asked for, else the host's default (DF-AEVOR-2026-0014).
                      match Creation.resolveRules host request.Rules with
                      | Error(status, code, message) -> do! Http.problem ctx status code message
                      | Ok rules ->
                        let! source = run (Endpoints.load host access.Room)

                        match source.Handoffs |> Map.tryFind handoff with
                        | None -> do! unavailable ctx 404 "That handoff was not confirmed in this room."
                        | Some committed ->
                            // One-shot: the room that claimed it is the room it starts.
                            let target = committed.ClaimedBy |> Option.defaultWith (fun () -> RoomId(host.NewId()))
                            let retried = committed.ClaimedBy.IsSome
                            let seat = seatFor handoff target

                            let claim =
                                if retried then
                                    async { return Ok() }
                                else
                                    async {
                                        match! step host access.Room access.Seat access.Generation (commandId "claim" handoff target) source.Sequence (ClaimHandoff(handoff, target)) with
                                        | Ok _ -> return Ok()
                                        | Error e -> return Error e
                                    }

                            let start =
                                async {
                                    match! claim with
                                    | Error e -> return Error e
                                    | Ok() ->
                                        let creation = CreateRoom(request.Name, rules, request.DisplayName |> Option.map (fun n -> n.Trim()))

                                        match! step host target seat 1 (commandId "create" handoff target) Sequence.zero creation with
                                        | Error e -> return Error e
                                        | Ok created ->
                                            let after = created.Committed |> List.tryLast |> Option.map _.Sequence |> Option.defaultValue (Sequence 1L)

                                            match! step host target seat 1 (commandId "initialize" handoff target) after (InitializeFromHandoff committed.Handoff) with
                                            | Error e -> return Error e
                                            | Ok _ ->
                                                // The effects the package's policy recorded travel with the handoff; applied once (DF-AEVOR-2026-0017 v1.1.0).
                                                match source.HandoffEffects |> Map.tryFind handoff with
                                                | None -> return Ok()
                                                | Some effects ->
                                                    match! step host target seat 1 (commandId "effects" handoff target) after (ApplyHandoffEffects effects) with
                                                    | Error e -> return Error e
                                                    | Ok _ -> return Ok()
                                }

                            match! run start with
                            | Error(Choice1Of2 fault) -> do! Http.fault ctx fault
                            | Error(Choice2Of2 outcome) -> do! Http.respond ctx 422 outcome
                            | Ok() ->
                                let! credential = run (Access.issue host.Access target seat 1)
                                let! inviteId, invite = run (Access.createInvite host.Access target)
                                host.Monitor.Count(if retried then "handoff room retried" else "handoff room started")

                                do!
                                    Http.respond
                                        ctx
                                        (if retried then 200 else 201)
                                        ({ Room = target
                                           Seat = seat
                                           Credential = credential
                                           InviteId = inviteId
                                           Invite = invite
                                           Handoff = handoff
                                           Campaign = committed.Handoff.Campaign
                                           Retried = retried }
                                        : Wire.RoomFromHandoff)
            })

    /// GET /api/rooms/{room}/handoff-preview?characters=a,b: what confirming
    /// would record, computed by the same function the commit uses.
    let preview (host: SessionHost) (ctx: HttpContext) : Task =
        Endpoints.gameMaster host ctx (fun access ->
            task {
                let chosen =
                    (string ctx.Request.Query["characters"]).Split(',', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                    |> Array.map EntityId
                    |> List.ofArray

                match! run (Endpoints.notCampaign host access.Room) with
                | true -> do! unavailable ctx 422 "Only the room that continues the campaign hands its characters on."
                | false ->
                    let! state = run (Endpoints.load host access.Room)

                    match HandoffDecisions.preview host.Packages state access.Seat access.Room chosen with
                    | Ok shown -> do! Http.respond ctx 200 shown
                    | Error refusal -> do! Http.problem ctx 422 refusal.Code refusal.Explanation
            })

    let map (host: SessionHost) (app: WebApplication) =
        app.MapMethods("/api/rooms/{room}/handoffs/{handoff}/room", [ "POST" ], RequestDelegate(startRoom host)) |> ignore
        app.MapMethods("/api/rooms/{room}/handoff-preview", [ "GET" ], RequestDelegate(preview host)) |> ignore
