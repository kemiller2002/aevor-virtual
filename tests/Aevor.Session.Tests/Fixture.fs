module Aevor.Session.Tests.Fixture

open System
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Session
open Aevor.Tests

let room = RoomId "room-1"
let gm = SeatId "gm"
let ada = SeatId "ada"
let bo = SeatId "bo"
let rules = TestRules.revision
let now = DateTimeOffset(2026, 11, 30, 20, 0, 0, TimeSpan.Zero)
let aegis = Faults.configure [ Aegis.Sinks.noOp ]

type Harness =
    { Store: EventStore
      Access: AccessStore
      Checkpoints: CheckpointStore
      Deps: Pipeline.Dependencies
      Notified: Collections.Concurrent.ConcurrentQueue<Sequence> }

let context () =
    let ids = ref 0

    fun () ->
        { Now = now
          Random = RandomSource.deterministic 11UL
          NewId =
            fun () ->
                ids.Value <- ids.Value + 1
                $"id-{ids.Value}"
          DiceLimits = DiceRules.defaultLimits }

let harnessWith (store: EventStore) (checkpoints: CheckpointStore) =
    let access = InMemoryAccessStore.create ()
    let notified = Collections.Concurrent.ConcurrentQueue<Sequence>()
    let ctx = context ()

    { Store = store
      Access = access
      Checkpoints = checkpoints
      Notified = notified
      Deps =
        { Store = store
          Checkpoints = checkpoints
          Credentials = Access.check access
          Notify = fun _ sequence -> async { notified.Enqueue sequence }
          Context = ctx
          Decide = TestRules.decide
          Gate = RoomGate()
          Aegis = aegis
          MaxConflictRetries = 2
          CheckpointEvery = 4L } }

let harness () =
    harnessWith (InMemoryEventStore.create (fun () -> now)) (Checkpoints.inMemory ())

let envelope issuer command =
    { CommandId = CommandId(Guid.NewGuid())
      Room = room
      Issuer = issuer
      CredentialGeneration = 1
      BasedOn = Sequence.zero
      Command = command }

let private ok (result: Result<'T, Aegis.Fault>) =
    match result with
    | Ok value -> value
    | Error fault -> failwith (Faults.code fault)

let submit (h: Harness) (e: CommandEnvelope) = Pipeline.handle h.Deps e |> Async.RunSynchronously |> ok

let admit (h: Harness) (e: CommandEnvelope) =
    let handled = Pipeline.admit h.Deps e |> Async.RunSynchronously |> ok

    match handled.Outcome with
    | Accepted _ -> Access.issue h.Access e.Room e.Issuer 1 |> Async.RunSynchronously |> ignore
    | Rejected _ -> ()

    handled.Outcome

let roll audience =
    RollDice
        { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 1; Operation = None }
          Audience = audience
          ManualFaces = None; Preset = None }

let private expectAccepted outcome =
    match outcome with
    | Accepted _ -> ()
    | Rejected r -> failwith r.Code

/// Sets up a started room with a GM and two players.
let start (h: Harness) =
    for e in
        [ envelope gm (CreateRoom("Night one", rules, None))
          envelope ada (ClaimSeat "Ada")
          envelope bo (ClaimSeat "Bo") ] do
        admit h e |> expectAccepted

    submit h (envelope gm StartSession) |> expectAccepted
    h

let started () = start (harness ())

let events (h: Harness) =
    h.Store.ReadAfter room Sequence.zero |> Async.RunSynchronously

/// A character owned by the seat, added by that seat; returns its id.
let character (h: Harness) (seat: SeatId) =
    match submit h (envelope seat (AddCharacter("Hero", Some seat))) with
    | Accepted ack ->
        events h
        |> List.pick (fun e ->
            match e.Event with
            | CharacterAdded(id, _, Some owner) when owner = seat && e.Sequence = ack.Last -> Some id
            | _ -> None)
    | Rejected r -> failwith r.Code

let viewer seat roles = { Seat = seat; Roles = set roles }

let access seat generation =
    { Room = room
      Seat = seat
      Generation = generation }
