namespace Aevor.Server

open System
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.Logging
open System.Threading.Tasks
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Hosting
open Npgsql
open Aevor.Session
open Aevor.Persistence
open Aevor.Rules

/// The host: composition from configuration, then the endpoints.
module Application =
    /// Builds the application over a composed session host. Request bodies
    /// are bounded (AV-062); no request or header logging is enabled, so a
    /// bearer credential never reaches a log (AV-063).
    let buildWith (builder: WebApplicationBuilder) (host: SessionHost) (mock: MockTable option) : WebApplication =
        builder.WebHost.ConfigureKestrel(fun options -> options.Limits.MaxRequestBodySize <- Nullable host.Limits.RecoveryFileBytes)
        |> ignore

        let app = builder.Build()

        // The mock table (WI-0210): its address, then its faults at the
        // transport boundary, ahead of the page and the real endpoints. Absent
        // on every host that does not set Aevor:Mock.
        mock
        |> Option.iter (fun table ->
            app.Use(fun (ctx: HttpContext) (next: RequestDelegate) ->
                task {
                    let! launched = MockEndpoints.launch table ctx

                    if not launched then
                        do! MockFaults.around (MockEndpoints.rejection table) ctx (fun () -> next.Invoke ctx)
                }
                :> Task)
            |> ignore)

        // One origin for the page and /api (WI-0062): when a deployment points
        // Aevor:Site:Root at the built static client, this host serves it, so
        // no cross-origin surface (CORS) exists. Unset, the host serves only
        // the API, as the browser suites expect.
        match builder.Configuration["Aevor:Site:Root"] with
        | null
        | "" -> ()
        | root ->
            let files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(IO.Path.GetFullPath root)
            app.UseDefaultFiles(DefaultFilesOptions(FileProvider = files)) |> ignore
            app.UseStaticFiles(StaticFileOptions(FileProvider = files)) |> ignore

        // Programming defects stay fail-loud (Aegis re-raises them), but the
        // exception's message never reaches the device or the log: it can hold
        // private gameplay content (AV-061, AV-078). Only its type is logged.
        let logger = app.Logger

        app.Use(fun (ctx: HttpContext) (next: RequestDelegate) ->
            task {
                let wire = string ctx.Request.Headers[Wire.WireHeader]

                try
                    if wire <> "" && wire <> string Wire.WireVersion then
                        do!
                            Http.problem
                                ctx
                                426
                                "AEVOR.CLIENT.INCOMPATIBLE"
                                $"This table speaks version {Wire.WireVersion}; reload the app to update it. Nothing was sent."
                    else
                        do! next.Invoke ctx
                with ex ->
                    logger.LogError("Unhandled {Type} on {Method} {Route}", ex.GetType().FullName, ctx.Request.Method, ctx.Request.Path.Value)

                    if not ctx.Response.HasStarted then
                        do! Http.problem ctx 500 Faults.Unexpected "Something went wrong at the table host. Your committed actions are safe."
            }
            :> Task)
        |> ignore

        Endpoints.map host app
        mock |> Option.iter (fun table -> MockEndpoints.map table app)
        FamilyEndpoints.map host app
        CampaignEndpoints.map host app
        Privacy.map host app
        RoomRules.map host app
        app

    let build (builder: WebApplicationBuilder) (host: SessionHost) : WebApplication = buildWith builder host None

    /// `Aevor:Database` (environment AEVOR__DATABASE) is the PostgreSQL
    /// connection string. `Aevor:Store=memory` runs an isolated in-memory
    /// table, for local practice only: it is lost on restart (AV-138).
    let compose (configuration: IConfiguration) : SessionHost =
        let aegis = Faults.configure [ Aegis.Sinks.noOp ]
        let now () = DateTimeOffset.UtcNow

        let setting (key: string) =
            match configuration[key] with
            | null -> ""
            | value -> value

        let host =
            match setting "Aevor:Store", setting "Aevor:Database" with
            | "memory", _ ->
                Composition.production (InMemoryEventStore.create now) (Checkpoints.inMemory ()) (InMemoryAccessStore.create ()) aegis
            | _, connection when connection <> "" ->
                let source = NpgsqlDataSource.Create connection

                let purger =
                    match setting "Aevor:PurgeDatabase" with
                    | "" -> None
                    | purge -> Some(NpgsqlDataSource.Create purge)

                let host =
                    // Practice rooms (AV-138) are kept in memory beside the durable
                    // stores and never reach PostgreSQL.
                    Composition.production
                        (PracticeRouting.events (InMemoryEventStore.create now) (Lineage.store source (PostgresEventStore.create source now)))
                        (PracticeRouting.checkpoints (Checkpoints.inMemory ()) (PostgresCheckpoints.create source now))
                        (PracticeRouting.access (InMemoryAccessStore.create ()) (PostgresAccessStore.create source now))
                        aegis

                { host with
                    Recovery = Some(Recovery.port source (Presets.find >> Option.isSome))
                    Family = Some(Family.port source purger) }
            | _ -> invalidOp "Set Aevor:Database (AEVOR__DATABASE) to the PostgreSQL connection string, or Aevor:Store=memory for practice."

        { host with
            Limits = Composition.limitsFrom setting
            ResearchSalt = Composition.researchSaltFrom (setting "Aevor:Research:ExportSalt") }

    /// Readiness (WI-0062): the database answers and the schema is migrated.
    /// `/health` only says the process is up; this says it can serve a table.
    /// Fixed text, so a driver message never reaches a probe.
    let ready (configuration: IConfiguration) : unit -> Task<bool> =
        let setting key =
            match configuration[key] with
            | null -> ""
            | value -> value

        match setting "Aevor:Store", setting "Aevor:Database" with
        | "memory", _ -> fun () -> Task.FromResult true
        | _, connection when connection <> "" ->
            let source = NpgsqlDataSource.Create connection

            fun () ->
                task {
                    try
                        use! conn = source.OpenConnectionAsync()
                        use cmd = new NpgsqlCommand("SELECT to_regclass('aevor.room') IS NOT NULL", conn)
                        let! present = cmd.ExecuteScalarAsync()
                        return present = box true
                    with _ ->
                        return false
                }
        | _ -> fun () -> Task.FromResult false

module Program =
    /// EX_CONFIG: the host was started without usable configuration.
    [<Literal>]
    let MisconfiguredExit = 78

    [<EntryPoint>]
    let main args =
        let builder = WebApplication.CreateBuilder args
        let configuration = builder.Configuration

        let setting key =
            match configuration[key] with
            | null -> ""
            | value -> value

        match Settings.problems setting with
        | [] ->
            let mock = if Settings.mockOn setting then Some(MockTable(Faults.configure [ Aegis.Sinks.noOp ])) else None

            let host =
                match mock with
                | Some table -> table.Host
                | None -> Application.compose configuration

            let app = Application.buildWith builder host mock
            let ready = Application.ready configuration

            app.MapGet(
                "/health/ready",
                Func<Task<IResult>>(fun () ->
                    task {
                        let! ok = ready ()
                        return if ok then Results.Text "ready" else Results.Text("not ready", statusCode = 503)
                    })
            )
            |> ignore

            app.Run()
            0
        | problems ->
            problems |> List.iter (fun problem -> eprintfn "Aevor cannot start: %s." problem)
            MisconfiguredExit
