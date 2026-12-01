namespace Aevor.Rules

open Aevor.Contracts

/// Authoring operations on packages (AV-013, AV-014): clone, compare,
/// publish an immutable revision, and combine house-rule overrides with a base
/// revision into the effective package. All pure.
[<RequireQualifiedAccess>]
module PackageTools =
    type ChangeKind =
        | Added
        | Removed
        | Changed

    type Change =
        { Field: string
          Kind: ChangeKind
          Before: string option
          After: string option }

    /// A working copy for edits: the next revision, based on the source.
    let clone (source: RulesPackage) : RulesPackage =
        { source with
            Revision = { source.Revision with Revision = source.Revision.Revision + 1 }
            BasedOn = Some source.Revision }

    let private byId (name: string) (items: 'T list) (id: 'T -> string) =
        items |> List.map (fun i -> $"{name}[{id i}]", i)

    let private compareSets (before: (string * 'T) list) (after: (string * 'T) list) : Change list =
        let b = Map.ofList before
        let a = Map.ofList after

        [ for (field, v) in before do
              match Map.tryFind field a with
              | None -> yield { Field = field; Kind = Removed; Before = Some(sprintf "%A" v); After = None }
              | Some w when w <> v -> yield { Field = field; Kind = Changed; Before = Some(sprintf "%A" v); After = Some(sprintf "%A" w) }
              | Some _ -> ()

          for (field, w) in after do
              if not (Map.containsKey field b) then
                  yield { Field = field; Kind = Added; Before = None; After = Some(sprintf "%A" w) } ]

    /// What changed from one revision to another, by field (AV-013).
    let diff (before: RulesPackage) (after: RulesPackage) : Change list =
        let cardId (c: CardDefinition) = let (CardDefinitionId id) = c.Id in id

        [ if before.Name <> after.Name then
              yield { Field = "name"; Kind = Changed; Before = Some before.Name; After = Some after.Name }

          yield! compareSets (byId "resources" before.Resources _.Id) (byId "resources" after.Resources _.Id)
          yield! compareSets (byId "dicePresets" before.DicePresets _.Id) (byId "dicePresets" after.DicePresets _.Id)
          yield! compareSets (byId "cards" before.Cards cardId) (byId "cards" after.Cards cardId)
          yield! compareSets (byId "decks" before.Decks _.Id) (byId "decks" after.Decks _.Id)
          yield! compareSets (byId "drawRules" before.DrawRules _.Id) (byId "drawRules" after.DrawRules _.Id)

          if before.Settings <> after.Settings then
              yield { Field = "settings"; Kind = Changed; Before = Some(sprintf "%A" before.Settings); After = Some(sprintf "%A" after.Settings) } ]

    /// Publishes a new immutable revision: it must validate and be newer than
    /// every published revision of the package, and never replaces one
    /// (AV-008, AV-013).
    let publish (published: PackageRevision list) (package: RulesPackage) : Result<RulesPackage, PackageProblem list> =
        let sameFamily = published |> List.filter (fun r -> r.Package = package.Revision.Package)
        let latest = sameFamily |> List.map _.Revision |> List.fold max 0

        let versionProblems =
            if sameFamily |> List.contains package.Revision then
                [ { Field = "revision"; Kind = DuplicateIdentifier; Detail = "That revision is already published and cannot change." } ]
            elif package.Revision.Revision <= latest then
                [ { Field = "revision"; Kind = IncompatibleVersion; Detail = $"Revision {package.Revision.Revision} is not newer than the published revision {latest}." } ]
            else
                []

        // Imported text and art may be published only with permission (AV-017).
        let permissionProblems =
            [ for a in package.Attributions do
                  if a.Permission <> Permitted then
                      yield { Field = "attributions"; Kind = InvalidRange; Detail = $"'{a.Subject}' from {a.Source} has no publication permission." } ]

        match versionProblems @ permissionProblems @ PackageValidation.validateWith published package with
        | [] -> Ok package
        | problems -> Error problems

