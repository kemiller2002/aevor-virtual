namespace Aevor.Research

open System
open System.Text.Json
open Aevor.Contracts

/// One input of the simulation and the observed outcomes that stand for it.
type SimulationInput =
    { Id: string
      Definition: string
      Outcomes: string list }

type MappedOutcome =
    { Encounter: string
      Outcome: string
      Input: string
      Definition: string }

type ReviewCase =
    { Encounter: string
      Outcome: string
      /// The simulation input it matches, if any, so a reviewer can start there.
      Input: string option
      Reason: string }

type OutcomeMapping =
    { Mapped: MappedOutcome list
      /// Outcomes no input stands for.
      Unmatched: ReviewCase list
      /// Encounters a game master decided by hand: a ruling, an amended or
      /// ruled choice or a correction fell inside them.
      Manual: ReviewCase list }

/// Maps the outcomes a session observed to the simulation's inputs and their
/// definitions (AV-073). The inputs are data (`research/playtest/`); this
/// module decides nothing about what the simulation means.
[<RequireQualifiedAccess>]
module Simulation =
    let private norm (s: string) = s.Trim().ToLowerInvariant()

    let parseInputs (json: string) : Result<SimulationInput list, string> =
        try
            use doc = JsonDocument.Parse json

            doc.RootElement.GetProperty("inputs").EnumerateArray()
            |> Seq.map (fun e ->
                { Id = e.GetProperty("id").GetString() |> string
                  Definition = e.GetProperty("definition").GetString() |> string
                  Outcomes = e.GetProperty("outcomes").EnumerateArray() |> Seq.map (fun o -> string (o.GetString())) |> List.ofSeq })
            |> List.ofSeq
            |> Ok
        with e ->
            Error $"The simulation inputs could not be read: {e.Message}"

    let map (inputs: SimulationInput list) (events: EventEnvelope list) : OutcomeMapping =
        let names =
            events
            |> List.choose (fun e -> match e.Event with EncounterStarted(id, name) -> Some(id, name) | _ -> None)
            |> Map.ofList

        let startOf id = events |> List.tryFind (fun e -> match e.Event with EncounterStarted(x, _) when x = id -> true | _ -> false)

        let manualIn (started: EventEnvelope) (ended: EventEnvelope) =
            events
            |> List.exists (fun e ->
                e.Sequence > started.Sequence
                && e.Sequence < ended.Sequence
                && (match e.Event with
                    | RulingRecorded _
                    | EventCorrected _
                    | ChoiceResolved(_, ChoiceAmended _, _)
                    | ChoiceResolved(_, ChoiceRuled _, _) -> true
                    | _ -> false))

        let cases =
            events
            |> List.choose (fun e ->
                match e.Event with
                | EncounterEnded(id, outcome) ->
                    let name = names |> Map.tryFind id |> Option.defaultValue "(unnamed)"
                    let input = inputs |> List.tryFind (fun i -> i.Outcomes |> List.exists (fun o -> norm o = norm outcome))
                    let manual = startOf id |> Option.exists (fun s -> manualIn s e)
                    Some(name, outcome, input, manual)
                | _ -> None)

        { Mapped =
            cases
            |> List.choose (fun (name, outcome, input, manual) ->
                match input with
                | Some i when not manual ->
                    Some
                        { Encounter = name
                          Outcome = outcome
                          Input = i.Id
                          Definition = i.Definition }
                | _ -> None)
          Unmatched =
            cases
            |> List.choose (fun (name, outcome, input, manual) ->
                if input.IsNone && not manual then
                    Some
                        { Encounter = name
                          Outcome = outcome
                          Input = None
                          Reason = "No simulation input stands for this outcome." }
                else
                    None)
          Manual =
            cases
            |> List.choose (fun (name, outcome, input, manual) ->
                if manual then
                    Some
                        { Encounter = name
                          Outcome = outcome
                          Input = input |> Option.map _.Id
                          Reason = "A game master decided part of this encounter by hand." }
                else
                    None) }
