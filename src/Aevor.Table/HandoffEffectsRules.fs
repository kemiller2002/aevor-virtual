namespace Aevor.Table

open Aevor.Contracts

/// What the pinned package's handoff policy does to the confirmed characters'
/// injuries, resource values and outstanding consequences (AV-042,
/// DF-AEVOR-2026-0017 v1.1.0). One pure function, used by the preview the game
/// master sees before confirming and by the commit that records it, so what is
/// shown is what is recorded.
[<RequireQualifiedAccess>]
module HandoffEffectsRules =
    /// The identity an injury keeps in every room: its character and condition.
    let injuryId (EntityId entity) (condition: string) = $"inj:{entity}:{condition}"

    let private becomes (action: CarryAction) (original: string) =
        match action with
        | Carry -> Some original
        | Reset
        | Expire -> None
        | Transform into -> Some into

    let private injuries (policy: HandoffPolicy) (c: Character) =
        [ for (condition, expiry) in c.Conditions |> Map.toList do
              if expiry = Lasting then
                  yield
                      { Injury = { Id = injuryId c.Id condition; Condition = condition }
                        Action = policy.Injuries
                        Becomes = becomes policy.Injuries condition } ]

    let private resources (package: RulesPackage) (policy: HandoffPolicy) (c: Character) =
        [ for r in package.Resources do
              let action = policy.Resources |> List.tryFind (fun x -> x.Resource = r.Id) |> Option.map _.Action |> Option.defaultValue Expire
              let before = TableState.balance package c r.Id

              let after =
                  match action with
                  | Carry -> max r.Minimum (min r.Maximum before)
                  | Reset -> r.Starting
                  | Expire
                  | Transform _ -> r.Minimum

              yield { Resource = r.Id; Before = before; After = after; Action = action } ]

    /// Unresolved outcomes are the table's; an unresolved optional effect is
    /// private to the seat it is for, so it travels with that seat's
    /// characters among those chosen and no wider.
    let private consequences (state: TableState) (policy: HandoffPolicy) (chosen: Character list) =
        [ for choice in state.Choices.Values |> Seq.sortBy (fun c -> let (ChoiceId i) = c.Id in i) do
              if choice.Resolution.IsNone then
                  let scope =
                      match choice.Kind, choice.Decider with
                      | UnresolvedOutcome, _ -> Some ScopeTable
                      | OptionalEffect, Some seat ->
                          match chosen |> List.filter (fun c -> c.Owner = Some seat) with
                          | [] -> None
                          | owned -> Some(ScopeOwnersOf(owned |> List.map _.Id))
                      | _ -> None

                  match scope with
                  | Some scope ->
                      let carried = becomes policy.Consequences choice.Text |> Option.map (fun t -> match policy.Consequences with Transform n -> $"{n}: {choice.Text}" | _ -> t)

                      yield
                          { Id = choice.Id
                            Text = choice.Text
                            Scope = scope
                            Action = policy.Consequences
                            Becomes = carried }
                  | None -> ()
          ]

    /// The effects of the package's policy, or `None` when it has none (only
    /// characters and possessions are carried).
    let compute (package: RulesPackage) (state: TableState) (handoff: HandoffId) (chosen: Character list) : HandoffEffects option =
        package.Handoff
        |> Option.map (fun policy ->
            { Handoff = handoff
              Policy = policy
              Characters =
                [ for c in chosen ->
                      { Character = c.Id
                        Injuries = injuries policy c
                        Resources = resources package policy c } ]
              Consequences = consequences state policy chosen })
