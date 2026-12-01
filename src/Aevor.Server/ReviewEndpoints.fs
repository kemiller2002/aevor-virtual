namespace Aevor.Server

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Table
open Aevor.Session
open Aevor.Research

/// The designated reviewer's endpoints (DF-AEVOR-2026-0019 item 3). The
/// reviewer is not a seat: they hold the host's reviewer token, read only the
/// passages whose author agreed to share them for the research export, and
/// record one decision about one exact version. Nothing is redacted or edited
/// here: the reviewer approves, omits, or asks the author for a revision.
module ReviewEndpoints =
    /// One passage the reviewer may read. The author is a pseudonym.
    type Item =
        { Text: TextRef
          Version: string
          Participant: string
          Scope: ConsentScope
          Content: string
          Decided: ReviewOutcome option }

    type Decision =
        { Text: TextRef
          Version: string
          Outcome: ReviewOutcome }

    let private run = Endpoints.run

    /// Resolves the reviewer from the bearer token: 404 when the host has no
    /// reviewer, 401 with no detail for any other token.
    let private reviewer (host: SessionHost) (ctx: HttpContext) : ReviewerConfig option =
        ctx.Response.Headers["Cache-Control"] <- "no-store"

        match host.Reviewer with
        | None -> None
        | Some config ->
            match Http.bearer ctx with
            | Some presented when Http.sameSecret config.Token presented -> Some config
            | _ ->
                ctx.Response.StatusCode <- 401
                ctx.Response.Headers.WWWAuthenticate <- "Bearer"
                None

    /// No reviewer is designated: nothing can be reviewed, and no free text
    /// leaves in an export. The reason is stated, as for the export gates.
    let private unconfigured (ctx: HttpContext) =
        Http.problem
            ctx
            503
            "AEVOR.RESEARCH.REVIEWER_UNCONFIGURED"
            "No reviewer is designated on this host, so free text is not reviewed and is not exported."

    let list (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match reviewer host ctx, host.ResearchSalt with
            | None, _ when host.Reviewer.IsNone -> do! unconfigured ctx
            | None, _ -> ()
            | Some _, None ->
                do! Http.problem ctx 503 "AEVOR.RESEARCH.EXPORT_UNCONFIGURED" "Research export is not configured on this host."
            | Some _, Some salt ->
                let room = RoomId(Http.route ctx "room")

                if Practice.isPractice room then
                    do! Http.problem ctx 422 RejectionCode.invalidInput "A practice room has no research export."
                else
                    let! events = run (host.Pipeline.Store.ReadAfter room Sequence.zero)
                    let consents = Consent.latest events

                    let items =
                        Review.passages events
                        |> Review.readable consents
                        |> List.map (fun p ->
                            { Text = p.Ref
                              Version = p.Version
                              Participant = Export.pseudonym salt room p.Author
                              Scope = p.Scope
                              Content = p.Text
                              Decided = p.Decision |> Option.map _.Outcome })

                    do! Http.respond ctx 200 items
        }

    let decide (host: SessionHost) (ctx: HttpContext) : Task =
        task {
            match reviewer host ctx with
            | None when host.Reviewer.IsNone -> do! unconfigured ctx
            | None -> ()
            | Some config ->
                match! Http.body<Decision> ctx host.Limits.RequestBytes with
                | None -> ()
                | Some request ->
                    let room = RoomId(Http.route ctx "room")
                    let! state = run (Endpoints.load host room)

                    let envelope: CommandEnvelope =
                        { CommandId = CommandId(Guid.NewGuid())
                          Room = room
                          Issuer = TextReviewDecisions.reviewerIssuer
                          CredentialGeneration = 1
                          BasedOn = state.Sequence
                          Command =
                            ReviewText
                                { Text = request.Text
                                  Version = request.Version
                                  Reviewer = config.Name
                                  Scope = Review.scopeFor request.Text
                                  Outcome = request.Outcome
                                  At = (host.Pipeline.Context()).Now } }

                    match! run (Pipeline.host host.Pipeline envelope) with
                    | Error fault -> do! Http.fault ctx fault
                    | Ok handled ->
                        match handled.Outcome with
                        | Accepted _ ->
                            host.Monitor.Count "review recorded"
                            do! Http.respond ctx 200 handled.Outcome
                        | Rejected _ -> do! Http.respond ctx 422 handled.Outcome
        }

    let map (host: SessionHost) (app: WebApplication) =
        let on (verb: string) (pattern: string) (handler: SessionHost -> HttpContext -> Task) =
            app.MapMethods(pattern, [ verb ], RequestDelegate(handler host)) |> ignore

        on "GET" "/api/rooms/{room}/research-review" list
        on "POST" "/api/rooms/{room}/research-review" decide
