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

    let private problem field kind detail =
        { Field = field
          Kind = kind
          Detail = detail }

    let private versions (package: RulesPackage) =
        [ if package.Revision.Revision < 1 then
              yield problem "revision" IncompatibleVersion $"Revision {package.Revision.Revision} is below 1."

          match package.BasedOn with
          | Some baseRevision when baseRevision.Package = package.Revision.Package && baseRevision.Revision >= package.Revision.Revision ->
              yield
                  problem
                      "basedOn"
                      IncompatibleVersion
                      $"A revision must be based on an earlier one; {baseRevision.Revision} is not before {package.Revision.Revision}."
          | _ -> () ]

    let private dice (package: RulesPackage) =
        package.DicePresets
        |> List.collect (fun preset ->
            let field = $"dicePresets[{preset.Id}]"

            [ match preset.Expression.Operation with
              | Some op when not (DiceRules.supportedOperations.Contains op) ->
                  yield problem field UnsupportedOperation $"Operation '{op}' is not supported by this rules engine."
              | _ -> ()

              match DiceRules.validate DiceRules.defaultLimits { preset.Expression with Operation = None } with
              | Error detail -> yield problem field InvalidRange detail
              | Ok _ -> () ])

    let private decks (package: RulesPackage) =
        package.Decks
        |> List.collect (fun deck ->
            [ if deck.Entries |> List.exists (fun e -> e.Copies < 1) then
                  yield problem $"decks[{deck.Id}].entries" InvalidRange "Every entry needs at least one copy."

              yield!
                  duplicates
                      $"decks[{deck.Id}].entries"
                      (deck.Entries |> List.map (fun e -> let (CardDefinitionId id) = e.Card in id))

              match deck.Kind with
              | DiscardPile -> yield problem $"decks[{deck.Id}].kind" InvalidRange "A discard pile is created with its deck, not defined."
              | _ -> () ])

    let private drawRules (package: RulesPackage) =
        let limit = package.Settings.HandLimit

        [ match limit with
          | Some n when n < 1 -> yield problem "settings.handLimit" InvalidRange "A hand limit must be at least 1."
          | _ -> ()

          for rule in package.DrawRules do
              let field = $"drawRules[{rule.Id}]"

              match rule.Quantity with
              | Fixed n when n < 1 -> yield problem $"{field}.quantity" InvalidRange "A fixed quantity must be at least 1."
              | RefillTo n when n < 1 -> yield problem $"{field}.quantity" InvalidRange "A refill target must be at least 1."
              | RefillTo n when limit |> Option.exists (fun l -> n > l) ->
                  yield problem $"{field}.quantity" InvalidRange $"The refill target {n} is above the hand limit {limit.Value}."
              | _ -> ()

              match package.Decks |> List.tryFind (fun d -> d.Id = rule.Source) with
              | Some { Kind = DiscardPile } -> yield problem $"{field}.source" InvalidRange "A rule cannot draw from a discard pile."
              | _ -> () ]

    let private reactions (package: RulesPackage) =
        let policy = package.Settings.ReactionPolicy

        [ if not (ReactionRules.knownWhoMayReact.Contains policy.WhoMayReact) then
              yield
                  problem
                      "settings.reactionPolicy.whoMayReact"
                      UnsupportedOperation
                      $"'{policy.WhoMayReact}' is not a supported value."

          match policy.Priority with
          | Some [] -> yield problem "settings.reactionPolicy.priority" InvalidRange "A priority list needs at least one entry; omit it to require a game master ruling."
          | Some entries ->
              yield! duplicates "settings.reactionPolicy.priority" entries

              for entry in entries do
                  if entry.StartsWith "spend:" then
                      let resource = entry.Substring 6

                      if not (package.Resources |> List.exists (fun r -> r.Id = resource)) then
                          yield problem "settings.reactionPolicy.priority" MissingReference $"Resource '{resource}' is not defined in this package."
                  elif entry <> "play-card" && entry <> "spend" then
                      yield problem "settings.reactionPolicy.priority" UnsupportedOperation $"'{entry}' is not a reaction class."
          | None -> () ]

    /// Every problem found; an empty list means the package may be activated.
    let validate (package: RulesPackage) : PackageProblem list =
        [ yield! duplicates "cards" (package.Cards |> List.map (fun c -> let (CardDefinitionId id) = c.Id in id))
          yield! duplicates "decks" (package.Decks |> List.map _.Id)
          yield! duplicates "resources" (package.Resources |> List.map _.Id)
          yield! duplicates "dicePresets" (package.DicePresets |> List.map _.Id)
          yield! duplicates "drawRules" (package.DrawRules |> List.map _.Id)
          yield! package.Resources |> List.collect ranges
          yield! references package
          yield! deckSources package
          yield! versions package
          yield! dice package
          yield! decks package
          yield! drawRules package
          yield! reactions package ]

    /// As `validate`, and also checks that the declared base revision is one
    /// the installation knows (AV-014).
    let validateWith (known: PackageRevision list) (package: RulesPackage) : PackageProblem list =
        validate package
        @ [ match package.BasedOn with
            | Some baseRevision when not (List.contains baseRevision known) ->
                yield problem "basedOn" MissingReference $"Base revision {(let (PackageId id) = baseRevision.Package in id)}@{baseRevision.Revision} is not available."
            | _ -> () ]
