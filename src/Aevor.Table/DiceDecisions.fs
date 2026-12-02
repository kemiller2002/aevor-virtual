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

    /// The preset a request names, from the room's pinned package, and the
    /// degree table it references (AV-024, DF-AEVOR-2026-0015). A plain roll
    /// names none and gets none: faces, modifier and total only. The roll
    /// must be the preset's own expression, so a table never judges dice it
    /// was not written for.
    let private presetOf (catalog: PackageRevision -> RulesPackage option) (state: TableState) (request: RollRequest) =
        match request.Preset with
        | None -> Ok None
        | Some id ->
            match state.Rules |> Option.bind (fun rev -> catalog rev |> Option.map (fun p -> rev, p)) with
            | None -> Error(Guards.invalid "This room's rules are not available, so a preset cannot be used.")
            | Some(rev, package) ->
                match package.DicePresets |> List.tryFind (fun p -> p.Id = id) with
                | None -> Error(Guards.invalid $"'{id}' is not a dice preset of this room's rules.")
                | Some preset when preset.Expression <> request.Expression ->
                    Error(Guards.invalid $"The dice do not match the '{id}' preset.")
                | Some preset ->
                    match preset.DegreeTable with
                    | None -> Ok(Some(rev, preset, None))
                    | Some table ->
                        match package.DegreeTables |> List.tryFind (fun t -> t.Id = table) with
                        | Some t -> Ok(Some(rev, preset, Some t))
                        | None -> Error(Guards.invalid $"The '{id}' preset names a degree table this room's rules do not define.")

    let private sample (catalog: PackageRevision -> RulesPackage option) (context: DecisionContext) (state: TableState) (roller: SeatId) (request: RollRequest) =
        audienceAllowed state roller request.Audience
        |> Result.bind (fun _ -> presetOf catalog state request)
        |> Result.bind (fun preset ->
            DiceRules.roll context.DiceLimits context.Random roller (RollId(context.NewId ())) request
            |> Result.map (fun result ->
                match preset with
                | Some(rev, p, table) -> DiceRules.withPreset rev p table result
                | None -> result)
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

    /// The audience both rolls share: the table when both are the table's,
    /// otherwise exactly the seats that may read both. The margin reveals how
    /// two totals relate, so it goes no wider than they do (AV-021, AV-060).
    let private sharedBetween (state: TableState) (a: Audience) (b: Audience) =
        if a = Table && b = Table then
            Table
        else
            state.Seats.Keys
            |> Seq.choose (Guards.viewer state)
            |> Seq.filter (fun v -> Audience.admits v a && Audience.admits v b)
            |> Seq.map _.Seat
            |> Set.ofSeq
            |> Seats

    let private sharedAudience (state: TableState) (first: RollId) (second: RollId) =
        let audienceOf roll = state.RollAudiences |> Map.tryFind roll |> Option.defaultValue ServerOnly
        sharedBetween state (audienceOf first) (audienceOf second)

    /// Compares two stored rolls for an opposed check and records the margin
    /// and, when the first roll's preset names a table on the opposed margin,
    /// the degree it reaches (AV-023, AV-024, DF-AEVOR-2026-0015). The table
    /// is the one the first roll was made under (its recorded revision), not
    /// whatever the room is pinned to now, and the degree is copied into the
    /// event, so it never changes afterwards. A roll that used no preset, or a
    /// preset without a table on the margin, has a margin and no degree.
    let resolveOpposed (catalog: PackageRevision -> RulesPackage option) (state: TableState) (issuer: SeatId) (first: RollId) (second: RollId) =
        Guards.notPaused state
        |> Result.bind (fun () ->
            let reader = Guards.viewer state issuer
            let reads roll = reader |> Option.exists (fun v -> state.RollAudiences |> Map.tryFind roll |> Option.exists (Audience.admits v))

            match state.Rolls |> Map.tryFind first, state.Rolls |> Map.tryFind second with
            | _ when first = second -> Error(Guards.invalid "Compare two different rolls.")
            | Some a, Some b when reads first && reads second ->
                if not (Guards.isGameMaster state issuer) && state.RollOwners |> Map.tryFind first <> Some issuer then
                    Error(Guards.refuse RejectionCode.notAuthorized "Only the first roller or a game master can compare these rolls.")
                elif state.Opposed.ContainsKey first then
                    Error(Refusal.illegal "Comparing rolls" "that roll was already compared")
                else
                    let table =
                        a.Preset
                        |> Option.bind (fun p ->
                            p.DegreeTable
                            |> Option.bind (fun id -> catalog p.Rules |> Option.bind (fun pkg -> pkg.DegreeTables |> List.tryFind (fun t -> t.Id = id))))

                    match a.Preset |> Option.bind _.DegreeTable, table with
                    | Some _, None -> Error(Guards.invalid "The rules the first roll was made under are not available, so its degree cannot be worked out.")
                    | _ ->
                        let margin = DiceRules.margin a b

                        let degree =
                            table |> Option.filter (fun t -> t.Basis = OpposedMargin) |> Option.bind (fun t -> DiceRules.degreeOf t.Degrees margin)

                        Ok [ Guards.decided (sharedAudience state first second) (OpposedResolved { First = first; Second = second; Margin = margin; Degree = degree }) ]
            | _ -> Error(Guards.invalid "That roll does not exist."))

    /// Settles a roll against a fixed difficulty the game master selects
    /// (decision 15, DF-AEVOR-2026-0015). Only a preset that declares support,
    /// by naming a degree table on the target margin, can be settled this way;
    /// the table is the one the roll was made under, and the margin and degree
    /// are copied into the event so they never change. The outcome reaches the
    /// seats that can read the roll and that the game master's `reveal` choice
    /// names, plus the game master who set the target, so a target is never
    /// published to a seat that was not chosen. A settled roll is settled once;
    /// correcting the settlement reopens it.
    let resolveAgainstTarget (catalog: PackageRevision -> RulesPackage option) (state: TableState) (issuer: SeatId) (roll: RollId) (target: int) (reveal: Audience) =
        Guards.notPaused state
        |> Result.bind (fun () ->
            let reader = Guards.viewer state issuer

            match state.Rolls |> Map.tryFind roll with
            | Some result when reader |> Option.exists (fun v -> state.RollAudiences |> Map.tryFind roll |> Option.exists (Audience.admits v)) ->
                if not (Guards.isGameMaster state issuer) then
                    Error(Guards.refuse RejectionCode.notAuthorized "Only a game master selects a target.")
                elif state.Targets.ContainsKey roll then
                    Error(Refusal.illegal "Settling a roll" "that roll was already settled against a target")
                else
                    let table =
                        result.Preset
                        |> Option.bind (fun p ->
                            p.DegreeTable
                            |> Option.bind (fun id -> catalog p.Rules |> Option.bind (fun pkg -> pkg.DegreeTables |> List.tryFind (fun t -> t.Id = id))))

                    match table with
                    | Some t when t.Basis = TargetMargin ->
                        let margin = result.Total - target
                        let allowed = sharedBetween state (state.RollAudiences |> Map.tryFind roll |> Option.defaultValue ServerOnly) reveal

                        let audience =
                            match allowed with
                            | Seats seats -> Seats(seats.Add issuer)
                            | other -> other

                        Ok [ Guards.decided audience (TargetResolved { Roll = roll; Target = target; Margin = margin; Degree = DiceRules.degreeOf t.Degrees margin }) ]
                    | _ -> Error(Guards.invalid "This roll's preset does not declare a fixed difficulty.")
            | _ -> Error(Guards.invalid "That roll does not exist."))
