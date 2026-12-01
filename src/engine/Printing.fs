namespace Aevor.Engine

open Aevor.Contracts
open Aevor.Engine.View

/// The printable view of the table (AV-059, AV-106, AV-156): a rules
/// reference and the cards and handouts this viewer may see. It is derived
/// from the viewer's own facts, so what the viewer was never sent can never be
/// printed: other seats' hands, an encounter card not yet revealed and handout
/// portions not shown to this viewer are absent from the model, not hidden by
/// styling. The page lays it out with Folio; this module decides only what is
/// in it.
[<RequireQualifiedAccess>]
module Printing =
    let private text name value = name, Value(Text value)
    let private flag name value = name, Value(Flag value)

    /// One printable card.
    type PrintCard =
        { Key: string
          Source: string
          Definition: CardDefinition }

    let private cardRow (c: PrintCard) =
        let d = c.Definition
        let code = Catalogue.categoryCode d.CardType

        [ "key", Text c.Key
          "name", Text d.Name
          "type", Text d.CardType
          "category", Text $"Category: {d.CardType}"
          "categoryCode", Text code
          "categoryMark", Text(Catalogue.categoryMark code)
          "source", Text c.Source
          "effect", Text d.Effect
          "timing", Text(d.Timing |> Option.map (fun t -> $"Timing: {t}") |> Option.defaultValue "")
          "hasTiming", Flag d.Timing.IsSome
          "cost", Text(d.Cost |> Option.map (fun t -> $"Cost: {t}") |> Option.defaultValue "")
          "hasCost", Flag d.Cost.IsSome
          "flavor", Text(d.Flavor |> Option.defaultValue "")
          "hasFlavor", Flag d.Flavor.IsSome ]

    /// The cards this viewer may print: a player their own hand, their cards in
    /// play and an encounter card the game master has revealed; a game master
    /// the package's whole card list.
    let cards (model: Model) : PrintCard list =
        let facts = model.Facts
        let gm = model.Seat |> Option.exists (Facts.isGameMaster facts)

        let of' source (copies: CardCopy list) =
            copies
            |> List.choose (fun copy ->
                Package.card model copy.Definition
                |> Option.map (fun d ->
                    let (CardCopyId key) = copy.Id
                    { Key = $"{source}/{key}"; Source = source; Definition = d }))

        if gm then
            Package.cards model |> List.map (fun d -> let (CardDefinitionId id) = d.Id in { Key = $"package/{id}"; Source = "From the package"; Definition = d })
        else
            of' "In your hand" facts.Hand
            @ of' "In play" facts.InPlay
            @ (facts.Encounter |> Option.bind _.Card |> Option.map List.singleton |> Option.defaultValue [] |> of' "Revealed encounter card")

    /// Handout portions this viewer may read (a game master also holds the
    /// prepared ones).
    let private portions (model: Model) =
        let facts = model.Facts
        let gm = model.Seat |> Option.exists (Facts.isGameMaster facts)
        let me = model.Seat |> Option.defaultValue (SeatId "")

        facts.Handouts
        |> List.collect (fun h ->
            let (HandoutId hid) = h.Id

            let shown =
                h.Shown
                |> List.map (fun (p, audience) ->
                    [ "key", Text $"{hid}/{p.Id}"
                      "title", Text h.Title
                      "text", Text p.Text
                      "state", Text(Catalogue.audienceName (Facts.seatName facts) me audience) ])

            let shownIds = h.Shown |> List.map (fun (p, _) -> p.Id) |> Set.ofList

            let prepared =
                if gm then
                    h.Prepared
                    |> List.filter (fun p -> not (shownIds.Contains p.Id))
                    |> List.map (fun p -> [ "key", Text $"{hid}/{p.Id}"; "title", Text h.Title; "text", Text p.Text; "state", Text "Prepared, not yet shown to the table" ])
                else
                    []

            shown @ prepared)

    let private rules : (string * string) list =
        [ yield!
              Catalogue.presets
              |> List.map (fun p -> $"Dice: {p.Label}", $"Roll {p.Label}. The faces, the modifier and the total are always shown separately.")
          yield "Public", $"{Catalogue.audienceMark Catalogue.Public} Everyone at the table sees it."
          yield "Personal", $"{Catalogue.audienceMark Catalogue.Personal} Only the named seats, and the game master where the rules say so, see it."
          yield "GM only", $"{Catalogue.audienceMark Catalogue.GmOnly} Only the game master sees it; players see that something happened, not what."
          yield "Reaction window", "After a roll the game master may open a window. Every seat may play a card, spend Resolve or pass. The game master closes the window and marks it resolved."
          yield "Resolve", "A shared resource. Spending it is a reaction, and the table sees the balance change."
          yield "Card categories", "◆ Personal: a card in one player's hand. ★ Encounter: a card the game master reveals. ○ Other cards of the package." ]

    let view (model: Model) : ViewState =
        let facts = model.Facts
        let cards = cards model
        let portions = portions model
        let gm = model.Seat |> Option.exists (Facts.isGameMaster facts)
        let role = if gm then "game master" else "player"
        let room = (model.Sync.Cursor.Room |> fun (RoomId r) -> r)

        [ text "printTitle" (facts.RoomName |> Option.defaultValue "Table")
          text "printFor" (model.Seat |> Option.map (fun s -> $"Printed for {Facts.seatName facts s}, {role}.") |> Option.defaultValue "")
          text "printScope" (if gm then "As game master you may print the package's whole card list." else "This printout holds only what you may see: your own cards, an encounter card once it is revealed, and handout portions shown to you.")
          text "printPackage" (match Package.label model with | "" -> "Cards: the rules package this table uses." | label -> label)
          text "tableLink" $"#/room/{room}"
          text "printLink" $"#/room/{room}/print"
          flag "hasPrintCards" (not cards.IsEmpty)
          flag "noPrintCards" cards.IsEmpty
          flag "hasPrintHandouts" (not portions.IsEmpty)
          "printRules", Items(rules |> List.mapi (fun i (term, body) -> [ "key", Text(string i); "term", Text term; "text", Text body ]))
          "printCards", Items(cards |> List.map cardRow)
          "printHandouts", Items portions ]
