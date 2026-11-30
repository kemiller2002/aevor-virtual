namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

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
        | ClaimSeat name -> SeatDecisions.claim state envelope.Issuer name
        | CloseAdmission -> SeatDecisions.closeAdmission state envelope.Issuer
        | ReopenAdmission -> SeatDecisions.reopenAdmission state envelope.Issuer
        | RemoveSeat seat -> SeatDecisions.remove state envelope.Issuer seat
        | RecoverSeat seat -> SeatDecisions.recover state envelope.Issuer seat
        | GrantRole(seat, role) -> SeatDecisions.grant state envelope.Issuer seat role
        | RevokeRole(seat, role) -> SeatDecisions.revoke state envelope.Issuer seat role
        | RollDice request -> DiceDecisions.roll context state envelope.Issuer request
        | Reroll(original, request) -> DiceDecisions.reroll context state envelope.Issuer original request
        | RevealRoll(roll, audience) -> DiceDecisions.reveal state envelope.Issuer roll audience
        | other -> notYet other

    let evolve = Evolve.evolve

    let fold = Evolve.fold
