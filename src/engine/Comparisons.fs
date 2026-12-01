namespace Aevor.Engine

open System
open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.View

/// Opposed comparisons and fixed difficulties at a real table (decision 15,
/// DF-AEVOR-2026-0015). Each control exists only for a roll whose preset
/// declares it, through the degree table it names: a table on the opposed
/// margin offers "Compare with another roll", a table on the target margin
/// offers "Settle against a target". Plain rolls and roll-total presets show
/// neither, so they stay as fast as before. The client chooses; the host
/// decides, and sends the outcome only to its authorized audience.
[<RequireQualifiedAccess>]
module Comparisons =
    let handles =
        set [ "startCompare"; "compareWith"; "confirmCompare"; "cancelCompare"
              "startTarget"; "targetValue"; "targetAudience"; "confirmTarget"; "cancelTarget"
              "startCorrect"; "correctReason"; "confirmCorrect"; "cancelCorrect" ]

    let private signed (n: int) = sprintf "%+d" n

    /// The degree table a roll's preset named, read from the served package
    /// of the revision the roll was made under (never a later one).
    let private tableOf (model: Model) (r: RollRecord) : DegreeTable option =
        match model.Rules, r.Result.Preset with
        | Some served, Some preset when not model.Practice && served.Package.Revision = preset.Rules ->
            preset.DegreeTable |> Option.bind (fun id -> served.Package.DegreeTables |> List.tryFind (fun t -> t.Id = id))
        | _ -> None

    let private degreeText (degree: RolledDegree option) =
        degree |> Option.map (fun d -> $" Degree: {d.Label}.") |> Option.defaultValue ""

    /// A settlement this seat was sent: its words, and the id of the event
    /// that made it so a game master can correct it.
    type private Settled = { Text: string; Event: EventId option }

    /// What the host sent this seat about settled rolls; the latest per roll
    /// wins, and a settlement the game master corrected stops counting, so
    /// the roll offers its controls again (decision 15).
    let private settled (model: Model) : Map<RollId, Settled> =
        model.Sync.Applied
        |> List.fold
            (fun acc line ->
                match line.Event with
                | Some(OpposedResolved r) -> acc.Add(r.First, { Text = $"Compared with another roll: margin {signed r.Margin}.{degreeText r.Degree}"; Event = line.EventId })
                | Some(TargetResolved r) -> acc.Add(r.Roll, { Text = $"Against target {r.Target}: margin {signed r.Margin}.{degreeText r.Degree}"; Event = line.EventId })
                | Some(EventCorrected(target, _, _)) -> acc |> Map.filter (fun _ s -> s.Event <> Some target)
                | _ -> acc)
            Map.empty

    let private me (model: Model) = model.Seat |> Option.defaultValue (SeatId "")
    let private isGm (model: Model) = model.Seat |> Option.exists (Facts.isGameMaster model.Facts)
    let private live (model: Model) = model.Facts.Rolls |> List.filter (fun r -> not r.Superseded)
    let private bySequence (model: Model) (key: string) = model.Facts.Rolls |> List.tryFind (fun r -> string r.Sequence = key)

    /// The fields a roll row carries for these controls.
    let rowFields (model: Model) (r: RollRecord) : (string * Scalar) list =
        let settled = (settled model).TryFind r.Result.Roll
        let table = tableOf model r

        [ "hasSettlement", Flag settled.IsSome
          "settlement", Text(settled |> Option.map _.Text |> Option.defaultValue "")
          "canCorrect", Flag(isGm model && settled |> Option.exists (fun s -> s.Event.IsSome))
          "canCompare",
          Flag(
              settled.IsNone
              && not r.Superseded
              && (table |> Option.exists (fun t -> t.Basis = OpposedMargin))
              && (isGm model || r.Issuer = Some(me model))
              && (live model).Length > 1
          )
          "canTarget", Flag(settled.IsNone && not r.Superseded && (table |> Option.exists (fun t -> t.Basis = TargetMargin)) && isGm model) ]

    let private decline (model: Model) (why: string) = { model with Standing = Declined why }, []
    let private clear (model: Model) =
        { model with Draft = { model.Draft with Compare = ""; CompareWith = ""; Target = ""; TargetValue = ""; Correct = ""; CorrectReason = "" } }

    let update (model: Model) (name: string) (key: string option) (value: string) : Model * Request list =
        let draft f = { model with Draft = f model.Draft }, []
        let row = key |> Option.defaultValue ""

        match name with
        | "startCompare" -> draft (fun d -> { d with Compare = row; CompareWith = ""; Target = ""; TargetValue = "" })
        | "compareWith" -> draft (fun d -> { d with CompareWith = value })
        | "cancelCompare"
        | "cancelTarget"
        | "cancelCorrect" -> clear model, []
        | "startCorrect" -> draft (fun d -> { d with Correct = row; CorrectReason = ""; Compare = ""; Target = "" })
        | "correctReason" -> draft (fun d -> { d with CorrectReason = value })
        | "confirmCorrect" ->
            match bySequence model model.Draft.Correct with
            | Some roll ->
                match (settled model).TryFind roll.Result.Roll |> Option.bind _.Event with
                | _ when String.IsNullOrWhiteSpace model.Draft.CorrectReason -> decline model "Say why the settlement is being corrected."
                | Some id ->
                    let sent, requests = Act.guarded model "Correct a settlement" (CorrectEvent(id, model.Draft.CorrectReason.Trim()))
                    (match sent.Standing with Declined _ -> sent | _ -> clear sent), requests
                | None -> decline model "That roll has no settlement to correct."
            | None -> decline model "That roll is no longer there."
        | "confirmCompare" ->
            match bySequence model model.Draft.Compare, bySequence model model.Draft.CompareWith with
            | Some first, Some second ->
                let sent, requests = Act.guarded model "Compare two rolls" (ResolveOpposed(first.Result.Roll, second.Result.Roll))
                // A refusal keeps the form so nothing is chosen again.
                (match sent.Standing with Declined _ -> sent | _ -> clear sent), requests
            | Some _, None -> decline model "Choose the roll to compare it with."
            | _ -> decline model "That roll is no longer there."
        | "startTarget" -> draft (fun d -> { d with Target = row; TargetValue = ""; Compare = ""; CompareWith = "" })
        | "targetValue" -> draft (fun d -> { d with TargetValue = value })
        | "targetAudience" -> draft (fun d -> { d with TargetAudience = value })
        | "confirmTarget" ->
            match bySequence model model.Draft.Target, Int32.TryParse(model.Draft.TargetValue.Trim()) with
            | Some roll, (true, target) ->
                let reveal = if model.Draft.TargetAudience = "table" then Table else GameMasters
                let sent, requests = Act.guarded model "Settle against a target" (ResolveAgainstTarget(roll.Result.Roll, target, reveal))
                (match sent.Standing with Declined _ -> sent | _ -> clear sent), requests
            | Some _, _ -> decline model "Enter the target as a whole number."
            | _ -> decline model "That roll is no longer there."
        | _ -> model, []

    let view (model: Model) : (string * ViewValue) list =
        let d = model.Draft
        let facts = model.Facts
        let names = Facts.seatName facts
        let comparing = bySequence model d.Compare
        let targeting = bySequence model d.Target

        let label (r: RollRecord) =
            let who = r.Issuer |> Option.map names |> Option.defaultValue "The table"
            $"{who}: {r.Result.Total}"

        let correcting = bySequence model d.Correct

        [ "correcting", Value(Flag correcting.IsSome)
          "correctTitle", Value(Text(correcting |> Option.map (fun r -> $"Correct the settlement of {label r}") |> Option.defaultValue ""))
          "correctReason", Value(Text d.CorrectReason)
          "comparing", Value(Flag comparing.IsSome)
          "targeting", Value(Flag targeting.IsSome)
          "compareTitle", Value(Text(comparing |> Option.map (fun r -> $"Compare {label r} with") |> Option.defaultValue ""))
          "targetTitle", Value(Text(targeting |> Option.map (fun r -> $"Target for {label r}") |> Option.defaultValue ""))
          "compareChoices",
          Items [ for r in live model do
                      if Some r.Sequence <> (comparing |> Option.map _.Sequence) then
                          [ "key", Text(string r.Sequence); "label", Text(label r); "checked", Flag(string r.Sequence = d.CompareWith) ] ]
          "targetValue", Value(Text d.TargetValue)
          "targetAudGm", Value(Flag(d.TargetAudience <> "table"))
          "targetAudTable", Value(Flag(d.TargetAudience = "table")) ]
