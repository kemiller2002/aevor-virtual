namespace Aevor.Table

open Aevor.Contracts

/// Choices (AV-024, AV-033, AV-041): an optional effect a player may take, an
/// unresolved outcome only a game master settles, or a proposed fictional
/// detail. Each is decided once, by a named seat, so reconnecting cannot apply
/// it twice.
[<RequireQualifiedAccess>]
module ChoiceDecisions =
    let private audience (kind: ChoiceKind) (decider: SeatId option) =
        match kind, decider with
        | OptionalEffect, Some seat -> SeatsAndGameMasters(set [ seat ])
        | _ -> Table

    let raise (context: DecisionContext) (state: TableState) (issuer: SeatId) (kind: ChoiceKind) (text: string) (subject: RollId option) (decider: SeatId option) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.requireActive state |> Result.map (fun () -> v))
        |> Result.bind (fun v ->
            let gm = Role.isGameMaster v.Roles

            if System.String.IsNullOrWhiteSpace text then
                Error(Guards.invalid "Describe the choice.")
            elif subject |> Option.exists (fun r -> not (state.Rolls.ContainsKey r)) then
                Error(Guards.invalid "That roll does not exist.")
            elif decider |> Option.exists (fun s -> (Guards.viewer state s).IsNone) then
                Error(Guards.invalid "That seat is not at this table.")
            else
                match kind with
                | ProposedDetail -> Ok()
                | OptionalEffect when not gm -> Error(Guards.refuse RejectionCode.notAuthorized "Only a game master offers an optional effect.")
                | UnresolvedOutcome when not gm -> Error(Guards.refuse RejectionCode.notAuthorized "Only a game master records an unresolved outcome.")
                | OptionalEffect when decider.IsNone -> Error(Guards.invalid "Say which seat the optional effect is for.")
                | _ -> Ok()
                |> Result.map (fun () ->
                    let decider = if kind = ProposedDetail then None else decider

                    [ Guards.decided (audience kind decider) (ChoiceRaised(ChoiceId(context.NewId ()), kind, text, subject, decider, issuer)) ]))

    let resolve (state: TableState) (issuer: SeatId) (id: ChoiceId) (resolution: ChoiceResolution) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.requireActive state |> Result.map (fun () -> v))
        |> Result.bind (fun v ->
            match state.Choices |> Map.tryFind id with
            | None -> Error(Guards.invalid "That choice does not exist.")
            | Some c when c.Resolution.IsSome -> Error(Refusal.illegal "Deciding" "the choice was already decided")
            | Some c ->
                let gm = Role.isGameMaster v.Roles

                let allowed =
                    match c.Kind, resolution with
                    | _, _ when gm -> true
                    | OptionalEffect, (ChoiceAccepted | ChoiceDeclined) -> c.Decider = Some issuer
                    | _ -> false

                if not allowed then
                    Error(Guards.refuse RejectionCode.notAuthorized "Only a game master or the seat it is for can decide that.")
                else
                    match c.Kind, resolution with
                    | UnresolvedOutcome, (ChoiceAccepted | ChoiceDeclined | ChoiceAmended _) ->
                        Error(Guards.invalid "An unresolved outcome is settled with a recorded ruling.")
                    | _, ChoiceAmended text when System.String.IsNullOrWhiteSpace text -> Error(Guards.invalid "Say what the amendment is.")
                    | ProposedDetail, _
                    | UnresolvedOutcome, _
                    | OptionalEffect, _ ->
                        match resolution with
                        | ChoiceRuled ruling when not (state.Rulings.ContainsKey ruling) ->
                            Error(Guards.invalid "Record the ruling first; that ruling does not exist.")
                        | ChoiceAmended _ when c.Kind <> ProposedDetail -> Error(Guards.invalid "Only a proposed detail can be amended.")
                        | _ ->
                            Ok [ Guards.decided (audience c.Kind c.Decider) (ChoiceResolved(id, resolution, issuer)) ])
