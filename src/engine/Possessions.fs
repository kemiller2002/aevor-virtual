namespace Aevor.Engine

open System
open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.View

/// The game master's two character controls at a real table: giving or taking
/// a possession (AV-042) and advancing a character (AV-148). Each is a
/// command the host decides; the client only chooses from what the pinned
/// package defines and shows what the facts already say. The engine refuses
/// the event for anyone but a game master without asking the host, and a
/// practice table (whose scripted server runs neither command) shows no
/// control at all.
[<RequireQualifiedAccess>]
module Possessions =
    let handles =
        set [ "pickPossessionOwner"; "pickPossessionCard"; "possessionQuantity"; "possessionCondition"; "givePossession"; "takePossession"
              "pickAdvanceOwner"; "pickAdvancement"; "pickAdvanceDeck"; "advanceCharacter" ]

    let private isGm (model: Model) = model.Seat |> Option.exists (Facts.isGameMaster model.Facts)

    /// The controls exist for a game master at a real table only.
    let shown (model: Model) = not model.Practice && model.Seat.IsSome && isGm model

    /// Characters, not creatures: only a character carries possessions or advances.
    let private characters (facts: Facts) =
        facts.Characters |> List.filter (fun c -> not (facts.Creatures |> List.exists (fun x -> x.Id = c.Id)))

    let private decline (model: Model) (why: string) = { model with Standing = Declined why }, []

    let private change (model: Model) (held: bool) =
        let d = model.Draft

        if String.IsNullOrWhiteSpace d.PossessionOwner || String.IsNullOrWhiteSpace d.PossessionCard then
            decline model "Choose a character and a card first."
        else
            let verb = if held then "Give a possession" else "Take a possession away"
            let quantity = match Int32.TryParse(d.PossessionQuantity.Trim()) with | true, n -> n | _ -> 1
            let condition = if String.IsNullOrWhiteSpace d.PossessionCondition then None else Some(d.PossessionCondition.Trim())
            let owner, card = EntityId d.PossessionOwner, CardDefinitionId d.PossessionCard

            if held && (quantity <> 1 || condition.IsSome) then
                // A stack, or one in a stated condition: the host checks the quantity and the package's named conditions.
                Act.guarded model verb (GrantPossession(owner, card, quantity, condition))
            else
                Act.guarded model verb (ChangePossession(owner, card, held))

    /// One permitted change, one copy: "add:card", "remove:card" or "swap:out>in" (AV-148). The player's whole choice is one of the options the pinned package lists.
    let private deckChoice (picked: string) : DeckChoice option =
        let one card : DeckEntry = { Card = CardDefinitionId card; Copies = 1 }
        let none = { Add = []; Remove = []; Swap = [] }

        match picked.Split(':', 2) with
        | [| "add"; card |] -> Some { none with Add = [ one card ] }
        | [| "remove"; card |] -> Some { none with Remove = [ one card ] }
        | [| "swap"; pair |] ->
            match pair.Split('>') with
            | [| out; into |] -> Some { none with Swap = [ { Out = CardDefinitionId out; In = CardDefinitionId into; Copies = 1 } ] }
            | _ -> None
        | _ -> None

    /// The deck changes the chosen advancement permits, as (key, label).
    let private deckOptions (model: Model) (advancement: string) =
        let name (CardDefinitionId raw as id) = Package.card model id |> Option.map _.Name |> Option.defaultValue raw
        let key (CardDefinitionId raw) = raw

        match Package.deckRule model advancement with
        | None -> []
        | Some rule ->
            [ for e in rule.Additions -> $"add:{key e.Card}", $"Add {name e.Card}"
              for e in rule.Removals -> $"remove:{key e.Card}", $"Remove {name e.Card}"
              for s in rule.Swaps -> $"swap:{key s.Out}>{key s.In}", $"Swap {name s.Out} for {name s.In}" ]

    let private advance (model: Model) =
        let d = model.Draft

        if (Package.advancements model).IsEmpty then decline model "The rules package defines no advancements."
        elif String.IsNullOrWhiteSpace d.AdvanceOwner || String.IsNullOrWhiteSpace d.AdvanceChoice then
            decline model "Choose a character and an advancement first."
        else
            let owner = EntityId d.AdvanceOwner

            match deckChoice d.AdvanceDeck with
            | Some choice -> Act.guarded model "Advance a character" (AdvanceCharacterWithDeck(owner, d.AdvanceChoice, choice))
            | None -> Act.guarded model "Advance a character" (AdvanceCharacter(owner, d.AdvanceChoice))

    let update (model: Model) (name: string) (value: string) : Model * Request list =
        let draft f = { model with Draft = f model.Draft }, []

        if not (shown model) then
            decline model "Only a game master can change possessions or advance a character."
        else
            match name with
            | "pickPossessionOwner" -> draft (fun d -> { d with PossessionOwner = value })
            | "pickPossessionCard" -> draft (fun d -> { d with PossessionCard = value })
            | "possessionQuantity" -> draft (fun d -> { d with PossessionQuantity = value })
            | "possessionCondition" -> draft (fun d -> { d with PossessionCondition = value })
            | "givePossession" -> change model true
            | "takePossession" -> change model false
            | "pickAdvanceOwner" -> draft (fun d -> { d with AdvanceOwner = value })
            | "pickAdvancement" -> draft (fun d -> { d with AdvanceChoice = value; AdvanceDeck = "" })
            | "pickAdvanceDeck" -> draft (fun d -> { d with AdvanceDeck = value })
            | "advanceCharacter" -> advance model
            | _ -> model, []

    let private choices (picked: string) (options: (string * string) list) =
        Items [ for key, label in options -> [ "key", Text key; "label", Text label; "picked", Flag(key = picked) ] ]

    let private cardName (model: Model) (id: CardDefinitionId) =
        let (CardDefinitionId raw) = id
        Package.card model id |> Option.map _.Name |> Option.defaultValue raw

    let view (model: Model) : ViewState =
        let on = shown model
        let facts = model.Facts
        let d = model.Draft
        let real = not model.Practice && model.Seat.IsSome
        let held' (c: CharacterFact) = ItemLedger.definitions c.Id facts.Items
        // A game master lists every character; anyone else only characters the facts show holding something (their own: the event audience).
        let who = if on then characters facts else []
        let listed = if on then who else (if real then characters facts |> List.filter (held' >> List.isEmpty >> not) else [])
        let people = [ for c in who -> (let (EntityId k) = c.Id in k), Facts.ownerLabel facts c.Id ]
        let cards = if on then [ for c in Package.cards model -> (let (CardDefinitionId k) = c.Id in k), c.Name ] else []
        let advancements = if on then Package.advancements model else []

        let held (c: CharacterFact) =
            match held' c with
            | [] -> "Holds nothing the table has recorded."
            | items -> "Holds: " + (items |> List.map (cardName model) |> String.concat ", ") + "."

        [ "showPossessions", Value(Flag(on || not listed.IsEmpty))
          "showAdvancement", Value(Flag on)
          "possessionPeople", choices d.PossessionOwner people
          "possessionCards", choices d.PossessionCard cards
          "possessionQuantityValue", Value(Text d.PossessionQuantity)
          "possessionConditionValue", Value(Text d.PossessionCondition)
          "possessionRows",
          Items [ for c in listed -> [ "key", Text(let (EntityId k) = c.Id in k); "name", Text(Facts.ownerLabel facts c.Id); "held", Text(held c) ] ]
          "noPossessionCharacters", Value(Flag(on && who.IsEmpty))
          "canChangePossession", Value(Flag(on && not who.IsEmpty && not cards.IsEmpty))
          "advancePeople", choices d.AdvanceOwner people
          "advancements", choices d.AdvanceChoice advancements
          "deckChanges", choices d.AdvanceDeck (if on then deckOptions model d.AdvanceChoice else [])
          "hasDeckChanges", Value(Flag(on && not (deckOptions model d.AdvanceChoice).IsEmpty))
          "hasAdvancements", Value(Flag(on && not advancements.IsEmpty && not who.IsEmpty))
          "noAdvancements", Value(Flag(on && advancements.IsEmpty))
          "advanceNeedsCharacter", Value(Flag(on && not advancements.IsEmpty && who.IsEmpty)) ]
