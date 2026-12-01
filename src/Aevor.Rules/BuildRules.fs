namespace Aevor.Rules

open Aevor.Contracts

/// Character builds and advancement from the pinned package (AV-147, AV-148).
/// Pure: it explains each choice and validates the whole build before a seat
/// is given it.
[<RequireQualifiedAccess>]
module BuildRules =
    /// What to show beside an occupation choice (AV-147).
    type Guidance =
        { Occupation: Occupation
          /// Abilities the occupation needs and has.
          Prerequisites: string list
          /// Abilities it excludes.
          Conflicts: string list
          Allocations: (string * int) list }

    let find (package: RulesPackage) (id: string) : Result<Occupation, string> =
        package.Occupations
        |> List.tryFind (fun o -> o.Id = id)
        |> Option.map Ok
        |> Option.defaultValue (Error $"This package has no occupation '{id}'.")

    let guidance (package: RulesPackage) : Guidance list =
        [ for o in package.Occupations ->
              { Occupation = o
                Prerequisites = o.Requires
                Conflicts = o.Conflicts
                Allocations = o.Allocations } ]

    /// Problems that stop a build from being seated: the occupation must
    /// exist, every allocation must be legal and its prerequisites met.
    let validate (package: RulesPackage) (occupation: string) : string list =
        match find package occupation with
        | Error e -> [ e ]
        | Ok o ->
            [ for need in o.Requires do
                  if not (List.contains need o.Abilities) then
                      yield $"It needs '{need}', which this occupation does not grant."

              for clash in o.Conflicts do
                  if List.contains clash o.Abilities then
                      yield $"It both grants and excludes '{clash}'."

              for (resource, amount) in o.Allocations do
                  match ResourceRules.find package resource with
                  | Error e -> yield e
                  | Ok d ->
                      match ResourceRules.preview d d.Starting (amount - d.Starting) with
                      | Error e when amount <> d.Starting -> yield e
                      | _ -> () ]

    /// Whether a character with these abilities may take the advancement, or
    /// the reason it may not (AV-148).
    let advancement (package: RulesPackage) (abilities: string list) (id: string) : Result<Advancement, string> =
        match package.Advancements |> List.tryFind (fun a -> a.Id = id) with
        | None -> Error $"This package has no advancement '{id}'."
        | Some a ->
            match a.Requires |> List.filter (fun need -> not (List.contains need abilities)) with
            | missing when not missing.IsEmpty -> (let names = String.concat ", " missing in Error $"It needs {names}.")
            | _ ->
                match a.Grants |> List.filter (fun g -> List.contains g abilities) with
                | clash when clash.Length = a.Grants.Length && not a.Grants.IsEmpty -> Error "You already have everything it grants."
                | _ -> Ok a
