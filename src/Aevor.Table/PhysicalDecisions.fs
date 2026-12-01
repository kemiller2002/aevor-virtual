namespace Aevor.Table

open Aevor.Contracts

/// Physical custody (AV-134, AV-135). A physical pile is dealt by hand at the
/// table; its operator records what actually happened, once, and confirms the
/// pile after a pause because the server cannot know its order.
[<RequireQualifiedAccess>]
module PhysicalDecisions =
    let private pileOf (state: TableState) (issuer: SeatId) (pile: PileId) =
        match state.Piles |> Map.tryFind pile with
        | None -> Error(Guards.invalid "That pile does not exist.")
        | Some { Custody = Physical operator } when operator = issuer || Guards.isGameMaster state issuer -> Ok pile
        | Some { Custody = Physical _ } ->
            Error(Guards.refuse RejectionCode.notAuthorized "Only the pile's operator records physical actions.")
        | Some _ -> Error(Guards.invalid "That pile is dealt by the server.")

    /// Records an actual draw. The same copy cannot be recorded twice: once it
    /// has left the pile its zone refuses a second record, so a retry under a
    /// new command id changes nothing.
    let draw (state: TableState) (issuer: SeatId) (pile: PileId) (recipient: SeatId) (card: CardCopyId) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () -> pileOf state issuer pile)
        |> Result.bind (fun _ ->
            if not (DrawDecisions.eligibleSeats state |> List.contains recipient) then
                Error(Guards.invalid "That seat cannot receive cards.")
            else
                match state.Cards |> Map.tryFind card with
                | Some(copy, InPile p) when p = pile ->
                    CardLifecycle.transition (InPile p) (CardLifecycle.Draw recipient)
                    |> Result.map (fun next ->
                        [ Guards.decided (SeatsAndGameMasters(set [ recipient ])) (CardMoved(copy, InPile p, next)) ])
                | Some(_, zone) ->
                    Error(Guards.refuse RejectionCode.wrongSourceZone $"That card is not in the pile; it is {zone}.")
                | None -> Error(Guards.invalid "That card does not exist."))

    /// The operator confirms the cards still in the pile and their order. The
    /// set must match what the table records, so a card that left is recorded
    /// first (AV-135).
    let confirm (state: TableState) (issuer: SeatId) (pile: PileId) (remaining: CardCopyId list) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> pileOf state issuer pile)
        |> Result.bind (fun _ ->
            let inPile =
                state.Cards
                |> Map.filter (fun _ (_, zone) -> zone = InPile pile)
                |> Map.keys
                |> Set.ofSeq

            if (List.distinct remaining).Length <> remaining.Length then
                Error(Guards.invalid "Each card can be listed once.")
            elif Set.ofList remaining <> inPile then
                Error(Guards.invalid $"The pile should hold {inPile.Count} cards; record any card that left it first.")
            else
                Ok [ Guards.decided GameMasters (PhysicalPileConfirmed(pile, remaining)) ])

    /// A pause or break marks every physical pile whose order was known
    /// unknown again (AV-135).
    let markUnknown (state: TableState) : Decided list =
        state.Piles
        |> Map.toList
        |> List.choose (fun (id, pile) ->
            match pile.Custody with
            | Physical _ when not (state.UnknownOrder.Contains id) -> Some(Guards.decided GameMasters (PhysicalOrderUnknown id))
            | _ -> None)
