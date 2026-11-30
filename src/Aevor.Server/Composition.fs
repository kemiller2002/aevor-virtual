namespace Aevor.Server

open System
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Session

/// Input bounds (AV-062).
type Limits =
    { DisplayName: int
      RoomName: int
      SeatsPerRoom: int
      RequestBytes: int64
      PageSize: int }

/// Everything the HTTP layer needs, composed once at startup.
type SessionHost =
    { Pipeline: Pipeline.Dependencies
      Access: AccessStore
      Limits: Limits
      NewId: unit -> string }

[<RequireQualifiedAccess>]
module Composition =
    let limits =
        { DisplayName = 40
          RoomName = 120
          SeatsPerRoom = 16
          RequestBytes = 64L * 1024L
          PageSize = 200 }

    let newId () = Guid.NewGuid().ToString "N"

    /// Production decisions: the table domain, server time, ids and
    /// cryptographic randomness (AV-077).
    let context (now: unit -> DateTimeOffset) () : DecisionContext =
        { Now = now ()
          Random = HostRandom.cryptographic
          NewId = newId
          DiceLimits = DiceRules.defaultLimits }

    let host
        (store: EventStore)
        (checkpoints: CheckpointStore)
        (access: AccessStore)
        (decide: Pipeline.Decide)
        (context: unit -> DecisionContext)
        (aegis: Aegis.AegisConfig)
        : SessionHost =
        { Pipeline =
            { Store = store
              Checkpoints = checkpoints
              Credentials = Access.check access
              // Pilot delivery is polling (DF-AEVOR-2026-0003): the cursor
              // is the notification, so there is nothing to push.
              Notify = fun _ _ -> async { return () }
              Context = context
              Decide = decide
              Gate = RoomGate()
              Aegis = aegis
              MaxConflictRetries = 3
              CheckpointEvery = 100L }
          Access = access
          Limits = limits
          NewId = newId }

    let production store checkpoints access aegis =
        host store checkpoints access Decider.decide (context (fun () -> DateTimeOffset.UtcNow)) aegis
