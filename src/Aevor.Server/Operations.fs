namespace Aevor.Server

open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Session

/// Endpoints for the operator and for version negotiation: no seat, no room.
module Operations =
    /// Operational counters (AV-078); they name no room, seat or content.
    /// Restricted in the host itself (OWNER-2026-12-01-01): with no
    /// `Aevor:Operations:MetricsToken` the endpoint does not exist (404, as for
    /// any unknown route); otherwise it needs that token as a bearer
    /// credential and answers 401 without detail to anything else.
    let metrics (host: SessionHost) (ctx: HttpContext) : Task =
        match host.MetricsToken with
        | None ->
            ctx.Response.StatusCode <- 404
            Task.CompletedTask
        | Some token ->
            match Http.bearer ctx with
            | Some presented when Http.sameSecret token presented -> Http.respond ctx 200 (host.Monitor.Snapshot())
            | _ ->
                ctx.Response.StatusCode <- 401
                ctx.Response.Headers.WWWAuthenticate <- "Bearer"
                Task.CompletedTask

    let versions (host: SessionHost) (ctx: HttpContext) : Task =
        Http.respond
            ctx
            200
            ({ Wire = Wire.WireVersion
               EventSchema = Aevor.Persistence.Schema.EventSchemaVersion
               Snapshot = Reads.SnapshotVersion
               RecoveryFile = Aevor.Persistence.RecoveryFile.Version
               Mock = host.Mock }
            : Wire.Versions)
