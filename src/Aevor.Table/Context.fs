namespace Aevor.Table

open System
open Aevor.Contracts
open Aevor.Rules

/// What decide needs from outside, all injected so the function stays pure and
/// deterministic under test (AV-077).
type DecisionContext =
    { Now: DateTimeOffset
      Random: RandomSource
      NewId: unit -> string
      DiceLimits: DiceRules.Limits }

/// An event the rules produced, with the audience that may see it.
type Decided = { Audience: Audience; Event: RoomEvent }

/// Shared checks of the decision modules.
[<RequireQualifiedAccess>]
module Guards =
    let refuse code explanation : Refusal =
        { Code = code
          Explanation = explanation }

    let invalid explanation = refuse RejectionCode.invalidInput explanation

    let viewer (state: TableState) (seat: SeatId) =
        state.Seats
        |> Map.tryFind seat
        |> Option.filter (fun s -> s.State <> Removed)
        |> Option.map (fun s -> { Seat = s.Id; Roles = s.Roles })

    let requireSeat (state: TableState) (seat: SeatId) : Result<Viewer, Refusal> =
        viewer state seat
        |> Option.map Ok
        |> Option.defaultValue (Error(refuse RejectionCode.notAuthorized "That seat is not at this table."))

    let requireGameMaster (state: TableState) (seat: SeatId) : Result<Viewer, Refusal> =
        match viewer state seat with
        | Some v when Role.isGameMaster v.Roles -> Ok v
        | _ -> Error(refuse RejectionCode.notAuthorized "Only a game master can do that.")

    let isGameMaster (state: TableState) (seat: SeatId) =
        viewer state seat |> Option.exists (fun v -> Role.isGameMaster v.Roles)

    /// Play is refused while the room is paused (AV-123) or over.
    let notPaused (state: TableState) : Result<unit, Refusal> =
        match state.State with
        | Paused -> Error(refuse RejectionCode.roomPaused "The session is paused.")
        | Ended -> Error(Refusal.illegal "Playing" "the session has ended")
        | _ -> Ok()

    /// Cards, encounters and reactions need a session that has started.
    let requireActive (state: TableState) : Result<unit, Refusal> =
        match state.State with
        | Active -> Ok()
        | Open -> Error(Refusal.illegal "Playing" "the session has not started")
        | _ -> notPaused state

    /// The package pinned to the room (AV-008).
    let package (catalog: PackageRevision -> RulesPackage option) (state: TableState) : Result<RulesPackage, Refusal> =
        state.Rules
        |> Option.bind catalog
        |> Option.map Ok
        |> Option.defaultValue (Error(invalid "This room's rules package is not available."))

    let decided audience event : Decided = { Audience = audience; Event = event }
