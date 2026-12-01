namespace Aevor.Server

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Table
open Aevor.Session
open Aevor.Research

/// Portable recovery files over HTTP (AV-130).
module RecoveryEndpoints =
    let private run = Endpoints.run
    let private gameMaster = Endpoints.gameMaster
    let private load = Endpoints.load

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

        on "POST" "/api/rooms/{room}/recovery-file" exportRecoveryFile
        on "POST" "/api/recovery-files" importRecoveryFile
