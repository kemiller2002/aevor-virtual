namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// Moving cards between zones (AV-025..AV-031): shuffle, play, discard and
/// the GM's encounter reveal. Ownership and the source zone are validated
/// before any copy moves (AV-027).
[<RequireQualifiedAccess>]
module CardDecisions =
    let private copy (state: TableState) (id: CardCopyId) =
        state.Cards
        |> Map.tryFind id
        |> Option.map Ok
        |> Option.defaultValue (Error(Guards.invalid "That card does not exist."))

    let private actor (state: TableState) (seat: SeatId) = Guards.requireSeat state seat

    /// Shuffles a digital pile; its new order is recorded server-side only.
    let shuffle (context: DecisionContext) (state: TableState) (issuer: SeatId) (pile: PileId) =
        Guards.requireActive state
        |> Result.bind (fun () -> actor state issuer)
        |> Result.bind (fun v ->
            match state.Piles |> Map.tryFind pile with
            | None -> Error(Guards.invalid "That pile does not exist.")
            | Some { Custody = Physical _ } -> Error(Guards.invalid "A physical pile is shuffled at the table.")
            | Some { Kind = DiscardPile } -> Error(Guards.invalid "A discard pile is not shuffled.")
            | Some { Kind = PersonalDeck owner } when owner <> issuer && not (Role.isGameMaster v.Roles) ->
                Error(Guards.refuse RejectionCode.wrongOwner "That is another player's deck.")
            | Some _ when not (Role.isGameMaster v.Roles) && not (match state.Piles[pile].Kind with PersonalDeck _ -> true | _ -> false) ->
                Error(Guards.refuse RejectionCode.notAuthorized "Only a game master can shuffle a shared pile.")
            | Some _ ->
                let order = RandomSource.shuffle context.Random (TableState.order pile state)

                Ok
                    [ Guards.decided Table (PileShuffled pile)
                      Guards.decided ServerOnly (PileOrderSet(pile, order)) ])

    /// Plays a card from the holder's hand into play, visible to the table.
    let play (state: TableState) (issuer: SeatId) (id: CardCopyId) =
        Guards.requireActive state
        |> Result.bind (fun () -> actor state issuer)
        |> Result.bind (fun v ->
            copy state id
            |> Result.bind (fun (card, zone) ->
                CardLifecycle.authorize v zone CardLifecycle.Play
                |> Result.bind (fun () -> CardLifecycle.transition zone CardLifecycle.Play)
                |> Result.map (fun next -> [ Guards.decided Table (CardMoved(card, zone, next)) ])))

    /// Discards from a hand or from play to the copy's own discard pile. A
    /// card in play is discarded by a game master.
    let discard (state: TableState) (issuer: SeatId) (id: CardCopyId) =
        Guards.requireActive state
        |> Result.bind (fun () -> actor state issuer)
        |> Result.bind (fun v ->
            copy state id
            |> Result.bind (fun (card, zone) ->
                match state.Homes |> Map.tryFind id with
                | None -> Error(Guards.invalid "That card has no discard pile.")
                | Some home ->
                    let pile = TableState.discardOf home
                    let command = CardLifecycle.Discard pile

                    CardLifecycle.authorize v zone command
                    |> Result.bind (fun () ->
                        match zone with
                        | InPlay when not (Role.isGameMaster v.Roles) ->
                            Error(Guards.refuse RejectionCode.notAuthorized "Only a game master can discard a card in play.")
                        | _ -> Ok())
                    |> Result.bind (fun () -> CardLifecycle.transition zone command)
                    |> Result.map (fun next ->
                        let audience =
                            match state.Piles |> Map.tryFind pile with
                            | Some p -> if p.FaceAudience = Table then Table else (match zone with InHand s -> SeatsAndGameMasters(set [ s ]) | _ -> GameMasters)
                            | None -> Table

                        [ Guards.decided audience (CardMoved(card, zone, next)) ])))

    /// The GM reveals the encounter card for the current exchange (AV-029).
    let revealEncounter (state: TableState) (issuer: SeatId) (pile: PileId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.requireActive state)
        |> Result.bind (fun () ->
            match state.ActiveEncounter, state.Piles |> Map.tryFind pile with
            | None, _ -> Error(Guards.invalid "Start an encounter before revealing its card.")
            | _, None -> Error(Guards.invalid "That pile does not exist.")
            | _, Some p when p.Kind <> EncounterDeck -> Error(Guards.refuse RejectionCode.wrongSourceZone "That is not the encounter deck.")
            | Some enc, Some _ ->
                match TableState.order pile state with
                | [] -> Error(Guards.invalid "The encounter deck is empty.")
                | top :: _ ->
                    let revealed = fst state.Cards[top]
                    let discard = TableState.discardOf pile

                    let previous =
                        state.Encounters[enc].Card
                        |> Option.map (fun card -> Guards.decided Table (CardMoved(card, InPlay, InPile discard)))
                        |> Option.toList

                    Ok(previous @ [ Guards.decided Table (EncounterCardRevealed(revealed, pile)) ]))
