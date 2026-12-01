namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// Characters, resources, rulings and corrections (AV-011, AV-034, AV-035,
/// AV-050).
[<RequireQualifiedAccess>]
module CharacterDecisions =
    let private blank (text: string) = System.String.IsNullOrWhiteSpace text

    let add (context: DecisionContext) (state: TableState) (issuer: SeatId) (name: string) (owner: SeatId option) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v ->
            if blank name then
                Error(Guards.invalid "A character needs a name.")
            elif not (Role.isGameMaster v.Roles) && owner <> Some issuer then
                Error(Guards.refuse RejectionCode.notAuthorized "You can add a character only for your own seat.")
            elif owner |> Option.exists (fun s -> (Guards.viewer state s).IsNone) then
                Error(Guards.invalid "That seat is not at this table.")
            else
                Ok [ Guards.decided Table (CharacterAdded(EntityId(context.NewId ()), name, owner)) ])

    /// Applies a resource change. The owner may change their own character's
    /// resources and a game master any (the authorized exception, AV-035);
    /// the package's range always holds.
    let adjust
        (catalog: DrawDecisions.Catalog)
        (state: TableState)
        (issuer: SeatId)
        (entity: EntityId)
        (resource: string)
        (delta: int)
        =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.notPaused state |> Result.map (fun () -> v))
        |> Result.bind (fun v ->
            match state.Characters |> Map.tryFind entity with
            | None -> Error(Guards.invalid "That character does not exist.")
            | Some c when c.Owner <> Some issuer && not (Role.isGameMaster v.Roles) ->
                Error(Guards.refuse RejectionCode.notAuthorized "That is not your character.")
            | Some _ ->
                // A pooled resource changes the group's shared balance (AV-038).
                let holder = Entities.poolFor state entity resource

                Guards.package catalog state
                |> Result.bind (fun package ->
                    ResourceRules.find package resource
                    |> Result.bind (fun definition -> ResourceRules.preview definition (Entities.balance package state entity resource) delta)
                    |> Result.mapError Guards.invalid
                    |> Result.map (fun p -> [ Guards.decided Table (ResourceAdjusted(holder, resource, p.Before, p.After)) ])))

    /// A manual ruling recorded as data (AV-011). Its mechanical changes are
    /// the resource, card and window commands issued with it.
    let ruling (context: DecisionContext) (state: TableState) (issuer: SeatId) (text: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () ->
            if blank text then
                Error(Guards.invalid "A ruling needs text.")
            else
                Ok [ Guards.decided Table (RulingRecorded(RulingId(context.NewId ()), text)) ])

    /// A correction is a new linked event; it cannot undo a disclosure
    /// (AV-050).
    let correct (state: TableState) (issuer: SeatId) (target: EventId) (explanation: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ ->
            match state.EventAudiences |> Map.tryFind target with
            | None -> Error(Guards.invalid "That event does not exist.")
            | Some _ when blank explanation -> Error(Guards.invalid "A correction needs an explanation.")
            | Some audience ->
                let disclosed =
                    match audience with
                    | Table
                    | Seats _
                    | SeatsAndGameMasters _ -> true
                    | GameMasters
                    | ServerOnly -> false

                Ok [ Guards.decided audience (EventCorrected(target, explanation, disclosed)) ])

    /// A game master gives a character a possession or takes it away
    /// (AV-042). A possession is a card of the pinned package. It is the
    /// owner's to see, with the game masters; the table does not receive it.
    let changePossession
        (catalog: DrawDecisions.Catalog)
        (state: TableState)
        (issuer: SeatId)
        (entity: EntityId)
        (item: CardDefinitionId)
        (held: bool)
        =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun package ->
            match state.Characters |> Map.tryFind entity with
            | None -> Error(Guards.invalid "That character does not exist.")
            | Some _ when not (package.Cards |> List.exists (fun c -> c.Id = item)) ->
                Error(Guards.invalid "That possession is not defined in this table's rules.")
            | Some c when held && List.contains item c.Possessions -> Error(Guards.invalid "The character already has that possession.")
            | Some c when not held && not (List.contains item c.Possessions) -> Error(Guards.invalid "The character does not have that possession.")
            | Some c ->
                let audience =
                    match c.Owner with
                    | Some owner -> SeatsAndGameMasters(set [ owner ])
                    | None -> GameMasters

                Ok [ Guards.decided audience (PossessionChanged(entity, item, held)) ])

    /// A game master hands a character to another seat (AV-109).
    let changeController (state: TableState) (issuer: SeatId) (entity: EntityId) (seat: SeatId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () ->
            match state.Characters |> Map.tryFind entity with
            | None -> Error(Guards.invalid "That character does not exist.")
            | Some c when c.Owner = Some seat -> Error(Guards.invalid "That seat already controls the character.")
            | Some _ when not (DrawDecisions.eligibleSeats state |> List.contains seat) -> Error(Guards.invalid "That seat cannot take a character.")
            | Some c ->
                // A seat that takes a character over learns what it holds, except
                // what is kept for the game masters (DF-AEVOR-2026-0017).
                let disclosed =
                    [ for r in ItemLedger.held entity state.Items do
                          if r.Visibility = OwnerAndGameMasters then
                              yield { Item = r.Id; Definition = r.Definition; Quantity = ItemLedger.heldBy entity r; Condition = r.Condition } ]

                Ok(
                    Guards.decided Table (ControllerChanged(entity, c.Owner, seat))
                    :: (if disclosed.IsEmpty then [] else [ Guards.decided (SeatsAndGameMasters(set [ seat ])) (PossessionsDisclosed(entity, disclosed)) ])
                ))
