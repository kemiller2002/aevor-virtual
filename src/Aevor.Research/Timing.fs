namespace Aevor.Research

open System
open Aevor.Contracts
open Aevor.Table

/// A measurement that exists, or the reason it does not (AV-071). A missing
/// observation is never filled in with a guess.
type Measured<'a> =
    | Observed of 'a
    | Missing of reason: string

/// The clock time between two consecutive recorded actions. It is not
/// decision time: people talk, read and look things up between clicks.
type ActionGap =
    { Before: Sequence
      After: Sequence
      Seconds: float
      /// A pause, break or end of session lies between the two actions.
      Paused: bool
      /// An action by a seat that did not agree to timing lies between them.
      Interrupted: bool }

type ObservedDecision =
    { Subject: string
      Seconds: Measured<int> }

/// How long the host took to answer commands, from receipt to commit. It is
/// the host's recent commands as a whole: no room, seat or content is kept.
type Latency =
    { Samples: int
      MedianMs: float
      P95Ms: float
      WorstMs: float }

type Timing =
    { /// Time the host took to answer a command.
      ServerLatency: Measured<Latency>
      /// Time between recorded actions; never read as decision time.
      ActionGaps: ActionGap list
      /// Durations a game master observed at the table.
      Decisions: ObservedDecision list
      Notes: string list }

/// The three kinds of time, kept apart (AV-071). Only seats that agreed to
/// share timing contribute.
[<RequireQualifiedAccess>]
module Timing =
    let gapNote = "Action gaps are the clock time between recorded actions. They include talking, reading and rules lookups and are not decision time."

    let latencyGap =
        "No per-command server latency is available: the host has not timed a command since it started."

    let latencyNote =
        "Server latency is the host's recent commands from receipt to commit, across all rooms. It says nothing about any one seat."

    /// The latency of the host's recent commands, or why there is none.
    let latencyOf (samplesMs: float list) : Measured<Latency> =
        match List.sort samplesMs with
        | [] -> Missing latencyGap
        | sorted ->
            let n = List.length sorted
            let at (q: float) = sorted[min (n - 1) (int (ceil (q * float n)) - 1 |> max 0)]

            Observed
                { Samples = n
                  MedianMs = at 0.5
                  P95Ms = at 0.95
                  WorstMs = List.last sorted }

    /// The timing of `events` with the host's recent command latencies.
    let buildFor (family: Map<SeatId, ResearchConsent> option) (latenciesMs: float list) (events: EventEnvelope list) : Timing =
        let consents = family |> Option.defaultWith (fun () -> Consent.latest events)
        let agreed seat = Consent.allows consents ShareTiming seat

        // One action per command: its first event stands for it.
        let actions =
            events
            |> List.groupBy _.CausedBy
            |> List.map (fun (_, group) -> List.head group)
            // A private break request names no seat (AV-136): it is a table event,
            // never an action of the seat that asked, so the report cannot say who.
            |> List.filter (fun e -> e.Event <> BreakRequested)
            |> List.sortBy _.Sequence

        let breaks (a: EventEnvelope) (b: EventEnvelope) =
            events
            |> List.exists (fun e ->
                e.Sequence > a.Sequence
                && e.Sequence <= b.Sequence
                && (match e.Event with
                    | SessionPaused _
                    | BreakRequested
                    | SessionEnded -> true
                    | _ -> false))

        let included = actions |> List.filter (fun e -> agreed e.Issuer)

        let gaps =
            included
            |> List.pairwise
            |> List.map (fun (a, b) ->
                { Before = a.Sequence
                  After = b.Sequence
                  Seconds = (b.RecordedAt - a.RecordedAt).TotalSeconds
                  Paused = breaks a b
                  Interrupted =
                    actions
                    |> List.exists (fun x -> x.Sequence > a.Sequence && x.Sequence < b.Sequence && not (agreed x.Issuer)) })

        let decisions =
            events
            |> List.choose (fun e ->
                match e.Event with
                | DecisionObserved(seat, subject, seconds) when agreed seat ->
                    Some
                        { Subject = subject
                          Seconds =
                            match seconds with
                            | Some s -> Observed s
                            | None -> Missing "The game master did not observe this decision." }
                | _ -> None)

        { ServerLatency = latencyOf latenciesMs
          ActionGaps = gaps
          Decisions = decisions
          Notes = gapNote :: (if List.isEmpty latenciesMs then [] else [ latencyNote ]) }

    /// The timing with no latency samples, as when nothing was timed.
    let buildWith (latenciesMs: float list) (events: EventEnvelope list) : Timing = buildFor None latenciesMs events

    let build (events: EventEnvelope list) : Timing = buildWith [] events

    /// The timing report for `viewer`: a game master, in a recorded room.
    let reportFor (family: Map<SeatId, ResearchConsent> option) (latenciesMs: float list) (viewer: Viewer) (events: EventEnvelope list) : Result<Timing, Refusal> =
        match events with
        | first :: _ when Practice.isPractice first.Room -> Error SessionSummary.practiceRoom
        | _ when not (Role.isGameMaster viewer.Roles) ->
            Error
                { Code = RejectionCode.notAuthorized
                  Explanation = "Only a game master can see the timing report." }
        | _ -> Ok(buildFor family latenciesMs (events |> List.filter (fun e -> Audience.admits viewer e.Audience)))

    let report (latenciesMs: float list) (viewer: Viewer) (events: EventEnvelope list) = reportFor None latenciesMs viewer events
