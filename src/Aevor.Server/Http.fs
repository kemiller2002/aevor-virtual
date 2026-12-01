namespace Aevor.Server

open System
open System.IO
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Session

/// Request plumbing: bodies, bearer credentials, JSON responses and the
/// translation of faults and refusals into status codes.
module Http =
    let respond (ctx: HttpContext) (status: int) (body: 'T) : Task =
        ctx.Response.StatusCode <- status
        ctx.Response.ContentType <- "application/json; charset=utf-8"
        ctx.Response.WriteAsync(Codec.encode body)

    let problem (ctx: HttpContext) status code message =
        respond ctx status ({ Code = code; Message = message }: Wire.Problem)

    let fault (ctx: HttpContext) (fault: Aegis.Fault) =
        let code = Faults.code fault

        let message =
            if code = Faults.CommitOutcomeUnknown then
                "The outcome is unknown. Ask for the outcome of the same command id before retrying."
            else
                "The table could not be reached. Nothing was lost; try again with the same command id."

        problem ctx 503 code message

    let invalid (ctx: HttpContext) message =
        problem ctx 400 RejectionCode.invalidInput message

    let forbidden (ctx: HttpContext) =
        problem ctx 403 RejectionCode.notAuthorized "This device is not seated at this table."

    /// The request body decoded by `decode`, or None (after answering 400).
    let bodyWith<'T> (decode: string -> Result<'T, string>) (ctx: HttpContext) (limit: int64) : Task<'T option> =
        task {
            if ctx.Request.ContentLength.HasValue && ctx.Request.ContentLength.Value > limit then
                do! invalid ctx "The request is too large."
                return None
            else
                use reader = new StreamReader(ctx.Request.Body)
                let! text = reader.ReadToEndAsync()

                if int64 text.Length > limit then
                    do! invalid ctx "The request is too large."
                    return None
                else
                    match decode text with
                    | Ok value -> return Some value
                    | Error problem ->
                        do! invalid ctx problem
                        return None
        }

    /// The request body decoded with the contracts' codec.
    let body<'T> (ctx: HttpContext) (limit: int64) : Task<'T option> = bodyWith Codec.decode<'T> ctx limit

    let route (ctx: HttpContext) (name: string) =
        match ctx.Request.RouteValues.TryGetValue name with
        | true, value ->
            match value with
            | :? string as s -> s
            | _ -> ""
        | _ -> ""

    let bearer (ctx: HttpContext) =
        let header = string ctx.Request.Headers.Authorization

        if header.StartsWith("Bearer ", StringComparison.Ordinal) then
            Some(header.Substring 7)
        else
            None

    /// Whether two secrets are equal, in time that does not depend on where they
    /// differ or how long they are (both are hashed to one length first).
    let sameSecret (expected: string) (presented: string) =
        let digest (value: string) =
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes value)

        System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(digest expected, digest presented)

    /// The seat this request's credential authorizes, for the routed room.
    let seat (host: SessionHost) (ctx: HttpContext) : Task<SeatAccess option> =
        task {
            match bearer ctx with
            | None ->
                do! problem ctx 401 RejectionCode.notAuthorized "A seat credential is required."
                return None
            | Some token ->
                match! Access.authenticate host.Access token with
                | Some access when access.Room = RoomId(route ctx "room") -> return Some access
                | _ ->
                    host.Monitor.Count "access refused stale-credential"
                    do! problem ctx 401 RejectionCode.staleCredential "This device's seat credential is no longer valid."
                    return None
        }

    let read (ctx: HttpContext) (result: Result<'T, ReadRefusal>) =
        match result with
        | Ok value -> respond ctx 200 value
        | Error NotSeated -> forbidden ctx
        | Error UnknownCommand -> problem ctx 404 "AEVOR.COMMAND.UNKNOWN" "No outcome is recorded for that command."

    let queryInt64 (ctx: HttpContext) (name: string) (fallback: int64) =
        match Int64.TryParse(string ctx.Request.Query[name]) with
        | true, value when value >= 0L -> value
        | _ -> fallback
