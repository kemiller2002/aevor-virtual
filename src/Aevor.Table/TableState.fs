namespace Aevor.Table

open Aevor.Contracts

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
      /// Draw-pile order, top first. ServerOnly (AV-026).
      PileOrder: Map<PileId, CardCopyId list>
      Rolls: Map<RollId, DiceResult>
      ReactionWindows: Map<ReactionWindowId, ReactionLifecycle.WindowState>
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
          PileOrder = Map.empty
          Rolls = Map.empty
          ReactionWindows = Map.empty
          Sequence = Sequence.zero }
