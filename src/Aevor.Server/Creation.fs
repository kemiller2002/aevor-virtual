namespace Aevor.Server

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Session
open Aevor.Research

/// Creating a room or a practice room (AV-001, AV-138). The creator becomes
/// the room's game master seat, optionally under the display name they chose
/// (WI-0061), and receives its credential and the first invite.
module Creation =
    let private run (work: Async<'T>) = Async.StartAsTask work


    let validName (limit: int) (name: string) =
        not (String.IsNullOrWhiteSpace name)
        && name.Length <= limit
        && not (name |> Seq.exists Char.IsControl)

    /// The revision a new room is pinned to, or the problem to answer before
    /// any room exists (DF-AEVOR-2026-0014). An explicit revision must be one
    /// the host can load; an omitted one is the starter default, and if that
    /// cannot be loaded the creator is told what to do instead.
    let resolveRules (host: SessionHost) (requested: PackageRevision option) : Result<PackageRevision, int * string * string> =
        let supported =
            Aevor.Rules.Presets.builtIn
            |> List.map _.Revision
            |> List.filter host.Available
            |> List.map (fun r -> let (PackageId id) = r.Package in $"{id} revision {r.Revision}")
            |> String.concat ", "

        let supported = if supported = "" then "none" else supported

        match requested with
        | Some revision when host.Available revision -> Ok revision
        | Some revision ->
            let (PackageId id) = revision.Package
            Error(400, RejectionCode.invalidInput, $"The rules {id} revision {revision.Revision} are not available on this server. Choose one of: {supported}.")
        | None ->
            match PackageConfiguration.defaultStarter () with
            | Ok revision when host.Available revision -> Ok revision
            | Ok revision ->
                let (PackageId id) = revision.Package
                Error(503, "rules-unavailable", $"The default rules ({id} revision {revision.Revision}) could not be loaded, so no room was created. Choose a supported revision explicitly ({supported}) or ask the host operator to restore them.")
            | Error problem ->
                Error(503, "rules-unavailable", $"The configured default rules could not be validated, so no room was created: {problem} Choose a supported revision explicitly ({supported}) or ask the host operator to correct the package manifest.")

    /// GET /api/starter-revisions: the revisions a new room can be created
    /// under, so the create page can offer a choice (decision 14).
    let revisions (host: SessionHost) (ctx: HttpContext) : Task =
        let choices =
            Aevor.Rules.Presets.builtIn
            |> List.filter (fun p -> host.Available p.Revision)
            |> List.map (fun p -> ({ Revision = p.Revision; Label = $"{p.Name}, revision {p.Revision.Revision}" }: Wire.StarterChoice))

        Http.respond
            ctx
            200
            ({ Default = PackageConfiguration.defaultStarter () |> Result.toOption |> Option.filter host.Available
               Revisions = choices }
            : Wire.StarterRevisions)

    let private createWith (newRoom: SessionHost -> RoomId) (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.bodyWith Wire.decodeCreateRoom ctx host.Limits.RequestBytes with
            | None -> ()
            | Some request when not (validName host.Limits.RoomName request.Name) ->
                do! Http.invalid ctx $"A room name is 1 to {host.Limits.RoomName} characters."
            | Some request when not (request.DisplayName |> Option.forall (validName host.Limits.DisplayName)) ->
                do! Http.invalid ctx $"A display name is 1 to {host.Limits.DisplayName} characters."
            | Some request ->
              match resolveRules host request.Rules with
              | Error(status, code, message) -> do! Http.problem ctx status code message
              | Ok rules ->
                let room = newRoom host
                let seat = SeatId $"seat-{host.NewId()}"

                let creation =
                    { CommandId = CommandId(Guid.NewGuid())
                      Room = room
                      Issuer = seat
                      CredentialGeneration = 1
                      BasedOn = Sequence.zero
                      Command = CreateRoom(request.Name, rules, request.DisplayName |> Option.map (fun n -> n.Trim())) }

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
