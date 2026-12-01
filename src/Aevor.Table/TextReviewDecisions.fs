namespace Aevor.Table

open System
open System.Security.Cryptography
open System.Text
open Aevor.Contracts

/// Recorded human review of free text before a research export carries it
/// (DF-AEVOR-2026-0019 item 3). An author revises their own text; the
/// designated reviewer, who is never a seat, approves, omits or asks for a
/// revised version of one exact version. Nothing is redacted automatically.
[<RequireQualifiedAccess>]
module TextReviewDecisions =
    /// The issuer of a review. A seat id is chosen by the host and never
    /// has this form, and no seat credential verifies for it, so only the
    /// host's review endpoint can produce a command from it.
    let reviewerIssuer = SeatId "host:reviewer"

    /// The version of a passage: lowercase SHA-256 hex of its UTF-8 text.
    let version (text: string) : string =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    /// The consent scope a kind of text is shared under.
    let scopeOf (text: TextRef) : ConsentScope =
        match text with
        | FlagExplanationText _ -> ShareFlags
        | DebriefText _ -> ShareDebrief
        | ObservationText _ -> ShareTiming

    /// The author and current text of a passage the room's state holds.
    /// An observed decision's subject is only in its event, so it has none here.
    let current (state: TableState) (text: TextRef) : (SeatId * string) option =
        match text with
        | FlagExplanationText id ->
            state.Flags |> Map.tryFind id |> Option.bind (fun f -> f.Explanation |> Option.map (fun t -> f.Seat, t))
        | DebriefText seat -> state.Debriefs |> Map.tryFind seat |> Option.map (fun t -> seat, t)
        | ObservationText _ -> None

    let private audienceFor (author: SeatId option) =
        match author with
        | Some seat -> SeatsAndGameMasters(set [ seat ])
        | None -> GameMasters

    /// The author revises their own passage; the revision is a new version.
    let revise (state: TableState) (issuer: SeatId) (text: TextRef) (revised: string) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ ->
            match state.Consents |> Map.tryFind issuer with
            | Some c when List.contains (scopeOf text) c.Scopes -> Ok()
            | _ -> Error(Refusal.illegal "Research recording" "this seat has not agreed to it; gameplay is not affected"))
        |> Result.bind (fun () ->
            match current state text with
            | None -> Error(Guards.invalid "There is nothing of yours to revise there.")
            | Some(author, _) when author <> issuer -> Error(Guards.refuse RejectionCode.notAuthorized "Only the author can revise this text.")
            | Some _ ->
                let trimmed = revised.Trim()

                if trimmed = "" then Error(Guards.invalid "Write something first.")
                elif trimmed.Length > ResearchDecisions.maxText then Error(Guards.invalid $"Keep it under {ResearchDecisions.maxText} characters.")
                else Ok trimmed)
        |> Result.map (fun t -> [ Guards.decided (audienceFor (Some issuer)) (TextRevised(text, issuer, t)) ])

    /// The designated reviewer's decision about one version. It must name the
    /// current version of a passage whose author's consent still covers it.
    let review (state: TableState) (issuer: SeatId) (decision: TextReview) =
        if issuer <> reviewerIssuer then
            Error(Guards.refuse RejectionCode.notAuthorized "Only the designated reviewer can review text.")
        elif String.IsNullOrWhiteSpace decision.Reviewer then
            Error(Guards.invalid "A review names its reviewer.")
        elif decision.Scope <> ResearchExportText(scopeOf decision.Text) then
            Error(Guards.invalid "A review is for the scope the text was shared under.")
        else
            match decision.Text, current state decision.Text with
            | ObservationText _, _ -> Ok [ Guards.decided GameMasters (TextReviewed decision) ]
            | _, None -> Error(Guards.invalid "That text does not exist.")
            | _, Some(author, text) ->
                let consented =
                    state.Consents |> Map.tryFind author |> Option.exists (fun c -> List.contains (scopeOf decision.Text) c.Scopes)

                if not consented then Error(Refusal.illegal "Reviewing text" "its author has not agreed to share it")
                elif version text <> decision.Version then
                    Error(Guards.refuse RejectionCode.textVersionStale "The author changed this text; read the current version.")
                else Ok [ Guards.decided (audienceFor (Some author)) (TextReviewed decision) ]
