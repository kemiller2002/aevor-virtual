namespace Aevor.Rules

open Aevor.Contracts

/// Legal resource changes (AV-034, AV-035). The range comes from the package's
/// resource definition; nothing here knows what a resource means.
[<RequireQualifiedAccess>]
module ResourceRules =
    /// What a confirmation shows before a change is applied (AV-035).
    type Preview =
        { Resource: string
          Before: int
          Delta: int
          After: int }

    /// The balance after a change, or the plain-text reason it is illegal.
    let preview (definition: ResourceDefinition) (current: int) (delta: int) : Result<Preview, string> =
        let after = current + delta

        if delta = 0 then
            Error $"A change to {definition.Label} needs a non-zero amount."
        elif after < definition.Minimum then
            Error $"{definition.Label} cannot go below {definition.Minimum}; it is {current} and {abs delta} was asked."
        elif after > definition.Maximum then
            Error $"{definition.Label} cannot go above {definition.Maximum}; it is {current} and {delta} was added."
        else
            Ok
                { Resource = definition.Id
                  Before = current
                  Delta = delta
                  After = after }

    let find (package: RulesPackage) (id: string) : Result<ResourceDefinition, string> =
        package.Resources
        |> List.tryFind (fun r -> r.Id = id)
        |> Option.map Ok
        |> Option.defaultValue (Error $"This package has no resource '{id}'.")
