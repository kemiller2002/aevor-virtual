namespace Aevor.Table

open Aevor.Contracts

/// A character or other entity with package-defined resources (AV-034). A
/// resource absent from `Resources` holds its package's starting value.
type Character =
    { Id: EntityId
      Name: string
      Owner: SeatId option
      Resources: Map<string, int> }

type Encounter =
    { Id: EncounterId
      Name: string
      /// The current exchange, if any has begun (AV-036).
      Exchange: ExchangeId option
      Exchanges: int
      /// The revealed encounter card; stays until replaced (AV-029).
      Card: CardCopy option
      /// `Some outcome` once the encounter has ended.
      Outcome: string option }

/// One reaction window and what was submitted into it (AV-131..AV-133). Every
/// intention is preserved, in the order it was recorded.
type ReactionWindow =
    { Id: ReactionWindowId
      Subject: RollId
      Status: ReactionLifecycle.WindowState
      Intentions: (SeatId * ReactionIntent) list
      /// The ruling that closed or reopened the window last, if any.
      Ruling: RulingId option }

/// The authoritative state of one room, rebuilt by folding its events
/// (checkpoint + subsequent events reconstruct the same state, AV-121).
/// Server-side only: it holds hidden information (deck order, private hands)
/// and is never sent to a client; clients receive projections.
type TableState =
    { Room: RoomId option
      Name: string
      State: RoomState
      Rules: PackageRevision option
      AdmissionOpen: bool
      Seats: Map<SeatId, Seat>
      Cards: Map<CardCopyId, CardCopy * Zone>
      /// The piles that exist, including per-seat personal piles and each
      /// pile's discard pile.
      Piles: Map<PileId, Pile>
      /// Order of every pile, top first. ServerOnly (AV-026).
      PileOrder: Map<PileId, CardCopyId list>
      /// The draw pile each copy came from; discards return to its discard
      /// pile (AV-027).
      Homes: Map<CardCopyId, PileId>
      /// Award ids already recorded; a repeated award is refused (AV-115).
      Awards: Set<string>
      Rolls: Map<RollId, DiceResult>
      RollOwners: Map<RollId, SeatId>
      RollAudiences: Map<RollId, Audience>
      Characters: Map<EntityId, Character>
      Encounters: Map<EncounterId, Encounter>
      /// The encounter that has not ended, if any.
      ActiveEncounter: EncounterId option
      Rulings: Map<RulingId, string>
      /// The audience each event was first delivered to, so a correction can
      /// say whether a secret was already disclosed (AV-050).
      EventAudiences: Map<EventId, Audience>
      ReactionWindows: Map<ReactionWindowId, ReactionWindow>
      Sequence: Sequence }

[<RequireQualifiedAccess>]
module TableState =
    let empty =
        { Room = None
          Name = ""
          State = Open
          Rules = None
          AdmissionOpen = true
          Seats = Map.empty
          Cards = Map.empty
          Piles = Map.empty
          PileOrder = Map.empty
          Homes = Map.empty
          Awards = Set.empty
          Rolls = Map.empty
          RollOwners = Map.empty
          RollAudiences = Map.empty
          Characters = Map.empty
          Encounters = Map.empty
          ActiveEncounter = None
          Rulings = Map.empty
          EventAudiences = Map.empty
          ReactionWindows = Map.empty
          Sequence = Sequence.zero }

    /// Convention: each draw pile's discards go to its own discard pile.
    let discardOf (PileId pile) = PileId $"{pile}/discard"

    let order (pile: PileId) (state: TableState) =
        state.PileOrder |> Map.tryFind pile |> Option.defaultValue []

    /// The copies in a seat's hand, in no particular order.
    let hand (seat: SeatId) (state: TableState) =
        state.Cards
        |> Map.toList
        |> List.filter (fun (_, (_, zone)) -> zone = InHand seat)
        |> List.map fst

    /// The balance of a resource, falling back to the package's starting value.
    let balance (package: RulesPackage) (character: Character) (resource: string) =
        character.Resources
        |> Map.tryFind resource
        |> Option.orElse (package.Resources |> List.tryFind (fun r -> r.Id = resource) |> Option.map _.Starting)
        |> Option.defaultValue 0
