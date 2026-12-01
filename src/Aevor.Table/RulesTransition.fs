namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// A mid-session rules transition at a recorded boundary (AV-015): the room is
/// paused, the target revision is previewed against the live table, and every
/// migration applies together or nothing does.
[<RequireQualifiedAccess>]
module RulesTransition =
    type Migration =
        /// A resource value outside the new range is moved to its nearest bound.
        | Clamp of EntityId * resource: string * before: int * after: int
        /// A card whose definition the target lacks cannot migrate.
        | MissingCard of CardCopyId * CardDefinitionId

    /// What the transition would change, without changing anything.
    let preview (state: TableState) (current: RulesPackage) (target: RulesPackage) : Migration list =
        let known = target.Cards |> List.map _.Id |> Set.ofList

        [ for (_, (copy, _)) in state.Cards |> Map.toList do
              if not (known.Contains copy.Definition) then
                  yield MissingCard(copy.Id, copy.Definition)

          for c in state.Characters.Values do
              for r in target.Resources do
                  let value = TableState.balance current c r.Id
                  let clamped = max r.Minimum (min r.Maximum value)

                  if clamped <> value then
                      yield Clamp(c.Id, r.Id, value, clamped) ]

    let transition (catalog: DrawDecisions.Catalog) (state: TableState) (issuer: SeatId) (revision: PackageRevision) =
        Guards.requireGameMaster state issuer
        |> Result.bind (fun _ ->
            if state.State <> Paused then
                Error(Refusal.illegal "A rules transition" "the session is not paused at a recorded boundary")
            else
                Ok())
        |> Result.bind (fun () -> Guards.package catalog state)
        |> Result.bind (fun current ->
            match catalog revision with
            | None -> Error(Guards.invalid "That rules revision is not available.")
            | Some target when target.Revision.Package <> current.Revision.Package || target.Revision.Revision <= current.Revision.Revision ->
                Error(Guards.invalid "A transition goes to a later revision of the same package.")
            | Some target ->
                match PackageValidation.validate target with
                | problem :: _ -> Error(Guards.invalid $"The target revision is not valid: {problem.Field}: {problem.Detail}")
                | [] ->
                    let migrations = preview state current target
                    let missing = migrations |> List.choose (function MissingCard(c, d) -> Some(c, d) | _ -> None)

                    if not missing.IsEmpty then
                        Error(Guards.invalid $"{missing.Length} card(s) have no definition in the target revision; nothing was changed.")
                    else
                        Ok(
                            Guards.decided Table (RulesTransitioned(current.Revision, target.Revision))
                            :: [ for m in migrations do
                                     match m with
                                     | Clamp(entity, resource, before, after) -> yield Guards.decided Table (ResourceAdjusted(entity, resource, before, after))
                                     | MissingCard _ -> () ]
                        ))
