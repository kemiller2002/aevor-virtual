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

/// The pure decide/evolve pair the session host runs (docs/architecture/
/// command-event-model.md). The foundation implements the room and seat
/// lifecycle and dice; EQ-086 implements the rest and keeps the signatures.
[<RequireQualifiedAccess>]
module Decider =
    let private notYet (command: RoomCommand) =
        Error
            { Code = "AEVOR.NOT_IMPLEMENTED"
              Explanation = $"{command} is not implemented yet." }

    let private viewer (state: TableState) (seat: SeatId) =
        state.Seats
        |> Map.tryFind seat
        |> Option.filter (fun s -> s.State <> Removed)
        |> Option.map (fun s -> { Seat = s.Id; Roles = s.Roles })

    let private requireGameMaster (state: TableState) (seat: SeatId) =
        match viewer state seat with
        | Some v when Role.isGameMaster v.Roles -> Ok v
        | _ ->
            Error
                { Code = RejectionCode.notAuthorized
                  Explanation = "Only a game master can do that." }

    let private room (state: TableState) (issuer: SeatId) (command: RoomLifecycle.Command) (event: RoomEvent) =
        requireGameMaster state issuer
        |> Result.bind (fun _ -> RoomLifecycle.transition state.State command)
        |> Result.map (fun _ -> [ { Audience = Table; Event = event } ])

    let decide (context: DecisionContext) (state: TableState) (envelope: CommandEnvelope) : Result<Decided list, Refusal> =
        match envelope.Command with
        | CreateRoom(name, rules) when state.Room.IsNone ->
            Ok [ { Audience = Table; Event = RoomCreated(name, rules, envelope.Issuer) } ]
        | CreateRoom _ -> Error(Refusal.illegal "Creating a room" "it already exists")
        | StartSession -> room state envelope.Issuer RoomLifecycle.Start SessionStarted
        | PauseSession -> room state envelope.Issuer RoomLifecycle.Pause (SessionPaused context.Now)
        | ResumeSession -> room state envelope.Issuer RoomLifecycle.Resume SessionResumed
        | EndSession -> room state envelope.Issuer RoomLifecycle.End SessionEnded
        | RequestBreak ->
            // Requester identity stays out of shared views (AV-136): the
            // event names no seat and its envelope issuer is projected away.
            RoomLifecycle.transition state.State RoomLifecycle.Break
            |> Result.map (fun _ -> [ { Audience = Table; Event = BreakRequested } ])
        | ClaimSeat name when not state.AdmissionOpen ->
            Error
                { Code = RejectionCode.notAuthorized
                  Explanation = $"Admission is closed; {name} cannot take a seat." }
        | ClaimSeat name ->
            SeatLifecycle.transition SeatLifecycle.create SeatLifecycle.Claim
            |> Result.map (fun _ -> [ { Audience = Table; Event = SeatClaimed(envelope.Issuer, name) } ])
        | RollDice request ->
            match state.State with
            | Paused ->
                Error
                    { Code = RejectionCode.roomPaused
                      Explanation = "The session is paused." }
            | _ ->
                DiceRules.roll context.DiceLimits context.Random envelope.Issuer (RollId(context.NewId ())) request
                |> Result.mapError (fun problem ->
                    { Code = RejectionCode.invalidInput
                      Explanation = problem })
                |> Result.map (fun result ->
                    [ { Audience = request.Audience
                        Event = DiceRolled result } ])
        | other -> notYet other

    let private seatEvent (state: TableState) (seat: SeatId) (update: Seat -> Seat) =
        { state with
            Seats = state.Seats |> Map.change seat (Option.map update) }

    let evolve (state: TableState) (envelope: EventEnvelope) : TableState =
        let state = { state with Sequence = envelope.Sequence }

        match envelope.Event with
        | RoomCreated(name, rules, creator) ->
            { state with
                Room = Some envelope.Room
                Name = name
                Rules = Some rules
                Seats =
                    state.Seats.Add(
                        creator,
                        { Id = creator
                          DisplayName = "Game master"
                          Roles = set [ GameMaster ]
                          State = Occupied
                          CredentialGeneration = 1 }
                    ) }
        | SessionStarted
        | SessionResumed -> { state with State = Active }
        | SessionPaused _
        | BreakRequested -> { state with State = Paused }
        | SessionEnded -> { state with State = Ended }
        | AdmissionClosed -> { state with AdmissionOpen = false }
        | AdmissionReopened -> { state with AdmissionOpen = true }
        | SeatClaimed(seat, name) ->
            { state with
                Seats =
                    state.Seats.Add(
                        seat,
                        { Id = seat
                          DisplayName = name
                          Roles = set [ Player ]
                          State = Occupied
                          CredentialGeneration = 1 }
                    ) }
        | SeatRemoved seat -> seatEvent state seat (fun s -> { s with State = Removed })
        | SeatRecovered(seat, generation) ->
            seatEvent state seat (fun s ->
                { s with
                    State = Occupied
                    CredentialGeneration = generation })
        | RoleGranted(seat, role) -> seatEvent state seat (fun s -> { s with Roles = s.Roles.Add role })
        | RoleRevoked(seat, role) -> seatEvent state seat (fun s -> { s with Roles = s.Roles.Remove role })
        | DiceRolled result ->
            { state with
                Rolls = state.Rolls.Add(result.Roll, result) }
        | CardMoved(copy, _, toZone) ->
            { state with
                Cards = state.Cards.Add(copy.Id, (copy, toZone)) }
        | _ -> state

    let fold (events: EventEnvelope list) : TableState = List.fold evolve TableState.empty events
