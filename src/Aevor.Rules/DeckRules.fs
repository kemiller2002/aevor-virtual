namespace Aevor.Rules

open Aevor.Contracts

/// What an advancement's deck rule permits, and whether a chosen change is
/// legal against a deck (AV-148, DF-AEVOR-2026-0016). Pure: it works on deck
/// lists (every card definition with its copies) and never on copies.
[<RequireQualifiedAccess>]
module DeckRules =
    /// A chosen change as copies by card definition: a swap is both an
    /// addition and a removal.
    type Resolved =
        { Additions: DeckEntry list
          Removals: DeckEntry list }

    let private name (CardDefinitionId id) = id

    /// One entry per card, copies summed, in card order.
    let merge (entries: DeckEntry list) : DeckEntry list =
        entries
        |> List.groupBy _.Card
        |> List.map (fun (card, group) -> { Card = card; Copies = group |> List.sumBy _.Copies })
        |> List.filter (fun e -> e.Copies > 0)
        |> List.sortBy (fun e -> name e.Card)

    let size (deck: DeckEntry list) = deck |> List.sumBy _.Copies

    let isEmpty (choice: DeckChoice) = choice.Add.IsEmpty && choice.Remove.IsEmpty && choice.Swap.IsEmpty

    let private within (kind: string) (permitted: DeckEntry list) (chosen: DeckEntry list) =
        let allowed = merge permitted |> List.map (fun e -> e.Card, e.Copies) |> Map.ofList

        [ for e in chosen do
              if e.Copies <= 0 then
                  yield $"Choose at least one copy of {name e.Card} to {kind}."
          for e in merge chosen do
              match allowed |> Map.tryFind e.Card with
              | None -> yield $"This advancement does not let you {kind} {name e.Card}."
              | Some most when e.Copies > most -> yield $"This advancement lets you {kind} at most {most} of {name e.Card}."
              | Some _ -> () ]

    /// The choice as copies by card, or every reason it falls outside what the
    /// rule permits.
    let resolve (rule: DeckChangeRule) (choice: DeckChoice) : Result<Resolved, string list> =
        let swaps =
            [ for s in choice.Swap do
                  if s.Copies <= 0 then
                      yield Error $"Choose at least one copy of {name s.Out} to swap."
                  else
                      let most =
                          rule.Swaps
                          |> List.filter (fun p -> p.Out = s.Out && p.In = s.In)
                          |> List.sumBy _.Copies

                      if most = 0 then yield Error $"This advancement does not let you swap {name s.Out} for {name s.In}."
                      else yield Ok s ]

        let swapped =
            swaps
            |> List.choose (function Ok s -> Some s | Error _ -> None)
            |> List.groupBy (fun s -> s.Out, s.In)

        let overSwapped =
            [ for ((o, i), group) in swapped do
                  let most = rule.Swaps |> List.filter (fun p -> p.Out = o && p.In = i) |> List.sumBy _.Copies
                  let chosen = group |> List.sumBy _.Copies

                  if chosen > most then
                      yield $"This advancement lets you swap at most {most} of {name o} for {name i}." ]

        let problems =
            within "add" rule.Additions choice.Add
            @ within "remove" rule.Removals choice.Remove
            @ (swaps |> List.choose (function Error e -> Some e | Ok _ -> None))
            @ overSwapped

        if problems.IsEmpty then
            let swapList = choice.Swap
            Ok
                { Additions = merge (choice.Add @ [ for s in swapList -> { Card = s.In; Copies = s.Copies } ])
                  Removals = merge (choice.Remove @ [ for s in swapList -> { Card = s.Out; Copies = s.Copies } ]) }
        else
            Error problems

    /// The deck after the change, or why it cannot be made: a removal needs
    /// the copies to exist.
    let apply (deck: DeckEntry list) (change: Resolved) : Result<DeckEntry list, string> =
        let held = merge deck |> List.map (fun e -> e.Card, e.Copies) |> Map.ofList

        match change.Removals |> List.tryFind (fun r -> (held |> Map.tryFind r.Card |> Option.defaultValue 0) < r.Copies) with
        | Some r ->
            let have = held |> Map.tryFind r.Card |> Option.defaultValue 0
            Error $"The deck holds {have} of {name r.Card}, not the {r.Copies} to remove."
        | None ->
            let removed =
                [ for e in merge deck ->
                      { e with Copies = e.Copies - (change.Removals |> List.filter (fun r -> r.Card = e.Card) |> List.sumBy _.Copies) } ]

            Ok(merge (removed @ change.Additions))

    /// Prerequisites and size limits of the rule against the deck before and
    /// after the change, and the advancements the character already took.
    let check (rule: DeckChangeRule) (taken: string list) (before: DeckEntry list) (after: DeckEntry list) : string list =
        let held = merge before |> List.map (fun e -> e.Card, e.Copies) |> Map.ofList
        let total = size after

        [ for need in rule.RequiresCards do
              let have = held |> Map.tryFind need.Card |> Option.defaultValue 0

              if have < need.Copies then
                  yield $"The deck must hold {need.Copies} of {name need.Card} first."

          for need in rule.RequiresAdvancements do
              if not (List.contains need taken) then
                  yield $"The character must have taken {need} first."

          match rule.MinSize with
          | Some least when total < least -> yield $"The deck would hold {total} cards, fewer than the {least} required."
          | _ -> ()

          match rule.MaxSize with
          | Some most when total > most -> yield $"The deck would hold {total} cards, more than the {most} allowed."
          | _ -> () ]
