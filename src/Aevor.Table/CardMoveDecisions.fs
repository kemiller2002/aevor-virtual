namespace Aevor.Table

open Aevor.Contracts

/// Face-down play, temporary removal, retrieval, transfers and named piles
/// (AV-032). A transfer changes ownership and visibility together: the event
/// that moves the card is delivered to the new owner.
[<RequireQualifiedAccess>]
module CardMoveDecisions =
    let private card (state: TableState) (id: CardCopyId) =
        if state.Retired.ContainsKey id then
            Error(Guards.invalid "That card was retired from its deck.")
        else
            state.Cards
            |> Map.tryFind id
            |> Option.map Ok
            |> Option.defaultValue (Error(Guards.invalid "That card does not exist."))

    let private with' (state: TableState) (issuer: SeatId) (id: CardCopyId) (work: Viewer -> CardCopy * Zone -> Result<Decided list, Refusal>) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.requireActive state |> Result.map (fun () -> v))
        |> Result.bind (fun v -> card state id |> Result.bind (work v))

    let private holder (zone: Zone) =
        match zone with
        | InHand seat -> Some seat
        | _ -> None

    let private seatsAndGms seat = SeatsAndGameMasters(set [ seat ])

    /// Plays a hand card face down: only its holder and the game masters see
    /// which card it is until it is turned up.
    let playFaceDown (state: TableState) (issuer: SeatId) (id: CardCopyId) =
        with' state issuer id (fun v (copy, zone) ->
            CardLifecycle.authorize v zone CardLifecycle.Play
            |> Result.bind (fun () -> CardLifecycle.transition zone CardLifecycle.Play)
            |> Result.map (fun next ->
                [ Guards.decided (seatsAndGms issuer) (CardMoved(copy, zone, next))
                  Guards.decided Table (CardFaceChanged(id, true)) ]))

    let turnUp (state: TableState) (issuer: SeatId) (id: CardCopyId) =
        with' state issuer id (fun v (copy, zone) ->
            match state.FaceDown |> Map.tryFind id with
            | None -> Error(Guards.refuse RejectionCode.wrongSourceZone "That card is not face down.")
            | Some by when by <> issuer && not (Role.isGameMaster v.Roles) ->
                Error(Guards.refuse RejectionCode.wrongOwner "Only the player who played it or a game master turns it up.")
            | Some _ ->
                Ok
                    [ Guards.decided Table (CardFaceChanged(id, false))
                      Guards.decided Table (CardMoved(copy, zone, zone)) ])

    /// Temporarily removes a card from play; it can be retrieved later.
    let remove (state: TableState) (issuer: SeatId) (id: CardCopyId) =
        with' state issuer id (fun v (copy, zone) ->
            CardLifecycle.authorize v zone CardLifecycle.Remove
            |> Result.bind (fun () ->
                match zone with
                | InPlay when not (Role.isGameMaster v.Roles) ->
                    Error(Guards.refuse RejectionCode.notAuthorized "Only a game master removes a card in play.")
                | _ -> CardLifecycle.transition zone CardLifecycle.Remove)
            |> Result.map (fun next ->
                let audience = match holder zone with Some s -> seatsAndGms s | None -> Table
                [ Guards.decided audience (CardMoved(copy, zone, next)) ]))

    let retrieve (state: TableState) (issuer: SeatId) (id: CardCopyId) (recipient: SeatId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () -> card state id)
        |> Result.bind (fun (copy, zone) ->
            if not (DrawDecisions.eligibleSeats state |> List.contains recipient) then
                Error(Guards.invalid "That seat cannot receive cards.")
            else
                CardLifecycle.transition zone (CardLifecycle.Retrieve recipient)
                |> Result.map (fun next -> [ Guards.decided (seatsAndGms recipient) (CardMoved(copy, zone, next)) ]))

    /// A holder gives a hand card to another seat, or a game master moves it.
    let transfer (catalog: DrawDecisions.Catalog) (state: TableState) (issuer: SeatId) (id: CardCopyId) (recipient: SeatId) =
        with' state issuer id (fun v (copy, zone) ->
            match zone with
            | InHand from when from <> issuer && not (Role.isGameMaster v.Roles) ->
                Error(Guards.refuse RejectionCode.wrongOwner "That card is in another participant's hand.")
            | InHand from when from = recipient -> Error(Guards.invalid "That card is already in that hand.")
            | InHand from ->
                if not (DrawDecisions.eligibleSeats state |> List.contains recipient) then
                    Error(Guards.invalid "That seat cannot receive cards.")
                else
                    Guards.package catalog state
                    |> Result.bind (fun package ->
                        if package.Settings.HandLimit |> Option.exists (fun l -> (TableState.hand recipient state).Length >= l) then
                            Error(Guards.invalid "That hand is full.")
                        else
                            Ok [ Guards.decided (SeatsAndGameMasters(set [ from; recipient ])) (CardMoved(copy, zone, InHand recipient)) ])
            | other -> Error(Guards.refuse RejectionCode.wrongSourceZone $"A card that is {other} cannot be transferred."))

    /// Moves a card to a named pile, for example a shared hand; its faces are
    /// visible to the table.
    let moveToPile (state: TableState) (issuer: SeatId) (id: CardCopyId) (pile: PileId) =
        with' state issuer id (fun v (copy, zone) ->
            match state.Piles |> Map.tryFind pile with
            | Some { Kind = NamedPile _ } ->
                let command = CardLifecycle.Discard pile

                CardLifecycle.authorize v zone command
                |> Result.bind (fun () ->
                    match zone with
                    | InPlay when not (Role.isGameMaster v.Roles) ->
                        Error(Guards.refuse RejectionCode.notAuthorized "Only a game master moves a card in play.")
                    | _ -> CardLifecycle.transition zone command)
                |> Result.map (fun next -> [ Guards.decided Table (CardMoved(copy, zone, next)) ])
            | Some _ -> Error(Guards.invalid "That is not a named pile.")
            | None -> Error(Guards.invalid "That pile does not exist."))
