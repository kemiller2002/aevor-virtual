namespace Aevor.Engine

open System
open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.View

/// A player drops possessions their character holds into the current scene
/// (AV-042, DF-AEVOR-2026-0017). The client shows the destination and the
/// quantity before anything is sent and sends one command; the host decides
/// ownership, quantity, state and the package's restriction. What lies in the
/// scene is shown to everyone who sees the scene.
[<RequireQualifiedAccess>]
module Dropping =
    let handles = set [ "pickDropItem"; "dropQuantity"; "dropPossession" ]

    /// Controls exist at a real table, for a seat that controls a character.
    let private real (model: Model) = not model.Practice && model.Seat.IsSome

    /// One row per (item, holding character) this seat controls: key `item|character`.
    let private own (model: Model) =
        match model.Seat with
        | Some seat when real model ->
            [ for c in model.Facts.Characters |> List.filter (fun c -> c.Owner = Some seat) do
                  for r in model.Facts.Items |> Map.values do
                      let n = ItemLedger.heldBy c.Id r

                      if n > 0 then
                          let (ItemId i) = r.Id
                          let (EntityId e) = c.Id
                          yield $"{i}|{e}", c, r, n ]
        | _ -> []

    let private name (model: Model) (r: ItemRecord) =
        Package.card model r.Definition |> Option.map _.Name |> Option.defaultValue "an item"

    let private restricted (model: Model) (r: ItemRecord) =
        model.Rules
        |> Option.exists (fun rules -> rules.Package.Items |> List.exists (fun i -> i.Card = r.Definition && List.contains Undroppable i.Restrictions))

    let private scene (model: Model) =
        model.Facts.Scene |> List.tryPick (fun (f, text) -> if f = Location then Some text else None)

    let private picked (model: Model) =
        own model |> List.tryFind (fun (key, _, _, _) -> key = model.Draft.DropItem)

    let private quantity (model: Model) =
        match Int32.TryParse(model.Draft.DropQuantity.Trim()) with
        | true, n when n > 0 -> Some n
        | _ -> None

    /// What will happen, said before it is sent: how many, of what, from whom, to where.
    let private summary (model: Model) =
        match picked model, quantity model with
        | None, _ -> "Choose what to drop."
        | Some(_, _, r, _), _ when restricted model r -> $"The rules do not let {name model r} be dropped."
        | Some(_, _, _, n), None -> $"Say how many to drop, from 1 to {n}."
        | Some(_, _, _, n), Some q when q > n -> $"You hold only {n}; drop {n} or fewer."
        | Some(_, c, r, _), Some q ->
            let where = scene model |> Option.map (fun s -> $" ({s})") |> Option.defaultValue ""
            $"Drop {q} of {name model r} from {c.Name} into the current scene{where}. Anyone who can see the scene will see it there."

    let private canDrop (model: Model) =
        match picked model, quantity model with
        | Some(_, _, r, n), Some q -> q <= n && not (restricted model r)
        | _ -> false

    let update (model: Model) (event: string) (value: string) : Model * Request list =
        let draft f = { model with Draft = f model.Draft }, []

        match event with
        | "pickDropItem" -> draft (fun d -> { d with DropItem = value; DropQuantity = (if String.IsNullOrWhiteSpace d.DropQuantity then "1" else d.DropQuantity) })
        | "dropQuantity" -> draft (fun d -> { d with DropQuantity = value })
        | "dropPossession" ->
            match picked model, quantity model with
            | Some(_, c, r, _), Some q when canDrop model ->
                let sent, requests = Act.guarded model "Drop a possession" (DropPossession(r.Id, c.Id, q))
                { sent with Draft = { sent.Draft with DropItem = ""; DropQuantity = "" } }, requests
            | _ -> { model with Standing = Declined(summary model) }, []
        | _ -> model, []

    let view (model: Model) : ViewState =
        let rows = own model
        let key = model.Draft.DropItem
        let inScene = model.Facts.Items |> Map.values |> Seq.filter (fun r -> ItemLedger.units r InScene > 0) |> List.ofSeq

        [ "showDrop", Value(Flag(not rows.IsEmpty))
          "dropItems",
          Items [ for k, c, r, n in rows ->
                      let condition = r.Condition |> Option.map (fun x -> $" ({x})") |> Option.defaultValue ""
                      [ "key", Text k; "label", Text $"{c.Name}: {name model r} x {n}{condition}"; "picked", Flag(k = key) ] ]
          "dropQuantityValue", Value(Text model.Draft.DropQuantity)
          "dropSummary", Value(Text(summary model))
          "dropBlocked", Value(Flag(not (canDrop model)))
          "showSceneItems", Value(Flag(real model && not inScene.IsEmpty))
          "sceneItemRows",
          Items [ for r in inScene ->
                      let (ItemId i) = r.Id
                      let condition = r.Condition |> Option.map (fun x -> $" ({x})") |> Option.defaultValue ""
                      [ "key", Text i; "text", Text $"{ItemLedger.units r InScene} x {name model r}{condition}" ] ] ]
