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
    let build (builder: WebApplicationBuilder) (host: SessionHost) : WebApplication =
        builder.WebHost.ConfigureKestrel(fun options -> options.Limits.MaxRequestBodySize <- Nullable host.Limits.RecoveryFileBytes)
        |> ignore

        let app = builder.Build()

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
        FamilyEndpoints.map host app
        CampaignEndpoints.map host app
        Privacy.map host app
        RoomRules.map host app
        app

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

module Program =
    [<EntryPoint>]
    let main args =
        let builder = WebApplication.CreateBuilder args
        let app = Application.build builder (Application.compose builder.Configuration)
        app.Run()
        0
