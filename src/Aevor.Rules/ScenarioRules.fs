namespace Aevor.Rules

open Aevor.Contracts

/// Scenario validation (AV-137) and handout rules (AV-142, AV-143). Pure.
[<RequireQualifiedAccess>]
module ScenarioRules =
    let private problem field kind detail =
        { Field = field
          Kind = kind
          Detail = detail }

    /// A scenario written for a revision plays in a room pinned to that
    /// revision or to one that declares it as its base (AV-014): the starter
    /// scenario, written for revision 1, still launches in revision 2 rooms,
    /// the default since DF-AEVOR-2026-0014.
    let private plays (package: RulesPackage) (scenario: Scenario) =
        scenario.Rules = package.Revision || package.BasedOn = Some scenario.Rules

    /// Problems that stop a launch: the scenario's rules must be the room's
    /// pinned revision (or its base), every slot assigned to a distinct known seat, every
    /// resource defined and in range, and every image portion described
    /// (AV-137, AV-143).
    let validate (package: RulesPackage) (seats: Set<SeatId>) (assignments: (string * SeatId) list) (scenario: Scenario) : PackageProblem list =
        let slots = scenario.Characters |> List.map _.Slot

        [ if not (plays package scenario) then
              yield problem "rules" IncompatibleVersion "The scenario needs a different rules package revision than the room's."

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
          Compatible = [ Presets.starterR2.Revision ]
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
