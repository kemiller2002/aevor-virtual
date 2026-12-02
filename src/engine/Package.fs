namespace Aevor.Engine

open Aevor.Contracts

/// The rules package the table plays (AV-008): at a real table, the room's
/// pinned package as the host serves it to this seat
/// (GET /api/rooms/{room}/rules); at a practice table, the rehearsal package
/// the scripted table plays. The client shows these definitions; it never
/// decides what one does (AV-075).
[<RequireQualifiedAccess>]
module Package =
    let private served (model: Model) = if model.Practice then None else model.Rules |> Option.map _.Package

    /// A card's definition, by id.
    let card (model: Model) : CardDefinitionId -> CardDefinition option =
        match served model with
        | Some package ->
            let index = package.Cards |> List.map (fun d -> d.Id, d) |> Map.ofList
            index.TryFind
        | None when model.Practice -> Catalogue.tryFind
        | None -> fun _ -> None

    /// Every card this seat may read: what a game master may print (AV-059).
    let cards (model: Model) =
        match served model with
        | Some package -> package.Cards
        | None when model.Practice -> Catalogue.all
        | None -> []

    /// The package's name and revision, shown during play (AV-008).
    let label (model: Model) =
        match served model with
        | Some package ->
            let (PackageId id) = package.Revision.Package
            $"Rules: {package.Name} ({id}, revision {package.Revision.Revision})"
        | None when model.Practice -> $"Rules: {Scripted.packageName} (practice only)"
        | None -> ""

    /// The pile the game master reveals encounter cards from: the pinned
    /// package's deck of type EncounterDeck (AV-029). None while the package
    /// is unknown or when it has no such deck, so the table offers no reveal.
    /// The practice table has its own scripted encounter deck.
    let encounterPile (model: Model) : PileId option =
        match served model with
        | Some package ->
            package.Decks
            |> List.tryFind (fun d -> d.Kind = EncounterDeck)
            |> Option.map (fun d -> PileId d.Id)
        | None when model.Practice -> Some Scripted.encounterPile
        | None -> None

    /// The dice presets of the served package that name a degree table on
    /// the roll's own total: the rolls that carry a degree of success
    /// (AV-024, DF-AEVOR-2026-0015). Plain rolls are the client's own and
    /// carry none. Presets on an opposed margin are left out: their degree
    /// is known only once two rolls are compared.
    let degreePresets (model: Model) : DicePreset list =
        match served model with
        | Some package ->
            package.DicePresets
            |> List.filter (fun p ->
                p.DegreeTable
                |> Option.exists (fun id -> package.DegreeTables |> List.exists (fun t -> t.Id = id && t.Basis = RollTotal)))
        | None -> []

    /// The turn mechanics (AV-037); None while the package is unknown.
    let turns (model: Model) =
        match served model with
        | Some package -> Some package.Settings.Turns
        | None when model.Practice -> Some Scripted.turns
        | None -> None

    /// Whether the pinned package lets players leave a group (owner decision 11);
    /// an unknown package, and the rehearsal table, keep players in.
    let playersMayLeave (model: Model) =
        match served model with
        | Some package -> package.Settings.Groups.PlayersMayLeave
        | None -> false

    /// The capabilities a game master may give a creature (AV-038).
    let capabilities (model: Model) =
        match served model with
        | Some package -> package.Capabilities
        | None when model.Practice -> Scripted.capabilities
        | None -> []

    /// The advancements the pinned package defines (AV-148), as (id, label).
    /// The rehearsal package defines none.
    let advancements (model: Model) =
        match served model with
        | Some package -> package.Advancements |> List.map (fun a -> a.Id, a.Label)
        | None -> []

    /// The deck change an advancement of the pinned package permits (AV-148).
    let deckRule (model: Model) (advancement: string) : DeckChangeRule option =
        match served model with
        | Some package -> package.Advancements |> List.tryFind (fun a -> a.Id = advancement) |> Option.bind _.Deck
        | None -> None

    /// The resources a group may pool (AV-038).
    let resources (model: Model) =
        match served model with
        | Some package -> package.Resources |> List.map (fun r -> r.Id, r.Label)
        | None -> [ Catalogue.resolveResource, Catalogue.resourceLabel Catalogue.resolveResource ]

    /// Card definitions the table has named that the served package does not
    /// hold: an encounter card revealed since the rules were read.
    let missing (model: Model) =
        match served model with
        | Some package ->
            let known = package.Cards |> List.map _.Id |> Set.ofList
            Set.difference (Facts.definitions model.Facts) known
        | None -> Set.empty
