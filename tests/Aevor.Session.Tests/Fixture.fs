module Aevor.Session.Tests.Fixture

open System
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Session

let room = RoomId "room-1"
let gm = SeatId "gm"
let ada = SeatId "ada"
let bo = SeatId "bo"
let rules = { Package = PackageId "aevor-core"; Revision = 1 }
let now = DateTimeOffset(2026, 11, 30, 20, 0, 0, TimeSpan.Zero)

type Harness =
    { Store: EventStore
      Deps: Pipeline.Dependencies
      Notified: Collections.Concurrent.ConcurrentQueue<Sequence> }

let harness (validGeneration: int) =
    let store = InMemoryEventStore.create (fun () -> now)
    let notified = Collections.Concurrent.ConcurrentQueue<Sequence>()
    let ids = ref 0

    { Store = store
      Notified = notified
      Deps =
        { Store = store
          Credentials = fun _ _ generation -> async { return generation = validGeneration }
          Notify = fun _ sequence -> async { notified.Enqueue sequence }
          Context =
            fun () ->
                { Now = now
                  Random = RandomSource.deterministic 11UL
                  NewId =
                    fun () ->
                        ids.Value <- ids.Value + 1
                        $"id-{ids.Value}"
                  DiceLimits = DiceRules.defaultLimits }
          MaxConflictRetries = 2 } }

let envelope issuer command =
    { CommandId = CommandId(Guid.NewGuid())
      Room = room
      Issuer = issuer
      CredentialGeneration = 1
      BasedOn = Sequence.zero
      Command = command }

let submit (h: Harness) (e: CommandEnvelope) = Pipeline.handle h.Deps e |> Async.RunSynchronously

let roll audience =
    RollDice
        { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 1; Operation = None }
          Audience = audience
          ManualFaces = None }

/// A started room with a GM and two players.
let started () =
    let h = harness 1

    for e in
        [ envelope gm (CreateRoom("Night one", rules))
          envelope ada (ClaimSeat "Ada")
          envelope bo (ClaimSeat "Bo")
          envelope gm StartSession ] do
        match submit h e with
        | Accepted _ -> ()
        | Rejected r -> failwith r.Code

    h

let events (h: Harness) =
    h.Store.ReadAfter room Sequence.zero |> Async.RunSynchronously

let viewer seat roles = { Seat = seat; Roles = set roles }
