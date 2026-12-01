namespace Aevor.Engine

open Aevor.Contracts

/// The rules content the rehearsal table plays with, and the words the client
/// uses for it. The client never decides what a card does (AV-075); it shows
/// the definition the pinned package supplies. Until the server serves the
/// package, these definitions stand in for it.
[<RequireQualifiedAccess>]
module Catalogue =
    /// The id of Resolve in the pinned package (Aevor.Rules.Presets.starter),
    /// until the server serves the package to the client.
    let resolveResource = "resolve"

    /// The words for a resource id; an id this client has no label for is shown as it is.
    let resourceLabel (id: string) = if id = resolveResource then "Resolve" else id

    /// A scenario the game master can launch, and the character slots seats take
    /// (a copy of the pinned package's scenario until the server serves it).
    type ScenarioInfo =
        { Ref: ScenarioRef
          Name: string
          Slots: (string * string) list }

    let scenarios: ScenarioInfo list =
        [ { Ref = { Id = "starter-scenario"; Revision = 1 }
            Name = "Starter scenario (provisional)"
            Slots = [ "first", "First pregenerated character"; "second", "Second pregenerated character" ] } ]

    let scenarioName (reference: ScenarioRef) =
        scenarios |> List.tryFind (fun s -> s.Ref = reference) |> Option.map _.Name |> Option.defaultValue reference.Id

    let private card id name kind effect timing cost flavor : CardDefinition =
        { Id = CardDefinitionId id
          Name = name
          CardType = kind
          Effect = effect
          Timing = timing
          Cost = cost
          Flavor = flavor
          Art = None
          TextOnly = false }

    let definitions: CardDefinition list =
        [ card "ember-strike" "Ember Strike" "Personal" "Add 2 to the total of a roll you made this exchange." (Some "After one of your rolls") (Some "1 Resolve") (Some "A single bright spark, and then the whole gallery was lit.")
          card "steady-hand" "Steady Hand" "Personal" "Reroll one die of your latest roll. The first result stays visible beside the new one." (Some "After one of your rolls") None None
          card
              "borrowed-luck"
              "Borrowed Luck"
              "Personal"
              "Choose another seat. Until the end of this exchange, that seat adds 1 to every roll it makes, and you subtract 1 from every roll you make. If you have no Resolve left when the exchange ends, you must discard a card at random from your hand and tell the table which one it was, even if the card was face down."
              (Some "Any time during an exchange")
              (Some "2 Resolve")
              (Some "Luck is a loan, and the lender keeps the books.")
          card "second-wind" "Second Wind" "Personal" "Gain 1 Resolve." (Some "On your turn") None None
          card "cold-reading" "Cold Reading" "Personal" "Ask the game master one yes-or-no question about the encounter card." (Some "Before you roll") (Some "1 Resolve") None
          card "collapsing-gallery" "The Collapsing Gallery" "Encounter" "Every seat rolls 1d6 at the start of each exchange. On a 1 or 2 the seat loses 1 Resolve." (Some "Each exchange") None (Some "Plaster dust, and a long way to the door.") ]

    /// The starter package's cards (Aevor.Rules.Presets.starter), by id, until the
    /// server serves the pinned package to clients: a real table's hands name
    /// these. The engine may not reference the rules project (AV-075), so the
    /// names are held here and the end-to-end spec shows them.
    let private starter: CardDefinition list =
        [ for n in 1..6 -> card $"universal-{n}" $"Provisional card {n}" "universal" $"Placeholder effect {n}: replace with Aevor card text." None None None ]
        @ [ for n in 1..4 -> card $"encounter-{n}" $"Provisional encounter {n}" "encounter" $"Placeholder encounter effect {n}." None None None ]

    /// Every card the package defines: what a game master may print (AV-059).
    /// A player prints only the cards they may see.
    let all: CardDefinition list = definitions @ starter

    let private index = all |> List.map (fun d -> d.Id, d) |> Map.ofList

    let tryFind (id: CardDefinitionId) = index.TryFind id

    /// The handout the rehearsal table prepares: only its title is public until
    /// a game master reveals a portion (AV-142).
    let handout: Handout =
        { Id = HandoutId "wardens-letter"
          Title = "The warden's letter"
          Portions =
            [ { Id = "greeting"; Text = "To whoever reads this by lamplight: the gallery is not safe after dusk."; Image = None; Description = None }
              { Id = "demand"; Text = "Bring the brass key to the east stair before the third bell, or the ledger burns."; Image = None; Description = None }
              { Id = "postscript"; Text = "P.S. Do not trust the curator. The ink on his hands is not ink."; Image = None; Description = None } ] }

    let deckOrder = [ "ember-strike"; "second-wind"; "steady-hand"; "cold-reading"; "borrowed-luck"; "second-wind"; "ember-strike" ]

    type Preset =
        { Id: string
          Label: string
          Expression: DiceExpression }

    let presets: Preset list =
        [ { Id = "2d6"
            Label = "2d6"
            Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None } }
          { Id = "d20"
            Label = "1d20"
            Expression = { Groups = [ { Count = 1; Sides = 20 } ]; Modifier = 0; Operation = None } } ]

    let tryPreset (id: string) = presets |> List.tryFind (fun p -> p.Id = id)

    // -- Audience words and marks (AV-092) -----------------------------------
    // Every audience has a name, a shape mark and a border treatment, so the
    // three states stay distinct without colour.

    type AudienceKind =
        | Public
        | Personal
        | GmOnly

    let audienceKind (audience: Audience) =
        match audience with
        | Table -> Public
        | GameMasters
        | ServerOnly -> GmOnly
        | Seats _
        | SeatsAndGameMasters _ -> Personal

    let audienceName (names: SeatId -> string) (viewer: SeatId) (audience: Audience) =
        match audience with
        | Table -> "Public: everyone at the table"
        | GameMasters
        | ServerOnly -> "GM only"
        | Seats seats when seats = Set.singleton viewer -> "Only you"
        | Seats seats -> "Personal: " + (seats |> Set.toList |> List.map names |> String.concat ", ")
        | SeatsAndGameMasters seats when seats = Set.singleton viewer -> "You and the GM"
        | SeatsAndGameMasters seats -> "Personal and GM: " + (seats |> Set.toList |> List.map names |> String.concat ", ")

    let audienceMark =
        function
        | Public -> "●"
        | Personal -> "▲"
        | GmOnly -> "■"

    let audienceCode =
        function
        | Public -> "public"
        | Personal -> "personal"
        | GmOnly -> "gm"

    // -- Card categories (AV-106) ----------------------------------------------
    // A category has its name, a shape mark and a border treatment, so the
    // categories stay apart on a grayscale printout.

    let categoryCode (cardType: string) =
        match cardType.ToLowerInvariant() with
        | "personal" -> "personal"
        | "encounter" -> "encounter"
        | _ -> "universal"

    let categoryMark =
        function
        | "personal" -> "◆"
        | "encounter" -> "★"
        | _ -> "○"
