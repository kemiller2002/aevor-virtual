/// Drives the decider the way the session host does, in memory: decide against
/// the folded state, then append the decided events with sequences.
module Aevor.Table.Tests.Harness

open System
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table

let room = RoomId "room-1"
let gm = SeatId "gm"
let ada = SeatId "ada"
let ben = SeatId "ben"
let cy = SeatId "cy"
let at = DateTimeOffset(2026, 11, 30, 20, 0, 0, TimeSpan.Zero)

let private context (events: EventEnvelope list) =
    let counter = ref 0

    { Now = at
      Random = RandomSource.deterministic (uint64 events.Length + 11UL)
      NewId =
        fun () ->
            counter.Value <- counter.Value + 1
            $"id-{events.Length}-{counter.Value}"
      DiceLimits = DiceRules.defaultLimits }

let envelope issuer command =
    { CommandId = CommandId(Guid.NewGuid())
      Room = room
      Issuer = issuer
      CredentialGeneration = 1
      BasedOn = Sequence.zero
      Command = command }

let append (events: EventEnvelope list) (issuer: SeatId) (cause: CommandId) (decided: Decided list) =
    let start = Sequence.value (Decider.fold events).Sequence

    events
    @ (decided
       |> List.mapi (fun i d ->
           { Room = room
             Sequence = Sequence(start + int64 i + 1L)
             EventId = EventId(Guid.NewGuid())
             CausedBy = cause
             Issuer = issuer
             RecordedAt = at
             Audience = d.Audience
             Event = d.Event }))

/// The full event list after the command, or its refusal.
let run (events: EventEnvelope list) (issuer: SeatId) (command: RoomCommand) : Result<EventEnvelope list, Refusal> =
    let state = Decider.fold events
    let env = envelope issuer command

    Decider.decide (context events) state env
    |> Result.map (append events issuer env.CommandId)

let ok =
    function
    | Ok v -> v
    | Error(r: Refusal) -> failwith $"{r.Code}: {r.Explanation}"

let refusalCode =
    function
    | Error(r: Refusal) -> r.Code
    | Ok _ -> failwith "accepted"

let step events issuer command = run events issuer command |> ok

/// A started room on the starter preset with the given seats claimed.
let started (seats: SeatId list) =
    let created = step [] gm (CreateRoom("Night one", Presets.starterRevision))

    seats
    |> List.fold (fun events seat -> step events seat (ClaimSeat $"{seat}")) created
    |> fun events -> step events gm StartSession

let state events = Decider.fold events

/// The events a command added.
let added (before: EventEnvelope list) (after: EventEnvelope list) = after |> List.skip before.Length

let roll audience =
    RollDice
        { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 1; Operation = None }
          Audience = audience
          ManualFaces = None }
