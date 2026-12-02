namespace Aevor.Rules

open Aevor.Contracts

/// Scenario validation (AV-137) and handout rules (AV-142, AV-143). Pure.
[<RequireQualifiedAccess>]
module ScenarioRules =
    let private problem field kind detail =
        { Field = field
          Kind = kind
          Detail = detail }

    /// A scenario plays under the revision it was written for and under the
    /// revisions it declares compatible, and only those (decision 13).
    /// Ancestry (`BasedOn`) proves nothing: a descendant can remove a card,
    /// change a trigger or invalidate a starting deck.
    let private declared (package: RulesPackage) (scenario: Scenario) =
        scenario.Rules = package.Revision || List.contains package.Revision scenario.Compatible

    /// The definitions and behaviour the scenario needs that the package no
    /// longer (or never) provides, each named (decision 13).
    let private requirements (package: RulesPackage) (scenario: Scenario) =
        let needs = scenario.Requires

        [ for r in needs.Resources do
              if not (package.Resources |> List.exists (fun d -> d.Id = r)) then
                  yield problem "requires.resources" MissingReference $"The scenario needs the resource '{r}', which these rules do not define."

          for d in needs.Decks do
              if not (package.Decks |> List.exists (fun x -> x.Id = d)) then
                  yield problem "requires.decks" MissingReference $"The scenario needs the deck '{d}', which these rules do not define."

          for rule in needs.DrawRules do
              match package.DrawRules |> List.tryFind (fun x -> x.Id = rule) with
              | None -> yield problem "requires.drawRules" MissingReference $"The scenario needs the draw rule '{rule}', which these rules do not define."
              | Some found when not (package.Decks |> List.exists (fun d -> d.Id = found.Source)) ->
                  yield problem "requires.drawRules" MissingReference $"The draw rule '{rule}' these rules define draws from a deck that does not exist."
              | Some _ -> ()

          for c in needs.Cards do
              if not (package.Cards |> List.exists (fun x -> x.Id = c)) then
                  let (CardDefinitionId id) = c
                  yield problem "requires.cards" MissingReference $"The scenario needs the card '{id}', which these rules do not define."

          for cap in needs.Capabilities do
              if not (package.Capabilities |> List.exists (fun x -> x.Id = cap)) then
                  yield problem "requires.capabilities" MissingReference $"The scenario needs the capability '{cap}', which these rules do not define." ]

    let validate (package: RulesPackage) (seats: Set<SeatId>) (assignments: (string * SeatId) list) (scenario: Scenario) : PackageProblem list =
        let slots = scenario.Characters |> List.map _.Slot

        [ if not (declared package scenario) then
              yield problem "rules" IncompatibleVersion "The scenario does not declare these rules revision as compatible."

          yield! requirements package scenario

          for (slot, _) in assignments do
              if not (List.contains slot slots) then
                  yield problem $"assignments[{slot}]" MissingReference $"The scenario has no character slot '{slot}'."

          for slot in slots do
              match assignments |> List.filter (fun (s, _) -> s = slot) with
              | [] -> yield problem $"assignments[{slot}]" MissingReference $"Slot '{slot}' needs a seat."
              | [ (_, seat) ] when not (seats.Contains seat) ->
                  yield problem $"assignments[{slot}]" MissingReference "That seat is not at this table."
              | [ _ ] -> ()
              | _ -> yield problem $"assignments[{slot}]" DuplicateIdentifier $"Slot '{slot}' is assigned more than once."

          let seatsUsed = assignments |> List.map snd

          if (List.distinct seatsUsed).Length <> seatsUsed.Length then
              yield problem "assignments" DuplicateIdentifier "A seat can take only one character slot."

          for c in scenario.Characters do
              for (resource, value) in c.Resources do
                  match package.Resources |> List.tryFind (fun r -> r.Id = resource) with
                  | None -> yield problem $"characters[{c.Slot}].resources" MissingReference $"Resource '{resource}' is not defined in the rules."
                  | Some d when value < d.Minimum || value > d.Maximum ->
                      yield problem $"characters[{c.Slot}].resources" InvalidRange $"{resource} {value} is outside {d.Minimum}..{d.Maximum}."
                  | Some _ -> ()

          let handoutIds = scenario.Handouts |> List.map (fun h -> let (HandoutId id) = h.Id in id)

          for dup in handoutIds |> List.countBy id |> List.filter (fun (_, n) -> n > 1) do
              yield problem "handouts" DuplicateIdentifier $"Handout '{fst dup}' is defined more than once."

          for h in scenario.Handouts do
              let (HandoutId hid) = h.Id

              if h.Portions.IsEmpty then
                  yield problem $"handouts[{hid}]" InvalidRange "A handout needs at least one portion."

              for dup in h.Portions |> List.map _.Id |> List.countBy id |> List.filter (fun (_, n) -> n > 1) do
                  yield problem $"handouts[{hid}]" DuplicateIdentifier $"Portion '{fst dup}' is defined more than once."

              for p in h.Portions do
                  if p.Image.IsSome && (p.Description |> Option.forall System.String.IsNullOrWhiteSpace) then
                      yield problem $"handouts[{hid}].portions[{p.Id}]" InvalidRange "An image portion needs a description or transcript."
                  elif p.Image.IsNone && System.String.IsNullOrWhiteSpace p.Text then
                      yield problem $"handouts[{hid}].portions[{p.Id}]" InvalidRange "A portion needs text." ]

[<RequireQualifiedAccess>]
module Scenarios =
    /// A placeholder scenario on the starter preset, replaced by authored
    /// content (AV-137). Two pregenerated characters, one staged handout.
    let starter: Scenario =
        { Ref = { Id = "starter-scenario"; Revision = 1 }
          Name = "Starter scenario (provisional)"
          Rules = Presets.starterRevision
          // Declared compatible with the revisions that carry its starter
          // content forward; each must still pass `Requires` (decision 13).
          Compatible = [ Presets.starterR2.Revision; Presets.starterR3.Revision; Presets.starterR4.Revision; Presets.starterR5.Revision; Presets.advancementDemo.Revision ]
          Requires =
            { Resources = [ "resolve" ]
              Decks = [ "personal"; "encounter" ]
              DrawRules = [ "opening-deal"; "encounter-reveal" ]
              Cards = [ CardDefinitionId "universal-1"; CardDefinitionId "encounter-1" ]
              Capabilities = [] }
          Characters =
            [ { Slot = "first"; Name = "First pregenerated character"; Resources = [ "resolve", 3 ] }
              { Slot = "second"; Name = "Second pregenerated character"; Resources = [ "resolve", 2 ] } ]
          Encounters = [ "Opening encounter" ]
          Handouts =
            [ { Id = HandoutId "telegram"
                Title = "A telegram"
                Portions =
                  [ { Id = "front"; Text = "Placeholder front of the telegram."; Image = None; Description = None }
                    { Id = "back"; Text = "Placeholder back of the telegram."; Image = None; Description = None } ] } ]
          GmNotes = "Placeholder game master notes." }

    let find (reference: ScenarioRef) : Scenario option =
        [ starter ] |> List.tryFind (fun s -> s.Ref = reference)
