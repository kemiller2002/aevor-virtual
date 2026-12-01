namespace Aevor.Table

open Aevor.Contracts

/// Playtest evidence the table itself records: flags of confusion or friction
/// (AV-066) and the optional debrief (AV-067). Flags and debriefs are never
/// gated by pause or end: a confusing pause is exactly what a participant may
/// want to flag, and a debrief follows the session. Each reaches the author's
/// seat and game masters only.
[<RequireQualifiedAccess>]
module ResearchDecisions =
    /// The longest explanation or debrief accepted, in characters.
    let maxText = 2000

    let private text (value: string) : Result<string, Refusal> =
        let trimmed = value.Trim()

        if trimmed = "" then Error(Guards.invalid "Write something first.")
        elif trimmed.Length > maxText then Error(Guards.invalid $"Keep it under {maxText} characters.")
        else Ok trimmed

    let private audience (seat: SeatId) = SeatsAndGameMasters(set [ seat ])

    /// Where the table is now: the active encounter and its current exchange.
    let placeOf (state: TableState) : FlagPlace =
        let encounter = state.ActiveEncounter |> Option.bind (fun id -> state.Encounters |> Map.tryFind id)

        { Encounter = encounter |> Option.map _.Id
          Exchange = encounter |> Option.bind _.Exchange }

    /// One action: the kind alone. The exchange and the pinned rules revision
    /// are taken from the table, not from the client (AV-066).
    let flag (context: DecisionContext) (state: TableState) (issuer: SeatId) (kind: FrictionKind) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ ->
            match state.Rules with
            | None -> Error(Refusal.illegal "Flagging" "the room has no rules package yet")
            | Some rules ->
                Ok [ Guards.decided (audience issuer) (FrictionFlagged(FlagId(context.NewId ()), kind, issuer, placeOf state, rules)) ])

    /// Only the flagging seat explains its own flag, once.
    let explain (state: TableState) (issuer: SeatId) (id: FlagId) (explanation: string) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ ->
            match state.Flags |> Map.tryFind id with
            | None -> Error(Guards.invalid "That flag does not exist.")
            | Some f when f.Seat <> issuer -> Error(Guards.refuse RejectionCode.notAuthorized "Only the seat that raised a flag can explain it.")
            | Some f when f.Explanation.IsSome -> Error(Refusal.illegal "Explaining a flag" "it already has an explanation")
            | Some _ -> text explanation)
        |> Result.map (fun t -> [ Guards.decided (audience issuer) (FlagExplained(id, issuer, t)) ])

    /// A participant may debrief once.
    let debrief (state: TableState) (issuer: SeatId) (debriefText: string) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ ->
            if state.Debriefs.ContainsKey issuer then Error(Refusal.illegal "Debriefing" "this seat has already debriefed")
            else text debriefText)
        |> Result.map (fun t -> [ Guards.decided (audience issuer) (DebriefSubmitted(issuer, t)) ])
