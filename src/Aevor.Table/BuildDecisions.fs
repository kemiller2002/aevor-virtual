namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// Character builds and advancement from the pinned package (AV-147, AV-148).
[<RequireQualifiedAccess>]
module BuildDecisions =
    let private sheet (package: RulesPackage) (c: Character) =
        package.Resources |> List.map (fun r -> r.Id, TableState.balance package c r.Id)

    /// The cards a seat's personal decks hold (see `DeckDecisions.deckList`).
    let deckList = DeckDecisions.deckList

    /// Seats a character built from an occupation. The whole build is
    /// validated first, so nothing is created if any part is illegal.
    let build
        (catalog: DrawDecisions.Catalog)
        (context: DecisionContext)
        (state: TableState)
        (issuer: SeatId)
        (name: string)
        (occupation: string)
        (owner: SeatId option)
        =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.notPaused state |> Result.map (fun () -> v))
        |> Result.bind (fun v ->
            if System.String.IsNullOrWhiteSpace name then
                Error(Guards.invalid "A character needs a name.")
            elif not (Role.isGameMaster v.Roles) && owner <> Some issuer then
                Error(Guards.refuse RejectionCode.notAuthorized "You can build a character only for your own seat.")
            elif owner |> Option.exists (fun s -> (Guards.viewer state s).IsNone) then
                Error(Guards.invalid "That seat is not at this table.")
            else
                Guards.package catalog state)
        |> Result.bind (fun package ->
            match BuildRules.validate package occupation with
            | problem :: _ as problems -> Error(Guards.invalid (String.concat " " problems))
            | [] ->
                let o = (BuildRules.find package occupation |> Result.defaultWith (fun e -> failwith e))
                let id = EntityId(context.NewId ())

                let prep =
                    match o.StartingDeck, owner with
                    | Some deckId, Some seat ->
                        match package.Decks |> List.tryFind (fun d -> d.Id = deckId) with
                        | Some deck -> DrawDecisions.prepare context package state issuer deck (Some seat)
                        | None -> []
                    | _ -> []

                let allocations =
                    [ for (resource, amount) in o.Allocations do
                          let start = package.Resources |> List.find (fun r -> r.Id = resource) |> _.Starting

                          if amount <> start then
                              yield Guards.decided Table (ResourceAdjusted(id, resource, start, amount)) ]

                Ok(
                    [ Guards.decided Table (CharacterAdded(id, name, owner)) ]
                    @ allocations
                    @ [ Guards.decided Table (CharacterBuilt(id, o.Id, o.Abilities)) ]
                    @ prep
                ))

    /// What eligibility looks at about a character (AV-148).
    let factsOf (package: RulesPackage) (c: Character) : BuildRules.Facts =
        { Occupation = c.Occupation
          Abilities = c.Abilities
          Advancements = c.Advancements
          Balance = TableState.balance package c
          Conditions = c.Conditions |> Map.keys |> Set.ofSeq
          Possessions = c.Possessions }

    /// Applies a package-defined advancement, keeping the sheet before and
    /// after and the rules revision it happened under, together with the
    /// player's deck change (AV-148, DF-AEVOR-2026-0016): all events or one refusal.
    let advance (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (issuer: SeatId) (entity: EntityId) (advancement: string) (choice: DeckChoice) (strict: bool) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.notPaused state |> Result.map (fun () -> v))
        |> Result.bind (fun v ->
            match state.Characters |> Map.tryFind entity with
            | None -> Error(Guards.invalid "That character does not exist.")
            | Some c when c.Owner <> Some issuer && not (Role.isGameMaster v.Roles) ->
                Error(Guards.refuse RejectionCode.notAuthorized "That is not your character.")
            | Some c ->
                Guards.package catalog state
                |> Result.bind (fun package ->
                    // A game master's recorded override skips eligibility, not legality.
                    (if strict then BuildRules.choosable package (factsOf package c) advancement
                     else package.Advancements |> List.tryFind (fun a -> a.Id = advancement) |> Option.map Ok |> Option.defaultValue (Error $"This package has no advancement '{advancement}'."))
                    |> Result.mapError Guards.invalid
                    |> Result.bind (fun a ->
                        // Each change must be legal against the balance the earlier ones leave.
                        a.ResourceChanges
                        |> List.fold
                            (fun acc (resource, delta) ->
                                acc
                                |> Result.bind (fun (balances: Map<string, int>, events: Decided list) ->
                                    ResourceRules.find package resource
                                    |> Result.bind (fun d -> ResourceRules.preview d (balances |> Map.tryFind resource |> Option.defaultValue (TableState.balance package c resource)) delta)
                                    |> Result.mapError Guards.invalid
                                    |> Result.map (fun p ->
                                        balances.Add(resource, p.After),
                                        events @ [ Guards.decided Table (ResourceAdjusted(entity, resource, p.Before, p.After)) ])))
                            (Ok(Map.empty, []))
                        |> Result.bind (fun (_, changes) ->
                            DeckDecisions.plan context package state c a choice
                            |> Result.map (fun (deckBefore, deckAfter, session, deckEvents) -> changes, deckBefore, deckAfter, session, deckEvents))
                        |> Result.map (fun (changes, deckBefore, deckAfter, session, deckEvents) ->
                            let before = sheet package c
                            let after = before |> List.map (fun (r, v) -> r, (changes |> List.fold (fun cur d -> match d.Event with ResourceAdjusted(_, res, _, a) when res = r -> a | _ -> cur) v))

                            // The deck list is the owner's and the game masters': it
                            // names cards, so it never reaches the table.
                            let audience =
                                match c.Owner with
                                | Some owner -> SeatsAndGameMasters(set [ owner ])
                                | None -> GameMasters

                            changes
                            @ [ Guards.decided Table (CharacterAdvanced(entity, a.Id, a.Grants, before, after, package.Revision))
                                Guards.decided audience (DeckListSnapshotted(entity, a.Id, session, deckBefore, deckAfter, package.Revision)) ]
                            @ deckEvents))))
