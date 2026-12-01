namespace Aevor.Table

open Aevor.Contracts

/// Playtest evidence the table itself records: flags of confusion or friction
/// (AV-066) and the optional debrief (AV-067). Flags are never gated by pause
/// or end: a confusing pause is exactly what a participant may want to flag.
/// The final debrief follows the session and is accepted only once the room
/// has ended (DF-AEVOR-2026-0018). Each reaches the author's seat and game
/// masters only.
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

    /// Research recording is optional (AV-068): a seat that has not agreed to
    /// `scope` is told so and play carries on; nothing is recorded.
    let private requireConsent (state: TableState) (seat: SeatId) (scope: ConsentScope) =
        match state.Consents |> Map.tryFind seat with
        | Some c when List.contains scope c.Scopes -> Ok()
        | _ -> Error(Refusal.illegal "Research recording" "this seat has not agreed to it; gameplay is not affected")

    /// A participant records, changes or withdraws consent; the latest counts.
    let consent (state: TableState) (issuer: SeatId) (consent: ResearchConsent) =
        Guards.requireSeat state issuer
        |> Result.map (fun _ ->
            let clean = { consent with Scopes = consent.Scopes |> List.distinct |> List.sort }
            [ Guards.decided (audience issuer) (ConsentRecorded(issuer, clean)) ])

    /// One action: the kind alone. The exchange and the pinned rules revision
    /// are taken from the table, and the table position the participant had
    /// applied links the flag to the action it concerns (AV-066, AV-151).
    let flag (context: DecisionContext) (state: TableState) (issuer: SeatId) (basedOn: Sequence) (kind: FrictionKind) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> requireConsent state issuer ShareFlags)
        |> Result.bind (fun () ->
            match state.Rules with
            | None -> Error(Refusal.illegal "Flagging" "the room has no rules package yet")
            | Some rules ->
                let id = FlagId(context.NewId ())

                Ok
                    [ Guards.decided (audience issuer) (FrictionFlagged(id, kind, issuer, placeOf state, rules))
                      Guards.decided (audience issuer) (FlagLinked(id, basedOn)) ])

    /// Only the flagging seat explains its own flag, once.
    let explain (state: TableState) (issuer: SeatId) (id: FlagId) (explanation: string) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ -> requireConsent state issuer ShareFlags)
        |> Result.bind (fun () ->
            match state.Flags |> Map.tryFind id with
            | None -> Error(Guards.invalid "That flag does not exist.")
            | Some f when f.Seat <> issuer -> Error(Guards.refuse RejectionCode.notAuthorized "Only the seat that raised a flag can explain it.")
            | Some f when f.Explanation.IsSome -> Error(Refusal.illegal "Explaining a flag" "it already has an explanation")
            | Some _ -> text explanation)
        |> Result.map (fun t -> [ Guards.decided (audience issuer) (FlagExplained(id, issuer, t)) ])

    /// What a seat is told when it sends a final debrief too early. The client
    /// shows the same words before it sends (DF-AEVOR-2026-0018).
    let sessionNotEndedText = "The debrief opens when the session has ended."

    /// What a seat is told when it sends a second debrief with a new command id.
    let debriefAlreadySubmittedText = "Your debrief is already recorded; there is one for each seat."

    /// A participant may send a final debrief once, after the session has
    /// ended, if they agreed to share it (AV-067, AV-068, DF-AEVOR-2026-0018).
    /// The room state is the committed one the pipeline folded, so the order
    /// of commits decides a race with `EndSession`. Ending records no consent.
    let debrief (state: TableState) (issuer: SeatId) (debriefText: string) =
        Guards.requireSeat state issuer
        |> Result.bind (fun _ ->
            if state.Debriefs.ContainsKey issuer then Error(Guards.refuse RejectionCode.debriefAlreadySubmitted debriefAlreadySubmittedText)
            elif state.State <> Ended then Error(Guards.refuse RejectionCode.sessionNotEnded sessionNotEndedText)
            else Ok())
        |> Result.bind (fun () -> requireConsent state issuer ShareDebrief)
        |> Result.bind (fun () -> text debriefText)
        |> Result.map (fun t -> [ Guards.decided (audience issuer) (DebriefSubmitted(issuer, t)) ])

    /// A game master flags a passage, records the interpretation used as a
    /// ruling and keeps playing (AV-141). The ruling is table play and always
    /// recorded; the research flag only if this seat agreed to share flags.
    let uncertainty (context: DecisionContext) (state: TableState) (issuer: SeatId) (passage: Passage) (interpretation: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ ->
            if passage.Text.Trim() = "" || passage.Reference.Trim() = "" then Error(Guards.invalid "Name the passage and its text.")
            else text interpretation)
        |> Result.map (fun used ->
            let ruling = RulingId(context.NewId ())
            let flag = Guards.decided GameMasters (UncertaintyFlagged(FlagId(context.NewId ()), issuer, passage, ruling, placeOf state))

            Guards.decided Table (RulingRecorded(ruling, used))
            :: (if requireConsent state issuer ShareFlags = Ok() then [ flag ] else []))

    /// Declares the room a blind playtest of the customer-facing packet, once.
    let declareBlind (state: TableState) (issuer: SeatId) (packet: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ ->
            if state.BlindPacket.IsSome then Error(Refusal.illegal "Declaring a blind playtest" "it is already declared")
            elif packet.Trim() = "" then Error(Guards.invalid "Name the packet version.")
            else Ok [ Guards.decided GameMasters (BlindPlaytestDeclared(packet.Trim())) ])

    /// Records that the author helped, so the run is identified as assisted.
    let assistance (state: TableState) (issuer: SeatId) (note: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ ->
            if state.BlindPacket.IsNone then Error(Refusal.illegal "Recording assistance" "the room is not a blind playtest")
            else text note)
        |> Result.map (fun t -> [ Guards.decided GameMasters (AuthorAssisted(issuer, t)) ])

    /// A game master's observed decision time, or that none was observed.
    let observe (state: TableState) (issuer: SeatId) (subject: string) (seconds: int option) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> requireConsent state issuer ShareTiming)
        |> Result.bind (fun () ->
            match seconds with
            | Some s when s < 0 || s > 3600 -> Error(Guards.invalid "Seconds must be between 0 and 3600.")
            | _ -> text subject)
        |> Result.map (fun t -> [ Guards.decided GameMasters (DecisionObserved(issuer, t, seconds)) ])
