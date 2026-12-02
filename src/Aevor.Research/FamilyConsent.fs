namespace Aevor.Research

open System
open Aevor.Contracts

/// One consent decision as the host recorded it, from any room of a family.
type ConsentRecord =
    { Event: EventId
      Seat: SeatId
      Consent: ResearchConsent
      At: DateTimeOffset }

/// Effective research consent across a room family (DF-AEVOR-2026-0019 items
/// 5 and 6). A family is a root room and every descendant fork; a seat id
/// inherited by a fork names the same participant in every room that shares
/// the history, so the seat id within a family is the family-scoped participant
/// identity. It enforces consent and de-duplicates records; it is never written
/// into a general-purpose export.
///
/// Rules, applied per purpose (scope):
/// - The latest record wins, in the order the host recorded them.
/// - Records made at the same instant that disagree, or a record that cannot be
///   read, resolve to the more restrictive choice (no consent).
/// - A later withdrawal overrides every earlier grant, in every room of the family.
/// - A grant is prospective: it covers what is recorded from then on, never what
///   was recorded while consent was withdrawn or before it was first given.
/// - Nothing is stored: effective consent is computed from the records whenever
///   a report or export is produced, so a queued export and an old checkpoint
///   both see the choices that stand now.
[<RequireQualifiedAccess>]
module FamilyConsent =
    /// Consent records of every room of the family, each event once (an event a
    /// fork inherited keeps its id), in the order the host recorded them.
    let records (streams: EventEnvelope list list) : ConsentRecord list =
        streams
        |> List.concat
        |> List.choose (fun e ->
            match e.Event with
            | ConsentRecorded(seat, consent) ->
                Some
                    { Event = e.EventId
                      Seat = seat
                      Consent = consent
                      At = e.RecordedAt }
            | _ -> None)
        |> List.distinctBy _.Event
        |> List.sortBy (fun r -> r.At, r.Event)

    let private forSeat (seat: SeatId) (records: ConsentRecord list) = records |> List.filter (fun r -> r.Seat = seat)

    /// Whether the records in force at the latest instant before or at `at` allow
    /// `scope`: agreeing records allow it, a disagreement or no record does not.
    let private allowedAt (scope: ConsentScope) (at: DateTimeOffset) (own: ConsentRecord list) =
        match own |> List.filter (fun r -> r.At <= at) with
        | [] -> false
        | before ->
            let latest = (List.last before).At
            before |> List.filter (fun r -> r.At = latest) |> List.forall (fun r -> List.contains scope r.Consent.Scopes)

    /// The consent that stands now, per seat: each scope as resolved above. The
    /// experience is the latest stated, or none when the latest records differ.
    let current (records: ConsentRecord list) : Map<SeatId, ResearchConsent> =
        records
        |> List.map _.Seat
        |> List.distinct
        |> List.map (fun seat ->
            let own = forSeat seat records
            let latest = (List.last own).At
            let atLatest = own |> List.filter (fun r -> r.At = latest)

            let experiences = atLatest |> List.map _.Consent.Experience |> List.distinct

            let scopes =
                [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]
                |> List.filter (fun scope -> allowedAt scope DateTimeOffset.MaxValue own)

            seat,
            { Scopes = scopes
              Experience = (match experiences with [ one ] -> one | _ -> None) })
        |> Map.ofList

    /// Whether something the seat did at `at` may be used for `scope`: consent
    /// stood then (a grant is never retroactive) and no later record withdrew it
    /// (a withdrawal reaches back and removes what was shared).
    let eligible (records: ConsentRecord list) (scope: ConsentScope) (seat: SeatId) (at: DateTimeOffset) : bool =
        let own = forSeat seat records

        allowedAt scope at own
        && own
           |> List.filter (fun r -> r.At > at)
           |> List.map _.At
           |> List.distinct
           |> List.forall (fun later -> allowedAt scope later own)
