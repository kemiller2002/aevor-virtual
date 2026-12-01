namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// Reaction windows (AV-031, AV-131..AV-133). Competing intentions are all
/// preserved; the pinned package's priority or a recorded game master ruling
/// orders them, never network arrival.
[<RequireQualifiedAccess>]
module ReactionDecisions =
    let private window (state: TableState) (id: ReactionWindowId) =
        state.ReactionWindows
        |> Map.tryFind id
        |> Option.map Ok
        |> Option.defaultValue (Error(Guards.invalid "That reaction window does not exist."))

    let private knownRuling (state: TableState) (ruling: RulingId) =
        if state.Rulings.ContainsKey ruling then
            Ok()
        else
            Error(Guards.invalid "Record the ruling first; that ruling does not exist.")

    /// What a late submitter is told: the current decision and how to ask for
    /// a review (AV-133).
    let private closedExplanation (state: TableState) (w: ReactionWindow) =
        let decision =
            match w.Ruling |> Option.bind (fun r -> state.Rulings |> Map.tryFind r) with
            | Some text -> $"Current decision: {text}"
            | None when w.Status = ReactionLifecycle.Resolved -> "The outcome is final."
            | None -> "The game master closed it without a ruling."

        $"The reaction window has closed. {decision} Ask the game master to review."

    let private base' (state: TableState) (issuer: SeatId) =
        Guards.requireGameMaster state issuer |> Result.bind (fun _ -> Guards.requireActive state)

    let open' (context: DecisionContext) (state: TableState) (issuer: SeatId) (subject: RollId) =
        base' state issuer
        |> Result.bind (fun () ->
            if not (state.Rolls.ContainsKey subject) then
                Error(Guards.invalid "That roll does not exist.")
            elif state.ReactionWindows |> Map.exists (fun _ w -> w.Subject = subject && w.Status <> ReactionLifecycle.Resolved) then
                Error(Refusal.illegal "Opening a window" "one is already open for that outcome")
            else
                Ok [ Guards.decided Table (ReactionWindowOpened(ReactionWindowId(context.NewId ()), subject)) ])

    let private mayReact (state: TableState) (policy: ReactionPolicy) (w: ReactionWindow) (viewer: Viewer) =
        let gm = Role.isGameMaster viewer.Roles

        match policy.WhoMayReact with
        | "game-masters" -> gm
        | "involved-seats" ->
            gm
            || state.RollOwners |> Map.tryFind w.Subject = Some viewer.Seat
            || (match state.RollAudiences |> Map.tryFind w.Subject with
                | Some(Seats s | SeatsAndGameMasters s) -> s.Contains viewer.Seat
                | Some Table -> viewer.Roles.Contains Player
                | _ -> false)
        | _ -> gm || viewer.Roles.Contains Player

    /// An intention is eligible when its card is in the submitter's hand or
    /// its spend is legal for a character they control (AV-035, AV-039).
    let private eligible (state: TableState) (package: RulesPackage) (viewer: Viewer) (intent: ReactionIntent) =
        match intent with
        | Pass -> Ok()
        | PlayCardReaction id ->
            match state.Cards |> Map.tryFind id with
            | None -> Error(Guards.invalid "That card does not exist.")
            | Some(_, InHand seat) when seat = viewer.Seat -> Ok()
            | Some(_, InHand _) -> Error(Guards.refuse RejectionCode.wrongOwner "That card is in another participant's hand.")
            | Some(_, zone) -> Error(Guards.refuse RejectionCode.wrongSourceZone $"A card that is {zone} cannot be played as a reaction.")
        | SpendResource(entity, resource, amount) ->
            match state.Characters |> Map.tryFind entity with
            | None -> Error(Guards.invalid "That character does not exist.")
            | Some c when c.Owner <> Some viewer.Seat && not (Role.isGameMaster viewer.Roles) ->
                Error(Guards.refuse RejectionCode.notAuthorized "That is not your character.")
            | Some _ ->
                if amount < 1 then
                    Error(Guards.invalid "A spend must be at least 1.")
                else
                    ResourceRules.find package resource
                    |> Result.bind (fun d -> ResourceRules.preview d (Entities.balance package state entity resource) (-amount))
                    |> Result.map ignore
                    |> Result.mapError Guards.invalid

    let submit (catalog: DrawDecisions.Catalog) (state: TableState) (issuer: SeatId) (id: ReactionWindowId) (intent: ReactionIntent) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.requireActive state |> Result.map (fun () -> v))
        |> Result.bind (fun v ->
            window state id
            |> Result.bind (fun w ->
                match ReactionLifecycle.transition w.Status ReactionLifecycle.Submit with
                | Error r -> Error { r with Explanation = closedExplanation state w }
                | Ok _ ->
                    Guards.package catalog state
                    |> Result.bind (fun package ->
                        if v.Roles.Contains Observer && not (v.Roles.Contains Player) && not (Role.isGameMaster v.Roles) then
                            Error(Guards.refuse RejectionCode.notAuthorized "Observers cannot react.")
                        elif not (mayReact state package.Settings.ReactionPolicy w v) then
                            Error(Guards.refuse RejectionCode.notAuthorized "The package does not let you react to this outcome.")
                        elif w.Intentions |> List.exists (fun (_, i) -> i = intent && i <> Pass) then
                            Error(Guards.invalid "That reaction was already submitted.")
                        else
                            eligible state package v intent
                            |> Result.map (fun () -> [ Guards.decided Table (ReactionSubmitted(id, issuer, intent)) ]))))

    let close (state: TableState) (issuer: SeatId) (id: ReactionWindowId) (ruling: RulingId option) =
        base' state issuer
        |> Result.bind (fun () -> window state id)
        |> Result.bind (fun w ->
            ruling
            |> Option.map (knownRuling state)
            |> Option.defaultValue (Ok())
            |> Result.bind (fun () -> ReactionLifecycle.transition w.Status ReactionLifecycle.Close)
            |> Result.map (fun _ -> [ Guards.decided Table (ReactionWindowClosed(id, ruling)) ]))

    let reopen (state: TableState) (issuer: SeatId) (id: ReactionWindowId) (ruling: RulingId) =
        base' state issuer
        |> Result.bind (fun () -> window state id)
        |> Result.bind (fun w ->
            knownRuling state ruling
            |> Result.bind (fun () -> ReactionLifecycle.transition w.Status ReactionLifecycle.Reopen)
            |> Result.map (fun _ -> [ Guards.decided Table (ReactionWindowReopened(id, ruling)) ]))

    /// Applies the intentions in the package's priority, rechecking each
    /// one's eligibility against the state the earlier ones left (AV-132).
    let private effects (state: TableState) (package: RulesPackage) (issuer: SeatId) (ordered: (SeatId * ReactionIntent) list) =
        ordered
        |> List.fold
            (fun (working: TableState, out: Decided list) (seat, intent) ->
                let viewer = Guards.viewer working seat

                match viewer, intent with
                | Some v, PlayCardReaction card when (eligible working package v intent).IsOk ->
                    let (copy, zone) = working.Cards[card]
                    let made = [ Guards.decided Table (CardMoved(copy, zone, InPlay)) ]
                    Evolve.speculate issuer working made, out @ made
                | Some v, SpendResource(entity, resource, amount) when (eligible working package v intent).IsOk ->
                    let balance = Entities.balance package working entity resource
                    let holder = Entities.poolFor working entity resource
                    let made = [ Guards.decided Table (ResourceAdjusted(holder, resource, balance, balance - amount)) ]
                    Evolve.speculate issuer working made, out @ made
                | _ -> working, out)
            (state, [])
        |> snd

    let resolve (catalog: DrawDecisions.Catalog) (state: TableState) (issuer: SeatId) (id: ReactionWindowId) =
        base' state issuer
        |> Result.bind (fun () -> window state id)
        |> Result.bind (fun w ->
            ReactionLifecycle.transition w.Status ReactionLifecycle.Resolve
            |> Result.bind (fun _ -> Guards.package catalog state)
            |> Result.bind (fun package ->
                let done' = Guards.decided Table (ReactionWindowResolved id)

                match ReactionRules.order package.Settings.ReactionPolicy w.Intentions with
                | ReactionRules.Ordered ordered -> Ok(effects state package issuer ordered @ [ done' ])
                | ReactionRules.NeedsRuling _ when w.Ruling.IsSome -> Ok [ done' ]
                | ReactionRules.NeedsRuling reason ->
                    Error(
                        Guards.refuse
                            "AEVOR.REACTION.RULING_REQUIRED"
                            $"{reason} Record a ruling and close or reopen the window with it before resolving."
                    )))
