namespace Aevor.Server

open System
open System.IO
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Session
open Aevor.Research

/// The export register on disk: one JSON file the custodian's host keeps in its
/// own access-controlled location (never in the repository). Each change is
/// written whole, then moved into place, under one lock.
[<RequireQualifiedAccess>]
module RegisterStore =
    let private gate = obj ()

    let load (path: string) : RegisterEntry list =
        if File.Exists path then
            match Codec.decode<RegisterEntry list> (File.ReadAllText path) with
            | Ok entries -> entries
            | Error problem -> raise (InvalidDataException $"The export register cannot be read: {problem}")
        else
            []

    let private save (path: string) (entries: RegisterEntry list) =
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath path) |> Option.ofObj |> Option.defaultValue ".") |> ignore
        let temp = path + ".tmp"
        File.WriteAllText(temp, Codec.encode entries)
        File.Move(temp, path, true)

    /// Applies `change` to the register and writes it, atomically within this process.
    let modify (path: string) (change: RegisterEntry list -> RegisterEntry list * 'T) : 'T =
        lock gate (fun () ->
            let entries, result = change (load path)
            save path entries
            result)

/// The export custodian's side of DF-AEVOR-2026-0019 item 8: the gate that keeps
/// real export off until the destination and backup lifecycle are recorded, the
/// register entry every export gets, the effect of a withdrawal on it, and the
/// custodian's endpoints.
module Custody =
    let private none = "AEVOR.RESEARCH.EXPORT_DESTINATION_UNRECORDED"

    /// A refusal naming what the custodian has not recorded yet; None when export may run.
    let gate (host: SessionHost) : string option =
        match Composition.custodyMissing host.Custody with
        | [] -> None
        | missing ->
            Some(
                "Real participant export is disabled until the export custodian records where exports are kept and how long backups last. Not yet recorded: "
                + String.concat ", " missing
                + "."
            )

    let code = none

    /// Registers a produced export: its id, custodian, creation and expiry, and who is in it.
    let register (host: SessionHost) (salt: string) (lineage: RoomLineage option) (consents: Map<SeatId, ResearchConsent>) : (string * DateTimeOffset) option =
        match host.Custody |> Option.bind _.RegisterPath, lineage with
        | Some path, Some l ->
            let now = (host.Pipeline.Context()).Now
            let id = Guid.NewGuid().ToString("N")

            let contributors =
                consents
                |> Map.filter (fun _ c -> List.contains ShareInExport c.Scopes)
                |> Map.toList
                |> List.map (fun (seat, c) -> { Key = ExportRegister.contributorKey salt l seat; Scopes = c.Scopes })

            let entry = ExportRegister.create id now (ExportLineage.family salt l) contributors
            RegisterStore.modify path (fun entries -> entries @ [ entry ], ())
            Some(id, entry.ExpiresAt)
        | Some path, None ->
            // Lineage unreadable: register the export without a family or keys; a withdrawal cannot find it.
            let now = (host.Pipeline.Context()).Now
            let id = Guid.NewGuid().ToString("N")
            RegisterStore.modify path (fun entries -> entries @ [ ExportRegister.create id now "unknown" [] ], ())
            Some(id, now + ExportRegister.retention)
        | None, _ -> None

    /// After a commit: a participant who narrowed their consent in any room of the
    /// family marks the exports they are in for deletion or regeneration.
    let withdrawn (host: SessionHost) (room: RoomId) (committed: EventEnvelope list) : Async<unit> =
        async {
            match host.Custody |> Option.bind _.RegisterPath, host.ResearchSalt with
            | Some path, Some salt ->
                for e in committed do
                    match e.Event with
                    | ConsentRecorded(seat, consent) ->
                        let! lineage =
                            async {
                                match host.Family with
                                | None -> return Some(ExportLineage.standalone room)
                                | Some family ->
                                    let! members = family.Members room
                                    return ResearchFamily.lineageOf members room
                            }

                        match lineage with
                        | Some l ->
                            let key = ExportRegister.contributorKey salt l seat
                            RegisterStore.modify path (fun entries -> ExportRegister.withdraw key consent.Scopes e.RecordedAt entries)
                            |> ignore
                        | None -> ()
                    | _ -> ()
            | _ -> ()
        }

    type Listed =
        { Entry: RegisterEntry
          /// Past its expiry and not confirmed deleted.
          Overdue: bool }

    /// The custodian's bearer token, or a refusal: 404 when none is set, 401 otherwise.
    let private custodian (host: SessionHost) (ctx: HttpContext) =
        ctx.Response.Headers["Cache-Control"] <- "no-store"

        match host.Custody |> Option.bind _.Token, host.Custody |> Option.bind _.RegisterPath with
        | Some token, Some path ->
            match Http.bearer ctx with
            | Some presented when Http.sameSecret token presented -> Some path
            | _ ->
                ctx.Response.StatusCode <- 401
                ctx.Response.Headers.WWWAuthenticate <- "Bearer"
                None
        | _ ->
            ctx.Response.StatusCode <- 404
            None

    let list (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match custodian host ctx with
            | None -> ()
            | Some path ->
                let now = (host.Pipeline.Context()).Now
                let entries = RegisterStore.load path |> List.map (fun e -> { Entry = e; Overdue = ExportRegister.overdue now e })
                do! Http.respond ctx 200 entries
        }

    let act (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match custodian host ctx with
            | None -> ()
            | Some path ->
                match! Http.body<RegisterAction> ctx host.Limits.RequestBytes with
                | None -> ()
                | Some action ->
                    let id = Http.route ctx "id"
                    let now = (host.Pipeline.Context()).Now

                    let result =
                        RegisterStore.modify path (fun entries ->
                            match entries |> List.tryFind (fun e -> e.ExportId = id) with
                            | None -> entries, Error "There is no such export"
                            | Some entry ->
                                match ExportRegister.apply now action entry with
                                | Error why -> entries, Error why
                                | Ok changed -> entries |> List.map (fun e -> if e.ExportId = id then changed else e), Ok changed)

                    match result with
                    | Ok changed -> do! Http.respond ctx 200 changed
                    | Error why when why = "There is no such export" -> do! Http.problem ctx 404 RejectionCode.invalidInput why
                    | Error why -> do! Http.problem ctx 422 RejectionCode.invalidInput why
        }

    let map (host: SessionHost) (app: WebApplication) =
        app.MapMethods("/api/research/register", [ "GET" ], RequestDelegate(list host)) |> ignore
        app.MapMethods("/api/research/register/{id}", [ "POST" ], RequestDelegate(act host)) |> ignore
