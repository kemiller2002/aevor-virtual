namespace Aevor.Engine

open System
open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.View

/// The game master's handoff to the next session of the campaign (AV-042,
/// DF-AEVOR-2026-0017): choose the characters, see what each carries, confirm
/// it, then start the next room from the confirmed handoff. The host decides
/// everything; asking to start the room again after a lost answer returns the
/// same room, so a retry cannot grant anything twice.
[<RequireQualifiedAccess>]
module Handing =
    let handles = set [ "pickHandoff"; "nextSessionName"; "commitHandoff"; "startNextSession" ]

    let private isGm (model: Model) = model.Seat |> Option.exists (Facts.isGameMaster model.Facts)

    /// At a real table, for a game master, once the session has started.
    let shown (model: Model) =
        not model.Practice && model.Seat.IsSome && isGm model && model.Facts.RoomState <> Open

    let private characters (facts: Facts) =
        facts.Characters |> List.filter (fun c -> not (facts.Creatures |> List.exists (fun x -> x.Id = c.Id)))

    let private cardName (model: Model) (id: CardDefinitionId) =
        let (CardDefinitionId raw) = id
        Package.card model id |> Option.map _.Name |> Option.defaultValue raw

    let private carriedText (model: Model) (items: HandoffItem list) =
        match items with
        | [] -> "nothing"
        | _ -> items |> List.map (fun i -> $"{i.Fact.Quantity} x {cardName model i.Fact.Definition}") |> String.concat ", "

    let private holdsText (model: Model) (entity: EntityId) =
        match ItemLedger.held entity model.Facts.Items with
        | [] -> "nothing"
        | held -> held |> List.map (fun r -> $"{ItemLedger.heldBy entity r} x {cardName model r.Definition}") |> String.concat ", "

    let update (model: Model) (event: string) (key: string option) (value: string) : Model * Request list =
        let draft f = { model with Draft = f model.Draft }, []

        if not (shown model) then
            { model with Standing = Declined "Only a game master can hand the campaign on." }, []
        else
            match event, key with
            | "pickHandoff", Some k ->
                let id = EntityId k
                let pick = if List.contains id model.Draft.HandoffPick then model.Draft.HandoffPick |> List.filter ((<>) id) else model.Draft.HandoffPick @ [ id ]
                let changed = { model with Draft = { model.Draft with HandoffPick = pick }; HandoffPreview = None }
                // The host computes the preview with the very function the commit uses.
                (if pick.IsEmpty then changed else Remote.fetchHandoffPreview pick changed), []
            | "nextSessionName", _ -> draft (fun d -> { d with NextSession = value })
            | "commitHandoff", _ ->
                match model.Draft.HandoffPick with
                | [] -> { model with Standing = Declined "Choose at least one character to hand on." }, []
                | pick ->
                    let sent, requests = Act.guarded model "Confirm the handoff" (CommitHandoff pick)
                    { sent with Draft = { sent.Draft with HandoffPick = [] } }, requests
            | "startNextSession", Some k ->
                match model.Facts.Handoffs |> Map.tryFind (HandoffId k) with
                | None -> { model with Standing = Declined "That handoff is not confirmed at this table." }, []
                | Some _ ->
                    let name = model.Draft.NextSession.Trim()
                    let name = if name = "" then "Next session" else name
                    Remote.startFromHandoff (HandoffId k) name model, []
            | _ -> model, []

    let private unitText (n: int) = if n = 1 then "1 unit" else $"{n} units"

    let private actionText (action: CarryAction) =
        match action with
        | Carry -> "carries on"
        | Reset -> "is reset"
        | Expire -> "lapses"
        | Transform into -> $"becomes {into}"

    /// The package's policy applied to the chosen characters, as the host computed it.
    let private effectLines (model: Model) =
        match model.HandoffPreview |> Option.bind _.Effects with
        | None -> []
        | Some effects ->
            [ for c in effects.Characters do
                  let who = Facts.ownerLabel model.Facts c.Character

                  for i in c.Injuries do
                      yield $"{who}: injury {i.Injury.Condition} {actionText i.Action}."

                  for r in c.Resources do
                      yield $"{who}: {Catalogue.resourceLabel r.Resource} {r.Before} to {r.After} ({actionText r.Action})."

              for k in effects.Consequences do
                  let scope = match k.Scope with ScopeTable -> "the table" | ScopeOwnersOf _ -> "its owners and the game masters"
                  yield $"Open consequence {k.Text} {actionText k.Action} (seen by {scope})." ]

    let view (model: Model) : ViewState =
        let on = shown model
        let pick = model.Draft.HandoffPick
        let people = if on then characters model.Facts else []

        let rows =
            [ for c in people ->
                  let (EntityId k) = c.Id
                  [ "key", Text k; "label", Text $"{Facts.ownerLabel model.Facts c.Id}: holds {holdsText model c.Id}"; "picked", Flag(List.contains c.Id pick) ] ]

        let preview =
            match pick with
            | [] -> "Choose the characters to carry into the next session."
            | _ ->
                let names = pick |> List.map (Facts.ownerLabel model.Facts) |> String.concat ", "
                $"Confirming records {names} with what each holds now. Anything left in the scene is not carried. It goes to no player."

        let committed =
            [ for h in model.Facts.Handoffs.Values ->
                  let (HandoffId k) = h.Handoff.Id
                  let who = h.Handoff.Characters |> List.map (fun c -> $"{c.Name} ({carriedText model c.Items})") |> String.concat "; "
                  let state = if h.ClaimedBy.IsSome then "Started a session." else "Not used yet."
                  [ "key", Text k; "text", Text $"{who}. {state}"; "action", Text(if h.ClaimedBy.IsSome then "Open that session again" else "Start the next session") ] ]

        [ "showHandoff", Value(Flag on)
          "handoffRows", Items rows
          "noHandoffCharacters", Value(Flag(on && people.IsEmpty))
          "handoffPreview", Value(Text preview)
          "handoffBlocked", Value(Flag(pick.IsEmpty))
          "handoffEffects",
          Items [ for i, line in effectLines model |> List.indexed -> [ "key", Text(string i); "text", Text line ] ]
          "nextSessionValue", Value(Text model.Draft.NextSession)
          "handoffCommitted", Items committed
          "hasHandoffs", Value(Flag(on && not committed.IsEmpty)) ]
