namespace Aevor.Rules

open Aevor.Contracts

/// Turns the package's deck definitions into piles of distinct card copies
/// (AV-025, AV-026). Pure apart from the injected source used to shuffle.
[<RequireQualifiedAccess>]
module Decks =
    let discardOf (PileId pile) = PileId $"{pile}/discard"

    /// A personal deck definition is a template: one pile per seat.
    let pileFor (deck: DeckDefinition) (seat: SeatId option) =
        match deck.Kind, seat with
        | PersonalDeck _, Some(SeatId s) -> PileId $"{deck.Id}:{s}"
        | _ -> PileId deck.Id

    let isPersonal (deck: DeckDefinition) =
        match deck.Kind with
        | PersonalDeck _ -> true
        | _ -> false

    /// The draw pile and its discard pile, shuffled once at preparation. Each
    /// copy is distinct from its definition, with an id derived from the pile.
    ///
    /// A copy's id travels wherever the copy is referred to, including to
    /// seats that may not see its face (a card played face down, a reaction
    /// waiting on a window). For a digital pile the number in the id is
    /// therefore drawn from the source too, independently of the pile's order:
    /// it says neither which card the copy is nor where it lies (AV-061,
    /// AV-091). A physical pile keeps deck-list numbers, which its operator
    /// reads off the cards on the table (AV-134).
    let build (random: RandomSource) (settings: PackageSettings) (operator: SeatId) (deck: DeckDefinition) (seat: SeatId option) : PileSetup list =
        let pile = pileFor deck seat
        let (PileId prefix) = pile

        let cards = deck.Entries |> List.collect (fun entry -> List.replicate entry.Copies entry.Card)

        let numbered (numbers: int list) =
            List.map2 (fun number card -> { Id = CardCopyId $"{prefix}#{number}"; Definition = card }) numbers cards

        let deckList = [ 1 .. cards.Length ]

        // The order is sampled first, as it always was, so a seed gives the
        // same faces in the same order; the numbers are sampled after it.
        let order =
            match deck.Custody with
            | DigitalCustody ->
                let positions = RandomSource.shuffle random [ 0 .. cards.Length - 1 ]
                let copies = numbered (RandomSource.shuffle random deckList) |> Array.ofList
                positions |> List.map (fun position -> copies[position])
            // A physical pile is shuffled at the table; its order is unknown
            // to the server and is marked so (AV-135).
            | PhysicalCustody -> numbered deckList

        let kind =
            match deck.Kind, seat with
            | PersonalDeck _, Some s -> PersonalDeck s
            | other, _ -> other

        [ { Pile =
              { Id = pile
                Kind = kind
                Custody =
                  (match deck.Custody with
                   | DigitalCustody -> Digital
                   | PhysicalCustody -> Physical operator)
                FaceAudience = ServerOnly }
            Order = order }
          { Pile =
              { Id = discardOf pile
                Kind = DiscardPile
                Custody = Digital
                FaceAudience = if settings.PublicDiscardFaces then Table else GameMasters }
            Order = [] } ]
