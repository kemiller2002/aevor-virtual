namespace Aevor.Rules

open Aevor.Contracts

/// Package validation before activation (AV-012). Reports the field and the
/// problem; never throws. EQ-085 extends the checks (operations, versions,
/// house-rule overrides); the problem shape is a shared contract.
[<RequireQualifiedAccess>]
module PackageValidation =
    let private duplicates (field: string) (ids: string list) =
        ids
        |> List.countBy id
        |> List.filter (fun (_, n) -> n > 1)
        |> List.map (fun (dup, n) ->
            { Field = field
              Kind = DuplicateIdentifier
              Detail = $"'{dup}' is defined {n} times." })

    let private ranges (resource: ResourceDefinition) =
        if resource.Minimum > resource.Maximum then
            [ { Field = $"resources[{resource.Id}]"
                Kind = InvalidRange
                Detail = $"Minimum {resource.Minimum} is above maximum {resource.Maximum}." } ]
        elif resource.Starting < resource.Minimum || resource.Starting > resource.Maximum then
            [ { Field = $"resources[{resource.Id}].starting"
                Kind = InvalidRange
                Detail = $"Starting value {resource.Starting} is outside {resource.Minimum}..{resource.Maximum}." } ]
        else
            []

    let private references (package: RulesPackage) =
        let known = package.Cards |> List.map _.Id |> Set.ofList

        package.Decks
        |> List.collect (fun deck ->
            deck.Entries
            |> List.choose (fun entry ->
                if known.Contains entry.Card then
                    None
                else
                    let (CardDefinitionId card) = entry.Card

                    Some
                        { Field = $"decks[{deck.Id}].entries"
                          Kind = MissingReference
                          Detail = $"Card '{card}' is not defined in this package." }))

    let private deckSources (package: RulesPackage) =
        let decks = package.Decks |> List.map _.Id |> Set.ofList

        package.DrawRules
        |> List.filter (fun rule -> not (decks.Contains rule.Source))
        |> List.map (fun rule ->
            { Field = $"drawRules[{rule.Id}].source"
              Kind = MissingReference
              Detail = $"Deck '{rule.Source}' is not defined in this package." })

    /// Every problem found; an empty list means the package may be activated.
    let validate (package: RulesPackage) : PackageProblem list =
        [ yield! duplicates "cards" (package.Cards |> List.map (fun c -> let (CardDefinitionId id) = c.Id in id))
          yield! duplicates "decks" (package.Decks |> List.map _.Id)
          yield! duplicates "resources" (package.Resources |> List.map _.Id)
          yield! duplicates "dicePresets" (package.DicePresets |> List.map _.Id)
          yield! duplicates "drawRules" (package.DrawRules |> List.map _.Id)
          yield! package.Resources |> List.collect ranges
          yield! references package
          yield! deckSources package ]
