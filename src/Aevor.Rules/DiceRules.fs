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

    /// The typed operations this engine version interprets (AV-016, AV-023).
    /// A package names one as text, `name` or `name:n`; a name this version
    /// does not know fails package validation (AV-012). Names never change
    /// meaning once published: a new behaviour is a new name, so older
    /// packages replay as they were.
    type Operation =
        | KeepHighest of int
        | KeepLowest of int
        | DropHighest of int
        | DropLowest of int
        /// Count faces at or above the threshold; the count is the result.
        | SuccessesAtLeast of int
        /// The total meets the threshold: reported as success or failure.
        | TotalAtLeast of int
        /// A die showing its highest face adds another die, at most `cap`
        /// extra dice in all.
        | Explode of cap: int

    let parseOperation (name: string) : Result<Operation, string> =
        let unknown = Error $"Operation '{name}' is not supported by this rules engine."

        match name.Split ':' |> List.ofArray with
        | [ kind; n ] ->
            match System.Int32.TryParse n with
            | true, value when value >= 1 ->
                match kind with
                | "keep-highest" -> Ok(KeepHighest value)
                | "keep-lowest" -> Ok(KeepLowest value)
                | "drop-highest" -> Ok(DropHighest value)
                | "drop-lowest" -> Ok(DropLowest value)
                | "successes-at-least" -> Ok(SuccessesAtLeast value)
                | "total-at-least" -> Ok(TotalAtLeast value)
                | "explode" -> Ok(Explode value)
                | _ -> unknown
            | _ -> unknown
        | _ -> unknown

    let isSupported (name: string) = (parseOperation name).IsOk

    /// The expression as shown in the preview before submission (AV-018),
    /// for example "2d6+1" or "d20-2".
    let describe (expression: DiceExpression) : string =
        let groups =
            expression.Groups
            |> List.map (fun g -> if g.Count = 1 then $"d{g.Sides}" else $"{g.Count}d{g.Sides}")
            |> String.concat "+"

        let modifier =
            if expression.Modifier > 0 then $"+{expression.Modifier}"
            elif expression.Modifier < 0 then $"{expression.Modifier}"
            else ""

        let operation =
            expression.Operation |> Option.map (fun o -> $" ({o})") |> Option.defaultValue ""

        groups + modifier + operation

    let validate (limits: Limits) (expression: DiceExpression) : Result<DiceExpression, string> =
        let dice = expression.Groups |> List.sumBy _.Count

        if expression.Operation |> Option.exists (fun o -> not (isSupported o)) then
            Error $"This room cannot interpret the operation '{expression.Operation.Value}'."
        elif expression.Operation |> Option.bind (parseOperation >> Result.toOption) |> Option.exists (function Explode cap -> cap > limits.MaxDice | _ -> false) then
            Error $"Exploding dice are capped at {limits.MaxDice} extra dice."
        elif List.isEmpty expression.Groups then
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

    let private join (faces: DieFace list) = faces |> List.map (fun f -> string f.Face) |> String.concat ", "

    /// The total and the interpretation of the faces under an operation. The
    /// raw faces are always kept whole; this only says what they mean (AV-020).
    let evaluate (operation: Operation option) (faces: DieFace list) (modifier: int) : int * string option =
        let ranked = faces |> List.sortBy _.Face

        let kept (picked: DieFace list) label =
            let sum = (picked |> List.sumBy _.Face) + modifier
            sum, Some $"{label}: kept {join picked} of {join faces}"

        match operation with
        | None
        | Some(Explode _) -> total faces modifier, None
        | Some(KeepHighest n) -> kept (ranked |> List.rev |> List.truncate n |> List.sortBy _.Face) $"keep highest {n}"
        | Some(KeepLowest n) -> kept (ranked |> List.truncate n) $"keep lowest {n}"
        | Some(DropHighest n) -> kept (ranked |> List.rev |> List.skip (min n faces.Length) |> List.sortBy _.Face) $"drop highest {n}"
        | Some(DropLowest n) -> kept (ranked |> List.skip (min n faces.Length)) $"drop lowest {n}"
        | Some(SuccessesAtLeast t) ->
            let hits = faces |> List.filter (fun f -> f.Face >= t) |> List.length
            hits + modifier, Some $"{hits} success(es) at {t} or more"
        | Some(TotalAtLeast t) ->
            let sum = total faces modifier
            sum, Some(if sum >= t then $"success: {sum} meets {t}" else $"failure: {sum} is below {t}")

    /// The degree of a table that a value reaches, if any (AV-024). Degrees
    /// are data: the package names them and their thresholds, and validation
    /// keeps them from overlapping, so at most one matches. Bounds are
    /// inclusive.
    let degreeOf (degrees: DegreeDefinition list) (value: int) : RolledDegree option =
        degrees
        |> List.tryFind (fun d -> d.AtLeast |> Option.forall (fun n -> value >= n) && d.AtMost |> Option.forall (fun n -> value <= n))
        |> Option.map (fun d -> { Id = d.Id; Label = d.Label })

    /// Records what a preset roll means: the preset it used and, when its
    /// table measures the roll's own total, the degree that total reaches.
    /// A table measuring an opposed margin leaves the degree open until the
    /// comparison is known (DF-AEVOR-2026-0015).
    let withPreset (rules: PackageRevision) (preset: DicePreset) (table: DegreeTable option) (result: DiceResult) : DiceResult =
        { result with
            Preset = Some { Id = preset.Id; Rules = rules; DegreeTable = table |> Option.map _.Id }
            Degree =
              match table with
              | Some t when t.Basis = RollTotal -> degreeOf t.Degrees result.Total
              | _ -> None }

    /// The outcome of an opposed check between two stored rolls (AV-023).
    type Opposed =
        | FirstWins of margin: int
        | SecondWins of margin: int
        | Tie

    /// The first total minus the second: positive when the first roll won.
    let margin (first: DiceResult) (second: DiceResult) = first.Total - second.Total

    let opposed (first: DiceResult) (second: DiceResult) : Opposed =
        if first.Total > second.Total then FirstWins(first.Total - second.Total)
        elif second.Total > first.Total then SecondWins(second.Total - first.Total)
        else Tie

    /// Extra dice for exploding: every die at its highest face adds one more
    /// of the same size, and the new dice may explode too, up to `cap` extras.
    let private explode (source: RandomSource) (cap: int) (faces: DieFace list) =
        let rec go (pending: DieFace list) extras (acc: DieFace list) =
            match pending with
            | [] -> acc
            | die :: rest when die.Face = die.Sides && extras < cap ->
                let more = { Sides = die.Sides; Face = RandomSource.face source die.Sides }
                go (rest @ [ more ]) (extras + 1) (acc @ [ more ])
            | _ :: rest -> go rest extras acc

        faces @ go faces 0 []

    /// The faces the expression needs, in group order.
    let private sides (expression: DiceExpression) =
        expression.Groups |> List.collect (fun g -> List.replicate g.Count g.Sides)

    /// Links a replacement to the roll it replaces. Both stay visible (AV-022).
    let linkTo (original: RollId) (result: DiceResult) = { result with Replaces = Some original }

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

            let operation = expression.Operation |> Option.bind (parseOperation >> Result.toOption)

            let faces =
                match request.ManualFaces, operation with
                | Some _, Some(Explode _) -> Error "Exploding dice are sampled by the server; enter ordinary rolls without that operation."
                | None, _ ->
                    let sampled = needed |> List.map (fun s -> { Sides = s; Face = RandomSource.face source s })

                    match operation with
                    | Some(Explode cap) -> Ok(explode source cap sampled, ServerSampled)
                    | _ -> Ok(sampled, ServerSampled)
                | Some manual, _ when manual.Length <> needed.Length -> Error $"Enter exactly {needed.Length} faces."
                | Some manual, _ when List.exists2 (fun f s -> f < 1 || f > s) manual needed ->
                    Error "An entered face is outside its die's range."
                | Some manual, _ -> Ok(List.map2 (fun f s -> { Sides = s; Face = f }) manual needed, PlayerEntered roller)

            faces
            |> Result.map (fun (faces, source) ->
                let sum, interpretation = evaluate operation faces expression.Modifier

                { Roll = id
                  Expression = expression
                  Faces = faces
                  Modifier = expression.Modifier
                  Total = sum
                  Interpretation = interpretation
                  Degree = None
                  Preset = None
                  Source = source
                  Replaces = None }))
