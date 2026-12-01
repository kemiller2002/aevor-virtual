namespace Aevor.Research

open Aevor.Contracts
open Aevor.Table

/// One passage of a participant's free text as the room's events leave it:
/// its current version, who wrote it and what the reviewer last decided about
/// that exact version (DF-AEVOR-2026-0019 item 3).
type Passage =
    { Ref: TextRef
      Author: SeatId
      Scope: ConsentScope
      Text: string
      Version: string
      /// The latest decision about this version and scope, if any.
      Decision: TextReview option }

/// Recorded human review of free text. A passage reaches a research export
/// only when its current version has an `Approved` decision for the export
/// scope and its author's consent still covers it. An edit is a new version,
/// so the earlier approval stops applying. Nothing here edits or redacts.
[<RequireQualifiedAccess>]
module Review =
    /// The scope an approval must be bound to for the research export.
    let scopeFor (text: TextRef) = ResearchExportText(TextReviewDecisions.scopeOf text)

    /// Every passage with its current text, in the order first written.
    let passages (events: EventEnvelope list) : Passage list =
        let latest =
            events
            |> List.fold
                (fun (order: TextRef list, texts: Map<TextRef, SeatId * string>, decisions: Map<TextRef * string, TextReview>) e ->
                    let set r seat text =
                        (if texts.ContainsKey r then order else order @ [ r ]), texts.Add(r, (seat, text)), decisions

                    match e.Event with
                    | FlagExplained(id, seat, text) -> set (FlagExplanationText id) seat text
                    | DebriefSubmitted(seat, text) -> set (DebriefText seat) seat text
                    | TextRevised(r, seat, text) -> set r seat text
                    | DecisionObserved(seat, subject, _) -> set (ObservationText e.EventId) seat subject
                    | TextReviewed review ->
                        order, texts, decisions.Add((review.Text, review.Version), review)
                    | _ -> order, texts, decisions)
                ([], Map.empty, Map.empty)

        let order, texts, decisions = latest

        order
        |> List.map (fun r ->
            let author, text = texts[r]
            let version = TextReviewDecisions.version text

            { Ref = r
              Author = author
              Scope = TextReviewDecisions.scopeOf r
              Text = text
              Version = version
              Decision =
                decisions
                |> Map.tryFind (r, version)
                |> Option.filter (fun d -> d.Scope = scopeFor r) })

    /// Passages the reviewer may read: their author agreed to share that kind
    /// of text and to appear in the export, and the version has no decision yet
    /// or the author has since revised it. The reviewer reads nothing else.
    let readable (consents: Map<SeatId, ResearchConsent>) (passages: Passage list) =
        passages
        |> List.filter (fun p -> Consent.allows consents p.Scope p.Author && Consent.allows consents ShareInExport p.Author)

    /// The text of every passage that may leave in an export: approved at its
    /// current version and still consented to.
    let approved (consents: Map<SeatId, ResearchConsent>) (passages: Passage list) : Map<TextRef, string> =
        readable consents passages
        |> List.filter (fun p -> p.Decision |> Option.exists (fun d -> d.Outcome = Approved))
        |> List.map (fun p -> p.Ref, p.Text)
        |> Map.ofList
