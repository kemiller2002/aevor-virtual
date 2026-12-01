namespace Aevor.Research

open System
open Aevor.Contracts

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

type Timing =
    { /// Time the host took to answer a command.
      ServerLatency: Measured<float>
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
        "The host does not yet record per-command server latency, so none is reported here; the loopback measurement is in the AV-044 latency test."

    let build (events: EventEnvelope list) : Timing =
        let consents = Consent.latest events
        let agreed seat = Consent.allows consents ShareTiming seat

        // One action per command: its first event stands for it.
        let actions =
            events
            |> List.groupBy _.CausedBy
            |> List.map (fun (_, group) -> List.head group)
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

        { ServerLatency = Missing latencyGap
          ActionGaps = gaps
          Decisions = decisions
          Notes = [ gapNote ] }