/// House rules: a base revision plus declared overrides, resolved into the
/// effective package a room is pinned to and replayed from (AV-014).
[<RequireQualifiedAccess>]
module HouseRules =
    type Override =
        | Resource of ResourceDefinition
        | DicePreset of DicePreset
        | Card of CardDefinition
        | Deck of DeckDefinition
        | DrawRule of DrawRule
        | Settings of PackageSettings
        /// Removes the base's item with this field, e.g. "drawRules[player-draw]".
        | Remove of field: string

    let target =
        function
        | Resource r -> $"resources[{r.Id}]"
        | DicePreset p -> $"dicePresets[{p.Id}]"
        | Card c -> let (CardDefinitionId id) = c.Id in $"cards[{id}]"
        | Deck d -> $"decks[{d.Id}]"
        | DrawRule r -> $"drawRules[{r.Id}]"
        | Settings _ -> "settings"
        | Remove field -> field

    /// Two overrides of the same target, which a person must settle (AV-014).
    type Conflict = { Target: string; Candidates: int list }

    let private replaceOrAdd (items: 'T list) (id: 'T -> string) (item: 'T) =
        if items |> List.exists (fun i -> id i = id item) then
            items |> List.map (fun i -> if id i = id item then item else i)
        else
            items @ [ item ]

    let private applyOne (package: RulesPackage) (o: Override) : RulesPackage =
        let cardId (c: CardDefinition) = let (CardDefinitionId id) = c.Id in id

        match o with
        | Resource r -> { package with Resources = replaceOrAdd package.Resources _.Id r }
        | DicePreset p -> { package with DicePresets = replaceOrAdd package.DicePresets _.Id p }
        | Card c -> { package with Cards = replaceOrAdd package.Cards cardId c }
        | Deck d -> { package with Decks = replaceOrAdd package.Decks _.Id d }
        | DrawRule r -> { package with DrawRules = replaceOrAdd package.DrawRules _.Id r }
        | Settings s -> { package with Settings = s }
        | Remove field ->
            { package with
                Resources = package.Resources |> List.filter (fun r -> $"resources[{r.Id}]" <> field)
                DicePresets = package.DicePresets |> List.filter (fun p -> $"dicePresets[{p.Id}]" <> field)
                Cards = package.Cards |> List.filter (fun c -> $"cards[{cardId c}]" <> field)
                Decks = package.Decks |> List.filter (fun d -> $"decks[{d.Id}]" <> field)
                DrawRules = package.DrawRules |> List.filter (fun r -> $"drawRules[{r.Id}]" <> field) }

    /// The conflicts among the overrides: targets named more than once.
    let conflicts (overrides: Override list) : Conflict list =
        overrides
        |> List.mapi (fun i o -> target o, i)
        |> List.groupBy fst
        |> List.filter (fun (_, group) -> group.Length > 1)
        |> List.map (fun (t, group) -> { Target = t; Candidates = group |> List.map snd })

    /// The effective package: the base with every override applied, as
    /// revision `revision` based on the base. A conflicting target needs a
    /// resolution naming which candidate wins; without one, nothing applies.
    let effective
        (baseline: RulesPackage)
        (revision: PackageRevision)
        (overrides: Override list)
        (resolutions: Map<string, int>)
        : Result<RulesPackage, Conflict list> =
        let unresolved =
            conflicts overrides
            |> List.filter (fun c ->
                match resolutions |> Map.tryFind c.Target with
                | Some winner -> not (List.contains winner c.Candidates)
                | None -> true)

        if not unresolved.IsEmpty then
            Error unresolved
        else
            let winners =
                overrides
                |> List.indexed
                |> List.filter (fun (i, o) ->
                    match resolutions |> Map.tryFind (target o) with
                    | Some winner -> winner = i
                    | None -> true)
                |> List.map snd

            Ok(
                winners
                |> List.fold applyOne { baseline with Revision = revision; BasedOn = Some baseline.Revision }
            )
