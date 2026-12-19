/// Card copies and what their ids give away (AV-025, AV-061, AV-091). A copy
/// id travels wherever the copy is referred to, including to seats that may
/// not see its face (a card played face down, a reaction waiting on a
/// window), so the id must not say which card it is.
module Aevor.Rules.Tests.DeckCopyTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

let private gm = SeatId "gm"
let private ada = SeatId "ada"
let private personal = Presets.starter.Decks |> List.find (fun d -> d.Id = "personal")

let private drawPile seed (deck: DeckDefinition) =
    Decks.build (RandomSource.deterministic seed) Presets.starter.Settings gm deck (Some ada) |> List.head

let private faces (setup: PileSetup) = setup.Order |> List.map (fun c -> c.Id, c.Definition) |> Map.ofList

/// The card each copy id would be if ids followed the package's deck list.
let private byDeckList (deck: DeckDefinition) =
    deck.Entries
    |> List.collect (fun e -> List.replicate e.Copies e.Card)
    |> List.mapi (fun i card -> CardCopyId $"personal:ada#{i + 1}", card)
    |> Map.ofList

[<Fact>]
let ``a digital copy's id does not say which card it is (AV-061, AV-091)`` () =
    let one, two = faces (drawPile 1UL personal), faces (drawPile 2UL personal)
    // The same ids and the same cards, whatever the shuffle...
    Assert.Equal<CardCopyId list>(one |> Map.keys |> List.ofSeq, two |> Map.keys |> List.ofSeq)
    Assert.Equal<CardDefinitionId list>(one |> Map.values |> Seq.sort |> List.ofSeq, two |> Map.values |> Seq.sort |> List.ofSeq)
    Assert.Equal<CardDefinitionId list>(byDeckList personal |> Map.values |> Seq.sort |> List.ofSeq, one |> Map.values |> Seq.sort |> List.ofSeq)
    // ...but which card an id names is not fixed by the package.
    Assert.NotEqual<Map<CardCopyId, CardDefinitionId>>(one, two)
    Assert.NotEqual<Map<CardCopyId, CardDefinitionId>>(byDeckList personal, one)

[<Fact>]
let ``a physical pile keeps deck-list ids, which its operator reads off the cards (AV-134)`` () =
    let physical = { personal with Custody = PhysicalCustody }
    Assert.Equal<Map<CardCopyId, CardDefinitionId>>(byDeckList physical, faces (drawPile 1UL physical))

[<Fact>]
let ``the cards come off a digital pile in the order the shuffle gave them (AV-026)`` () =
    // The order of the faces for a seed is the shuffle of the deck list.
    let cards = personal.Entries |> List.collect (fun e -> List.replicate e.Copies e.Card)
    let expected = RandomSource.shuffle (RandomSource.deterministic 7UL) cards
    Assert.Equal<CardDefinitionId list>(expected, (drawPile 7UL personal).Order |> List.map _.Definition)
