module Aevor.Table.Tests.DeciderTests

open System
open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table

let private context =
    { Now = DateTimeOffset(2026, 11, 30, 20, 0, 0, TimeSpan.Zero)
      Random = RandomSource.deterministic 5UL
      NewId = fun () -> "id-1"
      DiceLimits = DiceRules.defaultLimits }

let private room = RoomId "room-1"
let private gm = SeatId "gm"
let private player = SeatId "player"

let private command issuer cmd =
    { CommandId = CommandId(Guid.NewGuid())
      Room = room
      Issuer = issuer
      CredentialGeneration = 1
      BasedOn = Sequence.zero
      Command = cmd }

/// Decides and appends in memory, as the session host would.
let private run (events: EventEnvelope list) (issuer: SeatId) (cmd: RoomCommand) =
    let state = Decider.fold events
    let envelope = command issuer cmd

    Decider.decide context state envelope
    |> Result.map (fun decided ->
        events
        @ (decided
           |> List.mapi (fun i d ->
               { Room = room
                 Sequence = Sequence(Sequence.value state.Sequence + int64 i + 1L)
                 EventId = EventId(Guid.NewGuid())
                 CausedBy = envelope.CommandId
                 Issuer = issuer
                 RecordedAt = context.Now
                 Audience = d.Audience
                 Event = d.Event })))

let private ok =
    function
    | Ok v -> v
    | Error(r: Refusal) -> failwith r.Code

let private rules = { Package = PackageId "aevor-core"; Revision = 1 }

[<Fact>]
let ``a game master creates, starts, pauses and resumes a room (AV-001, AV-006)`` () =
    let events =
        run [] gm (CreateRoom("Night one", rules, None))
        |> Result.bind (fun e -> run e player (ClaimSeat "Ada"))
        |> Result.bind (fun e -> run e gm StartSession)
        |> Result.bind (fun e -> run e gm PauseSession)
        |> Result.bind (fun e -> run e gm ResumeSession)
        |> ok

    let state = Decider.fold events
    Assert.True((state.State = Active))
    Assert.True((state.Rules = Some rules))
    Assert.Equal<int>(2, state.Seats.Count)

[<Fact>]
let ``a player cannot pause the room`` () =
    let events = run [] gm (CreateRoom("Night one", rules, None)) |> Result.bind (fun e -> run e player (ClaimSeat "Ada")) |> ok

    match run events player PauseSession with
    | Error refusal -> Assert.Equal(RejectionCode.notAuthorized, refusal.Code)
    | Ok _ -> failwith "accepted"

[<Fact>]
let ``a paused room refuses a roll (AV-123)`` () =
    let events =
        run [] gm (CreateRoom("Night one", rules, None))
        |> Result.bind (fun e -> run e gm StartSession)
        |> Result.bind (fun e -> run e gm PauseSession)
        |> ok

    let roll =
        RollDice
            { Expression = { Groups = [ { Count = 1; Sides = 6 } ]; Modifier = 0; Operation = None }
              Audience = Table
              ManualFaces = None; Preset = None }

    match run events gm roll with
    | Error refusal -> Assert.Equal(RejectionCode.roomPaused, refusal.Code)
    | Ok _ -> failwith "accepted"

[<Fact>]
let ``a GM-only roll carries the GM audience (AV-021)`` () =
    let events = run [] gm (CreateRoom("Night one", rules, None)) |> Result.bind (fun e -> run e gm StartSession) |> ok

    let roll =
        RollDice
            { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
              Audience = GameMasters
              ManualFaces = None; Preset = None }

    let after = run events gm roll |> ok
    Assert.True(((List.last after).Audience = GameMasters))

[<Fact>]
let ``a break request names no seat (AV-136)`` () =
    let events =
        run [] gm (CreateRoom("Night one", rules, None))
        |> Result.bind (fun e -> run e player (ClaimSeat "Ada"))
        |> Result.bind (fun e -> run e gm StartSession)
        |> Result.bind (fun e -> run e player RequestBreak)
        |> ok

    Assert.True(((List.last events).Event = BreakRequested))
    Assert.True(((Decider.fold events).State = Paused))

[<Fact>]
let ``a recorded GM name renames the creator's seat and keeps its role (AV-001, WI-0061)`` () =
    let created = run [] gm (CreateRoom("Night one", rules, None)) |> ok
    Assert.Equal("Game master", (Decider.fold created).Seats[gm].DisplayName)
    let named = Decider.evolve (Decider.fold created) { (List.last created) with Sequence = Sequence 2L; Event = GameMasterNamed(gm, "Mara") }
    Assert.Equal("Mara", named.Seats[gm].DisplayName)
    Assert.True(Role.isGameMaster named.Seats[gm].Roles)

[<Fact>]
let ``creating a room under a chosen GM name records it for the table (AV-001, WI-0061)`` () =
    let events = run [] gm (CreateRoom("Night one", rules, Some " Mara ")) |> ok
    Assert.Equal<RoomEvent list>([ RoomCreated("Night one", rules, gm); GameMasterNamed(gm, "Mara") ], events |> List.map _.Event)
    Assert.All(events, fun e -> Assert.Equal(Table, e.Audience))
    let state = Decider.fold events
    Assert.Equal("Mara", state.Seats[gm].DisplayName)
    Assert.True(Role.isGameMaster state.Seats[gm].Roles)
    Assert.Equal(RejectionCode.invalidInput, (match run [] gm (CreateRoom("Night one", rules, Some "  ")) with Error r -> r.Code | Ok _ -> "accepted"))
