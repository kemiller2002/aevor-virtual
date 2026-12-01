namespace Aevor.Table

open Aevor.Contracts

/// The Ordo state model (AV-153), executable. Each lifecycle is a total
/// function from (state, command) to the next state or a refusal.
/// `.echelon/state-model.json` lists the legal transitions and refusal codes;
/// tests/Aevor.Table.Tests/StateModelTests.fs sweeps every state against every
/// command and holds these functions to the model, so a new case fails until
/// both are updated together.

/// Room lifecycle: Open -> Active <-> Paused -> Ended (AV-006, AV-120,
/// AV-123, AV-136).
[<RequireQualifiedAccess>]
module RoomLifecycle =
    type Command =
        | Start
        | Pause
        | Break
        | Resume
        | End
        | Reopen

    let create: RoomState = Open

    let transition (state: RoomState) (command: Command) : Result<RoomState, Refusal> =
        match state, command with
        | Open, Start -> Ok Active
        | Active, Pause -> Ok Paused
        | Active, Break -> Ok Paused
        | Paused, Resume -> Ok Active
        | (Open | Active | Paused), End -> Ok Ended
        | Ended, Reopen -> Ok Paused
        | Paused, (Pause | Break) ->
            Error
                { Code = RejectionCode.roomPaused
                  Explanation = "The session is already paused." }
        | s, c -> Error(Refusal.illegal $"{c}" $"the room is {s}")

/// Seat lifecycle (AV-002..AV-005, AV-048, AV-127).
[<RequireQualifiedAccess>]
module SeatLifecycle =
    type Command =
        | Claim
        | Disconnect
        | Reconnect
        | Recover
        | Remove

    let create: SeatState = Invited

    let transition (state: SeatState) (command: Command) : Result<SeatState, Refusal> =
        match state, command with
        | Invited, Claim -> Ok Occupied
        | Occupied, Disconnect -> Ok Disconnected
        | Disconnected, Reconnect -> Ok Occupied
        | (Occupied | Disconnected), Recover -> Ok Occupied
        | (Invited | Occupied | Disconnected), Remove -> Ok Removed
        | s, c -> Error(Refusal.illegal $"{c}" $"the seat is {s}")

    /// A room never loses its last game master by accident (AV-007).
    let guardLastGameMaster (seats: Seat list) (target: SeatId) : Result<unit, Refusal> =
        let masters =
            seats
            |> List.filter (fun s -> s.State <> Removed && s.Roles.Contains GameMaster)
            |> List.map _.Id

        if masters = [ target ] then
            Error
                { Code = RejectionCode.lastGameMaster
                  Explanation = "This is the room's last game master. Grant the role to another seat first." }
        else
            Ok()

/// Card-copy lifecycle: the zone a copy occupies (AV-025..AV-033, AV-116).
[<RequireQualifiedAccess>]
module CardLifecycle =
    type Command =
        | Draw of recipient: SeatId
        | Play
        | Discard of pile: PileId
        | Reveal
        | Offer of offer: OfferId
        | Keep of recipient: SeatId
        | Return of pile: PileId
        | Remove
        | Retrieve of recipient: SeatId
        | Recycle of pile: PileId

    let transition (zone: Zone) (command: Command) : Result<Zone, Refusal> =
        match zone, command with
        | InPile _, Draw seat -> Ok(InHand seat)
        | InHand _, Play -> Ok InPlay
        | (InHand _ | InPlay), Discard pile -> Ok(InPile pile)
        | InPile _, Reveal -> Ok InPlay
        | InPile _, Offer offer -> Ok(Offered offer)
        | Offered _, Keep seat -> Ok(InHand seat)
        | Offered _, Return pile -> Ok(InPile pile)
        | (InHand _ | InPlay), Remove -> Ok RemovedFromPlay
        | RemovedFromPlay, Retrieve seat -> Ok(InHand seat)
        | InPile _, Recycle pile -> Ok(InPile pile)
        | z, c ->
            Error
                { Code = RejectionCode.wrongSourceZone
                  Explanation = $"A card that is {z} cannot be moved by {c}." }

    /// Ownership: only the holder (or a game master) moves a card out of a
    /// hand, and only the offer's recipient keeps from it (AV-027).
    let authorize (actor: Viewer) (zone: Zone) (command: Command) : Result<unit, Refusal> =
        let wrongOwner =
            Error
                { Code = RejectionCode.wrongOwner
                  Explanation = "That card is in another participant's hand." }

        match zone, command with
        | InHand holder, (Play | Discard _ | Remove) when holder <> actor.Seat && not (Role.isGameMaster actor.Roles) ->
            wrongOwner
        | Offered _, Keep recipient when recipient <> actor.Seat -> wrongOwner
        | _ -> Ok()

/// Reaction window lifecycle (AV-131..AV-133).
[<RequireQualifiedAccess>]
module ReactionLifecycle =
    type WindowState =
        | Open
        | Closed
        | Resolved

    type Command =
        | Submit
        | Close
        | Reopen
        | Resolve

    let create: WindowState = Open

    let transition (state: WindowState) (command: Command) : Result<WindowState, Refusal> =
        match state, command with
        | Open, Submit -> Ok Open
        | Open, Close -> Ok Closed
        | Closed, Reopen -> Ok Open
        | Closed, Resolve -> Ok Resolved
        | (Closed | Resolved), Submit ->
            Error
                { Code = RejectionCode.windowClosed
                  Explanation = "The reaction window has closed. The current decision is shown; you can request a review." }
        | s, c -> Error(Refusal.illegal $"{c}" $"the reaction window is {s}")
