namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// Scenario launch (AV-137), handouts (AV-142, AV-143) and the shared scene
/// (AV-144).
[<RequireQualifiedAccess>]
module ScenarioDecisions =
    type Catalog = ScenarioRef -> Scenario option

    let launch
        (packages: DrawDecisions.Catalog)
        (scenarios: Catalog)
        (context: DecisionContext)
        (state: TableState)
        (issuer: SeatId)
        (reference: ScenarioRef)
        (assignments: (string * SeatId) list)
        =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () ->
            if state.Scenario.IsSome then
                Error(Refusal.illegal "Launching a scenario" "one is already launched in this room")
            else
                Ok())
        |> Result.bind (fun () -> Guards.package packages state)
        |> Result.bind (fun package ->
            match scenarios reference with
            | None -> Error(Guards.invalid "That scenario is not available.")
            | Some scenario ->
                let seats = DrawDecisions.eligibleSeats state |> Set.ofList

                match ScenarioRules.validate package seats assignments scenario with
                | problem :: _ as problems ->
                    let detail = problems |> List.map (fun p -> $"{p.Field}: {p.Detail}") |> String.concat " "
                    Error(Guards.invalid detail)
                | [] ->
                    let characters =
                        [ for c in scenario.Characters do
                              let owner = assignments |> List.find (fun (slot, _) -> slot = c.Slot) |> snd
                              let id = EntityId(context.NewId ())
                              yield Guards.decided Table (CharacterAdded(id, c.Name, Some owner))

                              for (resource, value) in c.Resources do
                                  let start = package.Resources |> List.find (fun r -> r.Id = resource) |> _.Starting

                                  if value <> start then
                                      yield Guards.decided Table (ResourceAdjusted(id, resource, start, value)) ]

                    Ok(
                        [ Guards.decided GameMasters (ScenarioLaunched(scenario.Ref, scenario.GmNotes)) ]
                        @ (if scenario.Encounters.IsEmpty then [] else [ Guards.decided GameMasters (ScenarioEncountersPrepared scenario.Encounters) ])
                        @ characters
                        @ [ for h in scenario.Handouts -> Guards.decided GameMasters (HandoutPrepared h) ]
                    ))

    let private portion (state: TableState) (id: HandoutId) (portionId: string) =
        match state.Handouts |> Map.tryFind id with
        | None -> Error(Guards.invalid "That handout does not exist.")
        | Some h ->
            match h.Portions |> List.tryFind (fun p -> p.Id = portionId) with
            | None -> Error(Guards.invalid "That handout has no such portion.")
            | Some p -> Ok p

    let private widens (state: TableState) (id: HandoutId) (portionId: string) (audience: Audience) =
        match audience with
        | ServerOnly -> Error(Guards.invalid "Choose who receives it.")
        | _ ->
            match state.HandoutReveals |> Map.tryFind (id, portionId) with
            | Some current when Audience.widen current audience = current ->
                Error(Guards.invalid "That portion is already visible to that audience.")
            | _ -> Ok()

    /// Reveals one portion; revealing the front grants only the front.
    let reveal (state: TableState) (issuer: SeatId) (id: HandoutId) (portionId: string) (audience: Audience) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () -> portion state id portionId)
        |> Result.bind (fun p -> widens state id portionId audience |> Result.map (fun () -> p))
        |> Result.map (fun p -> [ Guards.decided audience (HandoutRevealed(id, p, audience)) ])

    /// An authorized recipient shares the portion they were given with a
    /// wider audience; it confers nothing else (AV-142).
    let share (state: TableState) (issuer: SeatId) (id: HandoutId) (portionId: string) (audience: Audience) =
        Guards.requireSeat state issuer
        |> Result.bind (fun v -> Guards.notPaused state |> Result.map (fun () -> v))
        |> Result.bind (fun v ->
            match state.HandoutReveals |> Map.tryFind (id, portionId) with
            | Some current when Audience.admits v current -> Ok()
            | _ -> Error(Guards.refuse RejectionCode.notAuthorized "You have not been given that portion."))
        |> Result.bind (fun () -> portion state id portionId)
        |> Result.bind (fun p -> widens state id portionId audience |> Result.map (fun () -> p))
        |> Result.map (fun p -> [ Guards.decided audience (HandoutRevealed(id, p, audience)) ])

    /// The GM updates one part of the shared scene in one action.
    let updateScene (state: TableState) (issuer: SeatId) (field: SceneField) (text: string) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ -> Guards.notPaused state)
        |> Result.bind (fun () ->
            if System.String.IsNullOrWhiteSpace text then
                Error(Guards.invalid "Describe the scene change.")
            elif state.Scene |> Map.tryFind field = Some text then
                Error(Guards.invalid "The scene already says that.")
            else
                Ok [ Guards.decided Table (SceneChanged(field, text)) ])
