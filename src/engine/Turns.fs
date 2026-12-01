namespace Aevor.Engine

open System
open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.View

/// Optional initiative order (AV-037): whose turn it is, an advisory
/// countdown, the narrative prompt and ending the turn. The order, the timer
/// and the prompt are the pinned package's; the server decides who may act
/// and says why it refuses (`AEVOR.TURN.NOT_YOUR_TURN`). Under conversational
/// order there is no turn, and nothing here is shown.
[<RequireQualifiedAccess>]
module Turns =
    let private text name value = name, Value(Text value)
    let private flag name value = name, Value(Flag value)

    /// The pinned package's turn mechanics, where the client knows them: the
    /// rehearsal package at a practice table. A real table's package is not
    /// served to the client yet (WI-0060), so no order is offered there.
    let policy (model: Model) = if model.Practice then Some Scripted.turns else None

    let private isGm (model: Model) = model.Seat |> Option.exists (Facts.isGameMaster model.Facts)

    /// This seat controls an entity: it owns it, or it is a game master and no seat does.
    let controls (model: Model) (entity: EntityId) =
        match model.Facts.Characters |> List.tryFind (fun c -> c.Id = entity) with
        | Some { Owner = Some owner } -> model.Seat = Some owner
        | _ -> isGm model

    let private current (model: Model) = model.Facts.Turn |> Option.bind _.Current

    let private canSetOrder (model: Model) =
        isGm model
        && policy model |> Option.exists (fun p -> p.Order = Initiative)
        && model.Facts.Encounter.IsSome
        && model.Facts.Turn.IsNone

    let private canEnd (model: Model) = current model |> Option.exists (fun c -> controls model c || isGm model)

    let handles = set [ "pickTurn"; "setTurnOrder"; "turnNarration"; "endTurn" ]

    let update (model: Model) (name: string) (key: string option) (value: string) : Model * Request list =
        let draft change = { model with Draft = change model.Draft }, []

        match name, key with
        | "pickTurn", Some k ->
            // Choosing again takes the entity out of the order.
            let id = EntityId k
            let pick = model.Draft.TurnPick
            draft (fun d -> { d with TurnPick = if List.contains id pick then pick |> List.filter ((<>) id) else pick @ [ id ] })
        | "setTurnOrder", _ ->
            match model.Facts.Encounter, model.Draft.TurnPick with
            | Some encounter, (_ :: _ as order) ->
                let sent, requests = Act.guarded model "Set the turn order" (SetTurnOrder(encounter.Id, order))
                { sent with Draft = { sent.Draft with TurnPick = [] } }, requests
            | Some _, [] -> { model with Standing = Declined "Choose who acts, in order, before setting the turn order." }, []
            | None, _ -> model, []
        | "turnNarration", _ -> draft (fun d -> { d with Narration = value })
        | "endTurn", _ ->
            match model.Facts.Turn, current model with
            | Some turn, Some acting ->
                let narration = model.Draft.Narration.Trim()

                match turn.Prompt with
                | Some prompt when narration = "" && controls model acting && not (isGm model) ->
                    { model with Standing = Declined $"Answer the prompt before ending the turn: {prompt}" }, []
                | _ ->
                    let sent, requests = Act.guarded model "End the turn" (EndTurn(turn.Encounter, (if narration = "" then None else Some narration)))
                    { sent with Draft = { sent.Draft with Narration = "" } }, requests
            | _ -> model, []
        | _ -> model, []

    let private running (model: Model) =
        model.Facts.Turn |> Option.bind _.Deadline |> Option.exists (fun d -> d > model.Now)

    /// A practice table has no poll, so a wake-up each second keeps an
    /// advisory countdown moving; a real table's two-second poll does that.
    let keepTicking (model: Model) =
        if model.Practice && not model.Ticking && running model then
            let model, id = Model.mint "tick" model
            { model with Ticking = true; Outbox = model.Outbox @ [ Wake(id, 1000) ] }
        else
            model

    let ticked (model: Model) = keepTicking { model with Ticking = false }

    /// Advisory: the browser's clock against the server's deadline.
    let countdown (now: DateTimeOffset) (deadline: DateTimeOffset) =
        let left = deadline - now

        if left <= TimeSpan.Zero then
            "Advisory timer: time is up. The game master may end this turn."
        else
            let total = int (ceil left.TotalSeconds)
            let minutes, seconds = total / 60, total % 60
            let words = if minutes > 0 then $"{minutes} min {seconds} s" else $"{seconds} s"
            $"Advisory timer: {words} left in this turn."

    let view (model: Model) : ViewState =
        let facts = model.Facts
        let turn = facts.Turn
        let acting = current model
        let name = Facts.ownerLabel facts
        let gm = isGm model
        let mine = acting |> Option.exists (controls model)
        let blocked = (Play.blocked model).IsSome
        let deadline = turn |> Option.bind _.Deadline
        let prompt = turn |> Option.bind _.Prompt

        let order =
            turn
            |> Option.map (fun t ->
                t.Order
                |> List.map (fun e ->
                    let (EntityId key) = e
                    [ "key", Text key; "name", Text(name e); "marker", Text(if Some e = acting then "(acting now)" else "") ]))
            |> Option.defaultValue []

        let now =
            match acting with
            | Some c when mine && not gm -> $"It is your turn ({name c})."
            | Some c when mine -> $"It is {name c}'s turn. You act for {name c}."
            | Some c -> $"It is {name c}'s turn."
            | None -> "Waiting for the next turn."

        let pick = model.Draft.TurnPick

        let choices =
            facts.Characters
            |> List.map (fun c ->
                let (EntityId key) = c.Id
                let at = pick |> List.tryFindIndex ((=) c.Id)

                [ "key", Text key
                  "label", Text c.Name
                  "picked", Flag at.IsSome
                  "position", Text(at |> Option.map (fun i -> $"Acts {i + 1}") |> Option.defaultValue "") ])

        let canEnd = canEnd model

        [ flag "hasTurns" turn.IsSome
          "turnOrder", Items order
          text "turnNow" now
          flag "noCountdown" deadline.IsNone
          text "countdown" (deadline |> Option.map (countdown model.Now) |> Option.defaultValue "")
          flag "noPrompt" prompt.IsNone
          text "turnPrompt" (prompt |> Option.map (fun p -> $"Prompt: {p}") |> Option.defaultValue "")
          flag "canEndTurnWithPrompt" (canEnd && prompt.IsSome)
          flag "canEndTurnPlain" (canEnd && prompt.IsNone)
          text "narrationLabel" (prompt |> Option.map (fun p -> $"Your answer: {p}") |> Option.defaultValue "")
          text "narrationHint" (if mine && not gm then "Required. The table reads it when you end the turn." else "Optional for the game master.")
          text "narrationValue" model.Draft.Narration
          flag "endTurnBlocked" blocked
          flag "canSetOrder" (canSetOrder model)
          "turnChoices", Items choices
          text
              "turnPickHint"
              (if facts.Characters.IsEmpty then "No characters are at the table yet. Each player's character joins the choices when they take a seat."
               else "Choose who acts, in order. Choose someone again to take them out.") ]
