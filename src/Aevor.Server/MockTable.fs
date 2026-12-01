namespace Aevor.Server

open System
open System.Security.Cryptography
open System.Text
open System.Threading
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Session

/// A seat of a mock room and the credential its address hands the device.
type MockSeat =
    { Key: string
      Seat: SeatId
      Name: string
      Credential: string }

type MockRoom =
    { Scenario: MockScenario
      Room: RoomId
      Seats: MockSeat list }

/// A seeded source for the mock's scenarios only (SplitMix64, as the contracts'
/// test source is). It is written here, not borrowed from the contracts, so that
/// no live-play code path can name a fixed-seed source (AV-077; the architecture
/// test holds `RandomSource.deterministic` to its sanctioned files). It is
/// reachable only through MockTable, which only `Aevor:Mock` composes.
module private Seeded =
    let source (seed: uint64) : RandomSource =
        let state = ref seed

        let next () =
            state.Value <- state.Value + 0x9E3779B97F4A7C15UL
            let mutable z = state.Value
            z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
            z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
            z ^^^ (z >>> 31)

        { NextBelow = fun bound -> int (next () % uint64 bound) }

/// The mock table (WI-0210, DF-AEVOR-2026-0021): the real session host over
/// in-memory stores, with deterministic randomness, ids and time while a
/// scenario is built, and stores that can be discarded and rebuilt. Memory
/// only: the host refuses `Aevor:Mock` beside a PostgreSQL store.
type MockTable(aegis: Aegis.AegisConfig) =
    let build = new SemaphoreSlim(1, 1)
    let epoch = DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)

    let mutable events: EventStore = InMemoryEventStore.create (fun () -> DateTimeOffset.UtcNow)
    let mutable checkpoints: CheckpointStore = Checkpoints.inMemory ()
    let mutable access: AccessStore = InMemoryAccessStore.create ()

    // Deterministic only while a scenario is being built; afterwards ids are
    // unique GUIDs and time is real, as at any table.
    let mutable building = false
    let mutable ticks = 0
    let mutable minted = 0
    let mutable random = Seeded.source 0UL

    let clock () =
        if building then
            ticks <- ticks + 1
            epoch.AddSeconds(float ticks)
        else
            DateTimeOffset.UtcNow

    let newId () =
        if building then
            minted <- minted + 1
            $"m{minted}"
        else
            Guid.NewGuid().ToString "N"

    let context () : DecisionContext =
        { Now = clock ()
          Random = { NextBelow = fun bound -> random.NextBelow bound }
          NewId = newId
          DiceLimits = DiceRules.defaultLimits }

    // The pipeline holds these records; they forward to the current stores, so
    // a reset swaps the stores without rebuilding the host.
    let eventsPort: EventStore =
        { ReadAfter = fun r s -> events.ReadAfter r s
          Append = fun r s c d -> events.Append r s c d
          OutcomeOf = fun c -> events.OutcomeOf c
          RecordRejection = fun c r -> events.RecordRejection c r
          ReceiptOf = fun c -> events.ReceiptOf c }

    let checkpointsPort: CheckpointStore =
        { Latest = fun r -> checkpoints.Latest r
          Save = fun r s st -> checkpoints.Save r s st }

    let accessPort: AccessStore =
        { SaveCredential = fun r s g h -> access.SaveCredential r s g h
          FindCredential = fun h -> access.FindCredential h
          HasCredential = fun r s g -> access.HasCredential r s g
          RevokeSeat = fun r s -> access.RevokeSeat r s
          RevokeBefore = fun r s g -> access.RevokeBefore r s g
          SaveInvite = fun r i h -> access.SaveInvite r i h
          InviteValid = fun r h -> access.InviteValid r h
          RevokeInvite = fun r i -> access.RevokeInvite r i
          SaveRecovery = fun r s g h -> access.SaveRecovery r s g h
          RedeemRecovery = fun r h -> access.RedeemRecovery r h }

    let host =
        { Composition.host eventsPort checkpointsPort accessPort Decider.decide context aegis with
            Mock = Some "mock" }

    let fresh () =
        events <- InMemoryEventStore.create clock
        checkpoints <- Checkpoints.inMemory ()
        access <- InMemoryAccessStore.create ()

    /// A seed that is the same on every run (string hashes are randomized).
    let seed (key: string) =
        Encoding.UTF8.GetBytes key |> Array.fold (fun h b -> (h ^^^ uint64 b) * 1099511628211UL) 14695981039346656037UL

    let commandId (scenario: string) (index: int) =
        CommandId(Guid(MD5.HashData(Encoding.UTF8.GetBytes $"mock/{scenario}/{index}")))

    let credentialOf (scenario: string) (actor: MockActor) = $"mock-{scenario}-{MockActor.key actor}"

    let roomOf (scenario: MockScenario) = RoomId $"mock-{scenario.Key}"

    let seatsOf (scenario: MockScenario) =
        MockActor.all
        |> List.map (fun actor ->
            { Key = MockActor.key actor
              Seat = MockActor.seat actor
              Name = MockActor.name actor
              Credential = credentialOf scenario.Key actor })

    let describe (scenario: MockScenario) =
        { Scenario = scenario
          Room = roomOf scenario
          Seats = seatsOf scenario }

    let exists (room: RoomId) =
        async {
            let! stored = events.ReadAfter room Sequence.zero
            return not stored.IsEmpty
        }

    /// Sends one command as a seat, through the same pipeline as a device.
    let send (scenario: MockScenario) (index: int) (room: RoomId) (actor: MockActor) (basedOn: Sequence) (command: RoomCommand) =
        async {
            let envelope =
                { CommandId = commandId scenario.Key index
                  Room = room
                  Issuer = MockActor.seat actor
                  CredentialGeneration = 1
                  BasedOn = basedOn
                  Command = command }

            match! Pipeline.admit host.Pipeline envelope with
            | Error fault -> return Error $"the table could not be reached ({Faults.code fault})"
            | Ok handled ->
                match handled.Outcome with
                | Accepted _ -> return Ok()
                | Rejected r -> return Error $"{r.Code}: {r.Explanation}"
        }

    let construct (scenario: MockScenario) =
        async {
            building <- true
            ticks <- 0
            minted <- 0
            random <- Seeded.source (seed scenario.Key)
            let room = roomOf scenario

            try
                let! created = send scenario 0 room Gm Sequence.zero (CreateRoom(scenario.Title, Presets.starterRevision, Some(MockActor.name Gm)))
                let! first = send scenario 1 room P1 Sequence.zero (ClaimSeat(MockActor.name P1))
                let! second = send scenario 2 room P2 Sequence.zero (ClaimSeat(MockActor.name P2))

                match created, first, second with
                | Ok(), Ok(), Ok() ->
                    for actor in MockActor.all do
                        do! access.SaveCredential room (MockActor.seat actor) 1 (Secret.hash (credentialOf scenario.Key actor))

                    do! access.SaveInvite room (InviteId $"mock-invite-{scenario.Key}") (Secret.hash $"mock-invite-{scenario.Key}")

                    let failure = ref None
                    let index = ref 3

                    for step in scenario.Steps do
                        if failure.Value.IsNone then
                            let! state = Checkpoints.load checkpointsPort eventsPort room

                            match step state with
                            | None -> ()
                            | Some(actor, command) ->
                                match! send scenario index.Value room actor state.Sequence command with
                                | Ok() -> ()
                                | Error why -> failure.Value <- Some $"step {index.Value} ({command.GetType().Name}) was refused: {why}"

                            index.Value <- index.Value + 1

                    match failure.Value with
                    | None ->
                        let (RoomId id) = room
                        MockFaults.arm id scenario.Faults
                        return Ok(describe scenario)
                    | Some why -> return Error $"Scenario {scenario.Key}: {why}"
                | _ -> return Error $"Scenario {scenario.Key}: the room could not be created and seated"
            finally
                building <- false
        }

    member _.Host = host
    member _.Scenarios = MockScenarios.all

    /// The scenario's room, built the first time it is asked for.
    member _.Open(key: string) : Async<Result<MockRoom, string>> =
        async {
            match MockScenarios.find key with
            | None -> return Error $"No mock scenario is named {key}."
            | Some scenario ->
                do! build.WaitAsync() |> Async.AwaitTask

                try
                    let! present = exists (roomOf scenario)

                    match present with
                    | true -> return Ok(describe scenario)
                    | false -> return! construct scenario
                finally
                    build.Release() |> ignore
        }

    /// Discards every mock room and rebuilds this scenario identically: the
    /// same hands, pile order and pending choices (AV-019 randomness is the
    /// scenario's own seed).
    member _.Reset(key: string) : Async<Result<MockRoom, string>> =
        async {
            match MockScenarios.find key with
            | None -> return Error $"No mock scenario is named {key}."
            | Some scenario ->
                do! build.WaitAsync() |> Async.AwaitTask

                try
                    fresh ()
                    MockFaults.clear ()
                    return! construct scenario
                finally
                    build.Release() |> ignore
        }

    /// The room's authoritative state, for a spec to compare with what each
    /// seat was delivered. Mock only: a real host never answers this.
    member _.Truth(room: RoomId) = Checkpoints.load checkpointsPort eventsPort room

    member _.Current = eventsPort
