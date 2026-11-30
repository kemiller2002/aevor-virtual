namespace Aevor.Rules

open Aevor.Contracts

/// Dice evaluation (AV-018..AV-020, AV-062). Pure apart from the injected
/// RandomSource; the same expression and faces always give the same result.
[<RequireQualifiedAccess>]
module DiceRules =
    /// Bounds a room applies to every roll (AV-062). Package data may narrow
    /// them; it may not widen them past the host's configured ceiling.
    type Limits =
        { MaxDice: int
          MaxSides: int
          MaxModifier: int }

    let defaultLimits =
        { MaxDice = 50
          MaxSides = 1000
          MaxModifier = 1000 }

    let validate (limits: Limits) (expression: DiceExpression) : Result<DiceExpression, string> =
        let dice = expression.Groups |> List.sumBy _.Count

        if List.isEmpty expression.Groups then
            Error "A roll needs at least one die."
        elif expression.Groups |> List.exists (fun g -> g.Count < 1 || g.Sides < 2) then
            Error "Each group needs at least one die with at least two sides."
        elif dice > limits.MaxDice then
            Error $"A roll may use at most {limits.MaxDice} dice."
        elif expression.Groups |> List.exists (fun g -> g.Sides > limits.MaxSides) then
            Error $"A die may have at most {limits.MaxSides} sides."
        elif abs expression.Modifier > limits.MaxModifier then
            Error $"A modifier may be at most {limits.MaxModifier}."
        else
            Ok expression

    let private total (faces: DieFace list) modifier =
        (faces |> List.sumBy _.Face) + modifier

    /// The faces the expression needs, in group order.
    let private sides (expression: DiceExpression) =
        expression.Groups |> List.collect (fun g -> List.replicate g.Count g.Sides)

    /// Samples a roll once. Manual faces (a physical roll) are validated and
    /// recorded as player-entered instead of sampled (AV-020).
    let roll
        (limits: Limits)
        (source: RandomSource)
        (roller: SeatId)
        (id: RollId)
        (request: RollRequest)
        : Result<DiceResult, string> =
        validate limits request.Expression
        |> Result.bind (fun expression ->
            let needed = sides expression

            let faces =
                match request.ManualFaces with
                | None -> Ok(needed |> List.map (fun s -> { Sides = s; Face = RandomSource.face source s }), ServerSampled)
                | Some manual when manual.Length <> needed.Length -> Error $"Enter exactly {needed.Length} faces."
                | Some manual when List.exists2 (fun f s -> f < 1 || f > s) manual needed ->
                    Error "An entered face is outside its die's range."
                | Some manual -> Ok(List.map2 (fun f s -> { Sides = s; Face = f }) manual needed, PlayerEntered roller)

            faces
            |> Result.map (fun (faces, source) ->
                { Roll = id
                  Expression = expression
                  Faces = faces
                  Modifier = expression.Modifier
                  Total = total faces expression.Modifier
                  Interpretation = None
                  Source = source
                  Replaces = None }))
