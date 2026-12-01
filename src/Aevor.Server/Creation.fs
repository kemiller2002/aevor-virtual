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

    let private createWith (newRoom: SessionHost -> RoomId) (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.bodyWith Wire.decodeCreateRoom ctx host.Limits.RequestBytes with
            | None -> ()
            | Some request when not (validName host.Limits.RoomName request.Name) ->
                do! Http.invalid ctx $"A room name is 1 to {host.Limits.RoomName} characters."
            | Some request when not (request.DisplayName |> Option.forall (validName host.Limits.DisplayName)) ->
                do! Http.invalid ctx $"A display name is 1 to {host.Limits.DisplayName} characters."
            | Some request ->
                let room = newRoom host
                let seat = SeatId $"seat-{host.NewId()}"

                let creation =
                    { CommandId = CommandId(Guid.NewGuid())
                      Room = room
                      Issuer = seat
                      CredentialGeneration = 1
                      BasedOn = Sequence.zero
                      Command = CreateRoom(request.Name, request.Rules, request.DisplayName |> Option.map (fun n -> n.Trim())) }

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
