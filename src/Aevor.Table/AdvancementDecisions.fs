namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// Advancement choices (AV-148, owner decision 16, DF-AEVOR-2026-0016 v1.1.0):
/// a player chooses among the options her character is eligible for; when the
/// package requires approval the choice waits, recorded, for a game master to
/// approve or reject it; a game master may also advance a character past the
/// rules, with the reason recorded. Applying is always `BuildDecisions.advance`:
/// the advancement and its deck change are one decision.
[<RequireQualifiedAccess>]
module AdvancementDecisions =
    let private audience (c: Character) =
        match c.Owner with
        | Some owner -> SeatsAndGameMasters(set [ owner ])
        | None -> GameMasters

    /// A player's choice: applied at once, or recorded as a request when the
    /// package makes it wait. A request is checked now, so a player is told
    /// at once if the option is not hers, and again when approved.
    let choose (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (entity: EntityId) (advancement: string) (choice: DeckChoice) =
        let applied = BuildDecisions.advance catalog context state issuer entity advancement choice true

        match applied, Guards.package catalog state, state.Characters |> Map.tryFind entity with
        | Ok events, Ok package, Some c when not (Guards.isGameMaster state issuer) ->
            match package.Advancements |> List.tryFind (fun a -> a.Id = advancement) with
            | Some a when a.Approval = GameMasterApproval ->
                if state.PendingAdvancements |> List.exists (fun p -> p.Entity = entity && p.Advancement = advancement) then
                    Error(Guards.invalid "That advancement is already waiting for a game master.")
                else
                    let id = AdvancementRequestId(context.NewId ())
                    Ok [ Guards.decided (audience c) (AdvancementRequested(id, entity, advancement, choice, issuer)) ]
            | _ -> Ok events
        | result, _, _ -> result

    let private pending (state: TableState) (id: AdvancementRequestId) =
        state.PendingAdvancements
        |> List.tryFind (fun p -> p.Id = id)
        |> Option.map Ok
        |> Option.defaultValue (Error(Guards.invalid "No such advancement is waiting."))

    /// A game master approves: the advancement and deck change apply exactly
    /// as if chosen now, against the table as it is now.
    let approve (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (id: AdvancementRequestId) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> pending state id)
        |> Result.bind (fun p ->
            BuildDecisions.advance catalog context state issuer p.Entity p.Advancement p.Choice true
            |> Result.mapError (fun r -> { r with Explanation = r.Explanation + " Reject it, or override it with a reason." })
            |> Result.map (fun events ->
                let c = state.Characters[p.Entity]
                events @ [ Guards.decided (audience c) (AdvancementDecided(id, true, None, issuer)) ]))

    let reject (state: TableState) (issuer: SeatId) (id: AdvancementRequestId) (reason: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> pending state id)
        |> Result.bind (fun p ->
            if System.String.IsNullOrWhiteSpace reason then
                Error(Guards.invalid "Give a reason for rejecting it.")
            else
                Ok [ Guards.decided (audience state.Characters[p.Entity]) (AdvancementDecided(id, false, Some(reason.Trim()), issuer)) ])

    /// A game master's recorded bypass of eligibility and approval.
    let overrideBy (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (entity: EntityId) (advancement: string) (choice: DeckChoice) (reason: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ ->
            if System.String.IsNullOrWhiteSpace reason then Error(Guards.invalid "Give a reason for the override.") else Ok())
        |> Result.bind (fun () -> BuildDecisions.advance catalog context state issuer entity advancement choice false)
        |> Result.bind (fun events ->
            match state.Characters |> Map.tryFind entity, Guards.package catalog state with
            | Some c, Ok package ->
                let unmet =
                    package.Advancements
                    |> List.tryFind (fun a -> a.Id = advancement)
                    |> Option.map (BuildRules.unmet (BuildDecisions.factsOf package c))
                    |> Option.defaultValue []

                Ok(events @ [ Guards.decided (audience c) (AdvancementOverridden(entity, advancement, reason.Trim(), unmet, issuer)) ])
            | _ -> Ok events)
