namespace Aevor.Engine

open System
open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.View

/// Giving items to another character and taking them from the scene (AV-042,
/// DF-AEVOR-2026-0017). The client names the units and where they go before
/// anything is sent; the host checks the package's permissions, custody and
/// availability and moves both ends together, or says why not.
[<RequireQualifiedAccess>]
module Moving =
    let handles = set [ "pickTransferTarget"; "transferPossession"; "takeFromScene" ]

    let private characters (facts: Facts) =
        facts.Characters |> List.filter (fun c -> not (facts.Creatures |> List.exists (fun x -> x.Id = c.Id)))

    /// Where units go: the chosen character.
    let private target (model: Model) =
        characters model.Facts |> List.tryFind (fun c -> let (EntityId k) = c.Id in k = model.Draft.TransferTarget)

    /// A seat that controls a character can take units into it; a game master names the character.
    let private recipient (model: Model) =
        match target model with
        | Some c -> Some c
        | None ->
            model.Seat |> Option.bind (fun seat -> characters model.Facts |> List.tryFind (fun c -> c.Owner = Some seat))

    let private units (model: Model) = Dropping.quantity model |> Option.defaultValue 1

    let private giveSummary (model: Model) =
        match Dropping.picked model, target model, Dropping.quantity model with
        | None, _, _ -> "Choose an item above, then who it goes to."
        | _, None, _ -> "Choose who to give it to."
        | Some(_, _, _, n), _, None -> $"Say how many to give, from 1 to {n}."
        | Some(_, c, r, n), Some t, Some q when q > n -> $"{c.Name} holds only {n}."
        | Some(_, c, r, _), Some t, Some q when c.Id = t.Id -> "Choose another character."
        | Some(_, c, r, _), Some t, Some q -> $"Give {q} of {Dropping.name model r} from {c.Name} to {t.Name}. Both ends change together."

    let private canGive (model: Model) =
        match Dropping.picked model, target model, Dropping.quantity model with
        | Some(_, c, _, n), Some t, Some q -> q <= n && c.Id <> t.Id
        | _ -> false

    let update (model: Model) (event: string) (key: string option) (value: string) : Model * Request list =
        match event, key with
        | "pickTransferTarget", _ -> { model with Draft = { model.Draft with TransferTarget = value } }, []
        | "transferPossession", _ ->
            match Dropping.picked model, target model, Dropping.quantity model with
            | Some(_, c, r, _), Some t, Some q when canGive model ->
                let sent, requests = Act.guarded model "Give a possession" (TransferPossession(r.Id, c.Id, t.Id, q))
                { sent with Draft = { sent.Draft with DropItem = ""; DropQuantity = "" } }, requests
            | _ -> { model with Standing = Declined(giveSummary model) }, []
        | "takeFromScene", Some k ->
            match recipient model with
            | None -> { model with Standing = Declined "Choose which character takes it." }, []
            | Some c -> Act.guarded model "Take from the scene" (RecoverPossession(ItemId k, units model, c.Id))
        | _ -> model, []

    let view (model: Model) : ViewState =
        let on = Dropping.real model && not (characters model.Facts).IsEmpty
        let key = model.Draft.TransferTarget
        let who = if on then characters model.Facts else []

        [ "showMove", Value(Flag(on))
          "moveTargets", Items [ for c in who -> let (EntityId k) = c.Id in [ "key", Text k; "label", Text(Facts.ownerLabel model.Facts c.Id); "picked", Flag(k = key) ] ]
          "giveSummary", Value(Text(giveSummary model))
          "giveBlocked", Value(Flag(not (canGive model)))
          "takeHint", Value(Text(match recipient model with | Some c -> $"Take puts {units model} into {c.Name}." | None -> "Choose a character to take it.")) ]
