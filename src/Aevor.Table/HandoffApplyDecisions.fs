namespace Aevor.Table

open Aevor.Contracts

/// Applying a handoff's recorded effects in the room it started, once (AV-042,
/// DF-AEVOR-2026-0017 v1.1.0). Host only. Injuries become lasting conditions
/// under the identity they carried, each resource is given the package value
/// once, and consequences are raised under the scope they had. A second
/// application is refused, so a retry grants nothing twice.
[<RequireQualifiedAccess>]
module HandoffApplyDecisions =
    let private unavailable explanation =
        Error(Guards.refuse RejectionCode.handoffUnavailable explanation)

    let apply (context: DecisionContext) (state: TableState) (issuer: SeatId) (effects: HandoffEffects) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ ->
            match state.InitializedFrom with
            | None -> unavailable "This room did not start from a handoff."
            | Some(id, _) when id <> effects.Handoff -> unavailable "These effects belong to another handoff."
            | Some _ when state.EffectsApplied.IsSome -> unavailable "This room already applied its handoff's effects."
            | Some _ -> Ok())
        |> Result.map (fun () ->
            let known (entity: EntityId) = state.Characters.ContainsKey entity

            let injuries =
                [ for c in effects.Characters do
                      if known c.Character then
                          let held = state.Characters[c.Character].Conditions

                          for i in c.Injuries do
                              match i.Becomes with
                              | Some name when not (held.ContainsKey name) ->
                                  yield Guards.decided Table (ConditionChanged(c.Character, name, true, Lasting))
                              | _ -> () ]

            let resources =
                [ for c in effects.Characters do
                      if known c.Character then
                          for r in c.Resources do
                              let current = state.Characters[c.Character].Resources |> Map.tryFind r.Resource |> Option.defaultValue r.Before

                              if current <> r.After then
                                  yield Guards.decided Table (ResourceAdjusted(c.Character, r.Resource, current, r.After)) ]

            let consequences =
                [ for k in effects.Consequences do
                      match k.Becomes with
                      | Some text ->
                          // A private consequence is raised for the game masters: the new room's seats are not the old room's, so it never widens.
                          let audience = match k.Scope with ScopeTable -> Table | ScopeOwnersOf _ -> GameMasters
                          yield Guards.decided audience (ChoiceRaised(ChoiceId(context.NewId()), UnresolvedOutcome, text, None, None, issuer))
                      | None -> () ]

            injuries @ resources @ consequences @ [ Guards.decided GameMasters (HandoffEffectsApplied effects) ])
