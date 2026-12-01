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
    let build (random: RandomSource) (settings: PackageSettings) (operator: SeatId) (deck: DeckDefinition) (seat: SeatId option) : PileSetup list =
        let pile = pileFor deck seat

        let copies =
            deck.Entries
            |> List.collect (fun entry -> List.replicate entry.Copies entry.Card)
            |> List.mapi (fun i card ->
                { Id = CardCopyId $"{pile |> fun (PileId p) -> p}#{i + 1}"
                  Definition = card })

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
            // A physical pile is shuffled at the table; its order is unknown
            // to the server and is marked so (AV-135).
            Order =
              (match deck.Custody with
               | DigitalCustody -> RandomSource.shuffle random copies
               | PhysicalCustody -> copies) }
          { Pile =
              { Id = discardOf pile
                Kind = DiscardPile
                Custody = Digital
                FaceAudience = if settings.PublicDiscardFaces then Table else GameMasters }
            Order = [] } ]
