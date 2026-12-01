namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// Rolls, rerolls and reveals (AV-018..AV-022). The faces are sampled once,
/// here, from the injected source and stored in the event; a retried command
/// is answered by the session host from the recorded outcome, never by
/// sampling again (AV-019).
[<RequireQualifiedAccess>]
module DiceDecisions =
    /// A player may not hide a roll from themselves; only game masters make
    /// rolls the table cannot inspect (AV-021).
    let private audienceAllowed (state: TableState) (roller: SeatId) (audience: Audience) =
        match audience with
        | ServerOnly -> Error(Guards.invalid "A roll cannot be hidden from everyone.")
        | _ when Guards.isGameMaster state roller -> Ok audience
        | Table -> Ok audience
        | Seats seats
        | SeatsAndGameMasters seats when seats.Contains roller -> Ok audience
        | _ -> Error(Guards.invalid "A player's roll must be visible to the player who made it.")

    /// The degrees of the room's pinned package; none when it has none or
    /// is not available (AV-024).
    let private degrees (catalog: PackageRevision -> RulesPackage option) (state: TableState) =
        state.Rules |> Option.bind catalog |> Option.map _.Degrees |> Option.defaultValue []

    let private sample (catalog: PackageRevision -> RulesPackage option) (context: DecisionContext) (state: TableState) (roller: SeatId) (request: RollRequest) =
        audienceAllowed state roller request.Audience
        |> Result.bind (fun _ ->
            DiceRules.roll context.DiceLimits context.Random roller (RollId(context.NewId ())) request
            |> Result.map (DiceRules.withDegree (degrees catalog state))
            |> Result.mapError (fun problem -> Guards.invalid problem))

    let roll (catalog: PackageRevision -> RulesPackage option) (context: DecisionContext) (state: TableState) (roller: SeatId) (request: RollRequest) =
        Guards.notPaused state
        |> Result.bind (fun () -> sample catalog context state roller request)
        |> Result.map (fun result -> [ Guards.decided request.Audience (DiceRolled result) ])

    /// A reroll is a new roll linked to the original; both stay visible
    /// (AV-022). Only the original roller or a game master may reroll.
    let reroll (catalog: PackageRevision -> RulesPackage option) (context: DecisionContext) (state: TableState) (issuer: SeatId) (original: RollId) (request: RollRequest) =
        Guards.notPaused state
        |> Result.bind (fun () ->
            match state.RollOwners |> Map.tryFind original with
            | None -> Error(Guards.invalid "That roll does not exist.")
            | Some owner when owner <> issuer && not (Guards.isGameMaster state issuer) ->
                Error(Guards.refuse RejectionCode.notAuthorized "Only the roller or a game master can reroll.")
            | Some _ -> sample catalog context state issuer request)
        |> Result.map (fun result ->
            [ Guards.decided request.Audience (DiceRolled(DiceRules.linkTo original result)) ])

    /// Revealing publishes the original result, unchanged, to a wider
    /// audience (AV-021). The reveal is recorded, and the stored result is
    /// delivered again under the new audience so a seat that could not see
    /// the first delivery now receives the faces.
    let reveal (state: TableState) (issuer: SeatId) (roll: RollId) (audience: Audience) =
        Guards.notPaused state
        |> Result.bind (fun () ->
            match state.Rolls |> Map.tryFind roll, state.RollOwners |> Map.tryFind roll with
            | Some result, Some owner ->
                if owner <> issuer && not (Guards.isGameMaster state issuer) then
                    Error(Guards.refuse RejectionCode.notAuthorized "Only the roller or a game master can reveal a roll.")
                else
                    let current = state.RollAudiences |> Map.tryFind roll |> Option.defaultValue ServerOnly

                    if Audience.widen current audience = current then
                        Error(Guards.invalid "That roll is already visible to that audience.")
                    else
                        Ok
                            [ Guards.decided audience (RollRevealed(roll, audience))
                              Guards.decided audience (DiceRolled result) ]
            | _ -> Error(Guards.invalid "That roll does not exist."))
