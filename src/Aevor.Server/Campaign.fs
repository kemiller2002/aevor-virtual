namespace Aevor.Server

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Session

/// Campaign ownership, authorized search and export (AV-081). A campaign is
/// a room and the rooms forked from it; its owner is the seat that holds the
/// GameMaster role. Archiving is ending the session and resuming is
/// reopening it (`EndSession`, `ReopenSession`); neither rewrites a value
/// already recorded, so a character's historical values stay as they were.
module CampaignEndpoints =
    let private run = Endpoints.run

    let private envelope (access: SeatAccess) (basedOn: Sequence) (command: RoomCommand) =
        { CommandId = CommandId(Guid.NewGuid())
          Room = access.Room
          Issuer = access.Seat
          CredentialGeneration = access.Generation
          BasedOn = basedOn
          Command = command }

    /// The owner hands the room to another seat: the new owner is granted
    /// first, so the room is never without a game master, then the former
    /// owner becomes a co-GM if asked and steps down. Every step is an event.
    let transfer (host: SessionHost) (ctx: HttpContext) : Task =
        Endpoints.gameMaster host ctx (fun access ->
            task {
                match! Http.body<Wire.Transfer> ctx host.Limits.RequestBytes with
                | None -> ()
                | Some request ->
                    let! state = run (Endpoints.load host access.Room)

                    let owner = state.Seats |> Map.tryFind access.Seat |> Option.exists (fun s -> s.Roles.Contains GameMaster)

                    if not owner then
                        do! Http.problem ctx 403 RejectionCode.notAuthorized "Only the room's owner can hand it over."
                    elif request.To = access.Seat then
                        do! Http.invalid ctx "Choose another seat to take over."
                    else
                        let steps =
                            [ GrantRole(request.To, GameMaster) ]
                            @ (if request.KeepAsCoGm then [ GrantRole(access.Seat, CoGameMaster) ] else [])
                            @ [ RevokeRole(access.Seat, GameMaster) ]

                        let mutable outcomes = []
                        let mutable stopped = false

                        for step in steps do
                            if not stopped then
                                let! current = run (Endpoints.load host access.Room)

                                match! run (Pipeline.execute host.Pipeline (envelope access current.Sequence step)) with
                                | Ok handled ->
                                    outcomes <- outcomes @ [ handled.Outcome ]
                                    stopped <- handled.Outcome.IsRejected
                                | Error fault ->
                                    stopped <- true
                                    outcomes <- outcomes @ [ Rejected { Code = Faults.code fault; Explanation = "The transfer stopped."; Current = Sequence.zero } ]

                        host.Monitor.Count "ownership transferred"

                        do!
                            Http.respond
                                ctx
                                (if stopped then 422 else 200)
                                ({ From = access.Seat; To = request.To; Outcomes = outcomes }: Wire.Transferred)
            })

    /// Text search over what the requesting seat may already read: the
    /// projection decides first, so a hidden event can never match.
    let search (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            let query = string ctx.Request.Query["q"]

            if String.IsNullOrWhiteSpace query || query.Length > 100 then
                do! Http.invalid ctx "Search for 1 to 100 characters."
            else
                match! Http.seat host ctx with
                | None -> ()
                | Some access ->
                    let! history = run (Reads.snapshot host.Pipeline.Checkpoints host.Pipeline.Store access)

                    match history with
                    | Error refusal -> do! Http.read ctx (Error refusal: Result<unit, ReadRefusal>)
                    | Ok snapshot ->
                        let found =
                            snapshot.View
                            |> List.filter (fun e ->
                                e.Event
                                |> Option.exists (fun event -> (Codec.encode event).Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)))
                            |> List.truncate 100

                        host.Monitor.Count "search"
                        do! Http.respond ctx 200 found
        }

    [<Literal>]
    let ExportVersion = 1

    /// The seat's own export of the room, for keeping or moving it.
    let export (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match! Http.seat host ctx with
            | None -> ()
            | Some access ->
                let! status = run (Reads.status host.Pipeline.Checkpoints host.Pipeline.Store access)
                let! history = run (Reads.snapshot host.Pipeline.Checkpoints host.Pipeline.Store access)

                match status, history with
                | Ok status, Ok snapshot ->
                    host.Monitor.Count "export"

                    do!
                        Http.respond
                            ctx
                            200
                            ({ Version = ExportVersion
                               Exported = DateTimeOffset.UtcNow
                               Status = status
                               Events = snapshot.View }
                            : Wire.CampaignExport)
                | Error refusal, _
                | _, Error refusal -> do! Http.read ctx (Error refusal: Result<unit, ReadRefusal>)
        }

    let map (host: SessionHost) (app: WebApplication) =
        let on (verb: string) (pattern: string) (handler: SessionHost -> HttpContext -> Task) =
            app.MapMethods(pattern, [ verb ], RequestDelegate(handler host)) |> ignore

        on "POST" "/api/rooms/{room}/ownership" transfer
        on "GET" "/api/rooms/{room}/search" search
        on "GET" "/api/rooms/{room}/export" export
