namespace Aevor.Table

open Aevor.Contracts

/// Item instances (AV-042; DF-AEVOR-2026-0017): a game master brings units to
/// a character, the character's controller drops units into the current
/// scene, and units are recovered or transferred. Every decision reads the
/// ledger, so a second command that finds the units gone is refused with a
/// typed code: whichever of two racing commands the room commits first wins,
/// and no unit is ever created or lost.
[<RequireQualifiedAccess>]
module ItemDecisions =
    let private blank (text: string) = System.String.IsNullOrWhiteSpace text

    /// A stack larger than this is refused (a typing slip, not a table).
    [<Literal>]
    let MaxQuantity = 1000

    let private rule (package: RulesPackage) (card: CardDefinitionId) =
        package.Items |> List.tryFind (fun r -> r.Card = card)

    let private restricted (package: RulesPackage) (card: CardDefinitionId) (restriction: ItemRestriction) =
        rule package card |> Option.exists (fun r -> List.contains restriction r.Restrictions)

    let private factOf (record: ItemRecord) (quantity: int) =
        { Item = record.Id
          Definition = record.Definition
          Quantity = quantity
          Condition = record.Condition }

    let private ownerAudience (state: TableState) (entities: EntityId list) =
        let owners =
            entities
            |> List.choose (fun e -> state.Characters |> Map.tryFind e |> Option.bind _.Owner)
            |> Set.ofList

        if owners.IsEmpty then GameMasters else SeatsAndGameMasters owners

    let private unavailable what =
        Error(Guards.refuse RejectionCode.itemUnavailable $"{what} is no longer there; look at the table and try again.")

    let private controls (state: TableState) (issuer: SeatId) (entity: EntityId) =
        match state.Characters |> Map.tryFind entity with
        | Some c -> c.Owner = Some issuer || Guards.isGameMaster state issuer
        | None -> false

    /// A game master brings `quantity` units of a card of the pinned package
    /// to a character, with a condition the package names or free text.
    let grant
        (catalog: DrawDecisions.Catalog)
        (context: DecisionContext)
        (state: TableState)
        (issuer: SeatId)
        (entity: EntityId)
        (card: CardDefinitionId)
        (quantity: int)
        (condition: string option)
        =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            let named = rule package card |> Option.map _.Conditions |> Option.defaultValue []

            match state.Characters |> Map.tryFind entity with
            | None -> Error(Guards.invalid "That character does not exist.")
            | Some _ when not (package.Cards |> List.exists (fun c -> c.Id = card)) ->
                Error(Guards.invalid "That possession is not defined in this table's rules.")
            | Some _ when quantity < 1 || quantity > MaxQuantity -> Error(Guards.invalid $"Give 1 to {MaxQuantity} units.")
            | Some _ when condition |> Option.exists blank -> Error(Guards.invalid "Name the condition, or leave it out.")
            | Some _ when condition |> Option.exists (fun c -> c.Length > 100) -> Error(Guards.invalid "A condition is at most 100 characters.")
            | Some _ when not named.IsEmpty && condition |> Option.exists (fun c -> not (List.contains c named)) ->
                Error(Guards.invalid ("The rules name these conditions: " + String.concat ", " named + "."))
            | Some _ ->
                let fact =
                    { Item = ItemId(context.NewId())
                      Definition = card
                      Quantity = quantity
                      Condition = condition |> Option.map _.Trim() }

                Ok [ Guards.decided (ownerAudience state [ entity ]) (PossessionGranted(fact, entity)) ])

    /// A controller drops units of an item their character holds into the
    /// current scene. Ownership first (another player's item is refused before
    /// anything about it is said), then the units still held, then the
    /// package's restriction.
    let drop
        (catalog: DrawDecisions.Catalog)
        (state: TableState)
        (issuer: SeatId)
        (item: ItemId)
        (holder: EntityId)
        (quantity: int)
        =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            match state.Characters |> Map.tryFind holder with
            | None -> Error(Guards.invalid "That character does not exist.")
            | Some c when c.Owner <> Some issuer -> Error(Guards.refuse RejectionCode.notAuthorized "That is not your character.")
            | Some _ when quantity < 1 -> Error(Guards.invalid "Drop at least one.")
            | Some _ ->
                match state.Items |> Map.tryFind item with
                | None -> unavailable "That item"
                | Some r when ItemLedger.heldBy holder r < quantity -> unavailable "That much of it"
                | Some r when restricted package r.Definition Undroppable ->
                    Error(Guards.refuse RejectionCode.itemRestricted "The rules do not let this be dropped.")
                | Some r ->
                    let scene = state.Scene |> Map.tryFind Location
                    Ok [ Guards.decided Table (PossessionDropped(factOf r quantity, holder, issuer, scene)) ])

    /// Units in the scene go into a character's hands: a game master may do
    /// it for anyone, a controller for their own character unless the rules
    /// leave recovery to the game master.
    let recover
        (catalog: DrawDecisions.Catalog)
        (state: TableState)
        (issuer: SeatId)
        (item: ItemId)
        (quantity: int)
        (target: EntityId)
        =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            let gm = Guards.isGameMaster state issuer

            match state.Characters |> Map.tryFind target with
            | None -> Error(Guards.invalid "That character does not exist.")
            | Some c when c.Owner <> Some issuer && not gm -> Error(Guards.refuse RejectionCode.notAuthorized "That is not your character.")
            | Some _ when quantity < 1 -> Error(Guards.invalid "Take at least one.")
            | Some _ ->
                match state.Items |> Map.tryFind item with
                | Some r when ItemLedger.units r InScene >= quantity ->
                    if not gm && restricted package r.Definition RecoverByGameMasterOnly then
                        Error(Guards.refuse RejectionCode.itemRestricted "Only a game master may take this back.")
                    else
                        Ok [ Guards.decided Table (PossessionRecovered(factOf r quantity, target, issuer)) ]
                | _ -> unavailable "That item")

    /// A controller (or a game master) gives units to another character.
    let transfer
        (catalog: DrawDecisions.Catalog)
        (state: TableState)
        (issuer: SeatId)
        (item: ItemId)
        (from: EntityId)
        (target: EntityId)
        (quantity: int)
        =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            if not (state.Characters.ContainsKey from) || not (state.Characters.ContainsKey target) then
                Error(Guards.invalid "That character does not exist.")
            elif from = target then
                Error(Guards.invalid "Choose another character to give it to.")
            elif not (controls state issuer from) then
                Error(Guards.refuse RejectionCode.notAuthorized "That is not your character.")
            elif quantity < 1 then
                Error(Guards.invalid "Give at least one.")
            else
                match state.Items |> Map.tryFind item with
                | Some r when ItemLedger.heldBy from r >= quantity ->
                    if restricted package r.Definition Untransferable then
                        Error(Guards.refuse RejectionCode.itemRestricted "The rules do not let this be given away.")
                    else
                        Ok [ Guards.decided (ownerAudience state [ from; target ]) (PossessionTransferred(factOf r quantity, from, target, issuer)) ]
                | _ -> unavailable "That item")
