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
              | Some op when not (DiceRules.isSupported op) ->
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

    let private extras (package: RulesPackage) =
        let resources = package.Resources |> List.map _.Id |> Set.ofList
        let ruleIds = package.DrawRules |> List.map _.Id |> Set.ofList
        let cardIds = package.Cards |> List.map (fun c -> let (CardDefinitionId id) = c.Id in id) |> Set.ofList

        [ for rule in package.DrawRules do
              let field = $"drawRules[{rule.Id}]"
              yield! duplicates $"{field}.bonuses" (rule.Bonuses |> List.map _.Id)

              // Equal priorities would leave the stacking order ambiguous (AV-117).
              for (priority, group) in rule.Bonuses |> List.groupBy _.Priority do
                  if group.Length > 1 then
                      let names = group |> List.map _.Id |> String.concat ", "
                      yield problem $"{field}.bonuses" InvalidRange $"Bonuses {names} share priority {priority}; give each a distinct priority."

              for b in rule.Bonuses do
                  if b.Extra < 1 then
                      yield problem $"{field}.bonuses[{b.Id}]" InvalidRange "A bonus adds at least one card."

                  match b.Condition with
                  | ResourceAtLeast(r, _) when not (resources.Contains r) ->
                      yield problem $"{field}.bonuses[{b.Id}]" MissingReference $"Resource '{r}' is not defined in this package."
                  | _ -> ()

              match rule.Cost with
              | Some c when not (resources.Contains c.Resource) ->
                  yield problem $"{field}.cost" MissingReference $"Resource '{c.Resource}' is not defined in this package."
              | Some c when c.Amount < 1 -> yield problem $"{field}.cost" InvalidRange "A cost is at least 1."
              | _ -> ()

              match rule.Replacement with
              | Some r when not (ruleIds.Contains r) -> yield problem $"{field}.replacement" MissingReference $"Rule '{r}' is not defined in this package."
              | Some r when r = rule.Id -> yield problem $"{field}.replacement" InvalidRange "A rule cannot replace itself."
              | Some _ ->
                  // Follow the chain at most once around: a cycle never ends (AV-117).
                  let next id = package.DrawRules |> List.tryFind (fun x -> x.Id = id) |> Option.bind _.Replacement

                  let rec walk id seen =
                      match next id with
                      | None -> false
                      | Some n when Set.contains n seen -> true
                      | Some n -> walk n (Set.add n seen)

                  if walk rule.Id (Set.singleton rule.Id) then
                      yield problem $"{field}.replacement" InvalidRange "Replacement rules form a cycle."
              | None -> ()

          let granted =
              (package.Occupations |> List.collect _.Abilities) @ (package.Advancements |> List.collect _.Grants) |> Set.ofList

          yield! duplicates "occupations" (package.Occupations |> List.map _.Id)
          yield! duplicates "advancements" (package.Advancements |> List.map _.Id)

          for o in package.Occupations do
              let field = $"occupations[{o.Id}]"

              for (resource, amount) in o.Allocations do
                  match package.Resources |> List.tryFind (fun r -> r.Id = resource) with
                  | None -> yield problem field MissingReference $"Resource '{resource}' is not defined in this package."
                  | Some d when amount < d.Minimum || amount > d.Maximum ->
                      yield problem field InvalidRange $"{resource} {amount} is outside {d.Minimum}..{d.Maximum}."
                  | Some _ -> ()

              for need in o.Requires do
                  if not (List.contains need o.Abilities) then
                      yield problem field MissingReference $"It requires '{need}', which the occupation does not grant."

              for clash in o.Conflicts do
                  if List.contains clash o.Abilities then
                      yield problem field InvalidRange $"It both grants and conflicts with '{clash}'."

              match o.StartingDeck with
              | Some d when not (package.Decks |> List.exists (fun x -> x.Id = d && (match x.Kind with PersonalDeck _ -> true | _ -> false))) ->
                  yield problem field MissingReference $"Starting deck '{d}' is not a personal deck of this package."
              | _ -> ()

          for a in package.Advancements do
              let field = $"advancements[{a.Id}]"

              for need in a.Requires do
                  if not (granted.Contains need) then
                      yield problem field MissingReference $"It requires '{need}', which nothing grants."

              for (resource, _) in a.ResourceChanges do
                  if not (resources.Contains resource) then
                      yield problem field MissingReference $"Resource '{resource}' is not defined in this package."

              match a.Deck with
              | None -> ()
              | Some rule ->
                  let known (card: CardDefinitionId) = let (CardDefinitionId id) = card in cardIds.Contains id

                  for e in rule.Additions @ rule.Removals @ rule.RequiresCards do
                      let (CardDefinitionId id) = e.Card

                      if not (known e.Card) then yield problem field MissingReference $"'{id}' is not a card of this package."
                      if e.Copies <= 0 then yield problem field InvalidRange $"{id} needs at least one copy."

                  for sw in rule.Swaps do
                      for card in [ sw.Out; sw.In ] do
                          let (CardDefinitionId id) = card
                          if not (known card) then yield problem field MissingReference $"'{id}' is not a card of this package."

                      if sw.Copies <= 0 then yield problem field InvalidRange "A swap needs at least one copy."
                      if sw.Out = sw.In then yield problem field InvalidRange "A swap must trade one card for another."

                  for need in rule.RequiresAdvancements do
                      if not (package.Advancements |> List.exists (fun x -> x.Id = need)) then
                          yield problem field MissingReference $"It requires advancement '{need}', which this package does not define."

                  match rule.MinSize, rule.MaxSize with
                  | Some low, Some high when low > high -> yield problem field InvalidRange $"Minimum deck size {low} is above the maximum {high}."
                  | _ -> ()

                  if rule.MinSize |> Option.exists (fun n -> n < 0) then yield problem field InvalidRange "A deck size cannot be negative."

          for a in package.Attributions do
              if not (cardIds.Contains a.Subject) then
                  yield problem "attributions" MissingReference $"'{a.Subject}' is not a card of this package."

          for c in package.Cards do
              if c.TextOnly && c.Art.IsSome then
                  let (CardDefinitionId id) = c.Id
                  yield problem $"cards[{id}]" InvalidRange "A text-only card has no art." ]

    /// Degree tables (AV-024, DF-AEVOR-2026-0015): a table has at least one
    /// degree; each degree needs a label and a sensible range; no two degrees
    /// of one table may cover the same value, so a value reaches at most one;
    /// and a preset may name only a table the package defines.
    let private degreeTables (package: RulesPackage) =
        let low (d: DegreeDefinition) = d.AtLeast |> Option.defaultValue System.Int32.MinValue
        let high (d: DegreeDefinition) = d.AtMost |> Option.defaultValue System.Int32.MaxValue

        [ yield! duplicates "degreeTables" (package.DegreeTables |> List.map _.Id)

          for t in package.DegreeTables do
              let field = $"degreeTables[{t.Id}]"

              if System.String.IsNullOrWhiteSpace t.Label then
                  yield problem field InvalidRange "A degree table needs a label."

              if t.Degrees.IsEmpty then
                  yield problem field InvalidRange "A degree table needs at least one degree."

              yield! duplicates $"{field}.degrees" (t.Degrees |> List.map _.Id)

              for d in t.Degrees do
                  if System.String.IsNullOrWhiteSpace d.Label then
                      yield problem $"{field}.degrees[{d.Id}]" InvalidRange "A degree needs a label."

                  if low d > high d then
                      yield problem $"{field}.degrees[{d.Id}]" InvalidRange $"At least {low d} is above at most {high d}."

              for (a, b) in List.allPairs t.Degrees t.Degrees |> List.filter (fun (a, b) -> a.Id < b.Id) do
                  if low a <= high b && low b <= high a then
                      yield problem $"{field}.degrees" InvalidRange $"'{a.Id}' and '{b.Id}' cover the same values."

          let tables = package.DegreeTables |> List.map _.Id |> Set.ofList

          for preset in package.DicePresets do
              match preset.DegreeTable with
              | Some table when not (tables.Contains table) ->
                  yield problem $"dicePresets[{preset.Id}].degreeTable" MissingReference $"Degree table '{table}' is not defined in this package."
              | _ -> () ]

    /// Item rules (AV-042): each names a defined card once, and a restriction
    /// is named once.
    let private items (package: RulesPackage) =
        let cards = package.Cards |> List.map _.Id |> Set.ofList

        [ yield! duplicates "items" (package.Items |> List.map (fun i -> let (CardDefinitionId id) = i.Card in id))

          for i in package.Items do
              let (CardDefinitionId id) = i.Card

              if not (cards.Contains i.Card) then
                  yield problem $"items[{id}]" MissingReference $"Card '{id}' is not defined in this package."

              yield! duplicates $"items[{id}].restrictions" (i.Restrictions |> List.map (sprintf "%A"))
              yield! duplicates $"items[{id}].conditions" i.Conditions ]

    /// The handoff policy is explicit (DF-AEVOR-2026-0017 v1.1.0): every
    /// resource has a rule, each names a defined resource once, a transform
    /// names its target, and a resource cannot transform.
    let private handoff (package: RulesPackage) =
        match package.Handoff with
        | None -> []
        | Some policy ->
            let resources = package.Resources |> List.map _.Id |> Set.ofList

            let named (field: string) (action: CarryAction) =
                match action with
                | Transform into when System.String.IsNullOrWhiteSpace into -> [ problem field InvalidRange "A transform names what it becomes." ]
                | _ -> []

            [ yield! named "handoff.injuries" policy.Injuries
              yield! named "handoff.consequences" policy.Consequences
              yield! duplicates "handoff.resources" (policy.Resources |> List.map _.Resource)

              for r in policy.Resources do
                  if not (resources.Contains r.Resource) then
                      yield problem $"handoff.resources[{r.Resource}]" MissingReference $"Resource '{r.Resource}' is not defined in this package."

                  match r.Action with
                  | Transform _ -> yield problem $"handoff.resources[{r.Resource}]" UnsupportedOperation "A resource carries, resets or expires; it does not transform."
                  | _ -> ()

              for id in resources do
                  if not (policy.Resources |> List.exists (fun r -> r.Resource = id)) then
                      yield problem "handoff.resources" MissingReference $"Resource '{id}' has no handoff rule; say whether it carries, resets or expires." ]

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
          yield! reactions package
          yield! duplicates "capabilities" (package.Capabilities |> List.map _.Id)
          yield! items package
          yield! handoff package
          yield! degreeTables package
          match package.Settings.Turns.TimerSeconds with
          | Some s when s < 1 -> yield problem "settings.turns.timerSeconds" InvalidRange "A turn timer must be at least 1 second."
          | _ -> ()
          match package.Settings.Turns.NarrativePrompt with
          | Some p when System.String.IsNullOrWhiteSpace p -> yield problem "settings.turns.narrativePrompt" InvalidRange "A narrative prompt needs text; omit it for none."
          | _ -> ()
          yield! extras package ]

    /// As `validate`, and also checks that the declared base revision is one
    /// the installation knows (AV-014).
    let validateWith (known: PackageRevision list) (package: RulesPackage) : PackageProblem list =
        validate package
        @ [ match package.BasedOn with
            | Some baseRevision when not (List.contains baseRevision known) ->
                yield problem "basedOn" MissingReference $"Base revision {(let (PackageId id) = baseRevision.Package in id)}@{baseRevision.Revision} is not available."
            | _ -> () ]
