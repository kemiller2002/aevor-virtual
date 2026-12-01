namespace Aevor.Engine

open Aevor.Contracts

/// A flag this seat raised, and the note it added later, if any (AV-066, AV-151).
type FlagFact =
    { Id: FlagId
      Kind: FrictionKind
      Note: string option }

/// What the viewer's research projections add up to (AV-068, AV-140, AV-141,
/// AV-071). Each event reaches only the seats the server admits it to, so a
/// player holds their own consent and flags and nothing of a game master's.
type ResearchFacts =
    { /// This seat's latest consent; None before it ever chose.
      Consent: ResearchConsent option
      Flags: FlagFact list
      /// The packet version of a declared blind playtest (game masters).
      Blind: string option
      Assistance: string list
      /// Observed decisions: subject and seconds, None when not observed (game masters).
      Observed: (string * int option) list
      Uncertainties: int
      /// This seat's own debrief, once the table recorded it (AV-067); one per seat.
      Debrief: string option
      /// The reviewer's latest decision about each of this seat's own passages,
      /// kept only until the words are changed (DF-AEVOR-2026-0019 item 3).
      Reviews: Map<TextRef, ReviewOutcome> }

[<RequireQualifiedAccess>]
module ResearchFacts =
    let none =
        { Consent = None; Flags = []; Blind = None; Assistance = []; Observed = []; Uncertainties = 0; Debrief = None; Reviews = Map.empty }

    /// The words this seat wrote that a review can concern: a note it added to
    /// one of its own flags, or its own debrief. Anything else is not its own.
    let private owns (viewer: SeatId) (facts: ResearchFacts) (text: TextRef) =
        match text with
        | FlagExplanationText id -> facts.Flags |> List.exists (fun f -> f.Id = id)
        | DebriefText seat -> seat = viewer
        | ObservationText _ -> false

    let private withText (text: TextRef) (words: string) (facts: ResearchFacts) =
        match text with
        | FlagExplanationText id ->
            { facts with Flags = facts.Flags |> List.map (fun f -> if f.Id = id then { f with Note = Some words } else f) }
        | DebriefText _ -> { facts with Debrief = Some words }
        | ObservationText _ -> facts

    /// Folds the events that carry this seat's own words and the reviewer's
    /// decisions about them (DF-AEVOR-2026-0019 item 3). A review stands only
    /// until the words change: a later write of the same text, which is a new
    /// version, clears it, exactly as the host stops counting the approval.
    let fold (viewer: SeatId) (event: RoomEvent) (facts: ResearchFacts) : ResearchFacts =
        match event with
        | FlagExplained(id, seat, note) when seat = viewer ->
            let text = FlagExplanationText id
            { withText text note facts with Reviews = facts.Reviews.Remove text }
        | DebriefSubmitted(seat, text) when seat = viewer ->
            { withText (DebriefText seat) text facts with Reviews = facts.Reviews.Remove(DebriefText seat) }
        | TextRevised(text, seat, words) when seat = viewer -> { withText text words facts with Reviews = facts.Reviews.Remove text }
        | TextReviewed review when owns viewer facts review.Text -> { facts with Reviews = facts.Reviews.Add(review.Text, review.Outcome) }
        | _ -> facts
