module Aevor.Research.Tests.PracticeTests

open Xunit
open Aevor.Contracts
open Aevor.Research
open Aevor.Research.Tests.Harness

let private liveRoom = RoomId "room-live"
let private practiceRoom = Practice.roomOf "p1"

let private roll =
    RollDice
        { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 1; Operation = None }
          Audience = Table
          ManualFaces = None; Preset = None }

let private practised () =
    let start = started practiceRoom [ ada ]
    start, Practice.begin' start |> Result.defaultWith failwith

[<Fact>]
let ``practice rooms are recognised by their reserved id`` () =
    Assert.True(Practice.isPractice practiceRoom)
    Assert.False(Practice.isPractice liveRoom)

[<Fact>]
let ``a player can inspect a hand, roll, react and spend Resolve in practice, then reset (AV-138)`` () =
    let start, table = practised ()
    let events = step practiceRoom table.Events gm (TriggerDraws(OpeningDeal, "o"))
    let events = step practiceRoom events gm (AddCharacter("Mara", Some ada))
    let events = step practiceRoom events ada roll
    let events = step practiceRoom events gm (OpenReactionWindow((state events).Rolls.Keys |> Seq.head))
    let window = (state events).ReactionWindows.Keys |> Seq.head
    let character = (state events).Characters.Keys |> Seq.head
    Assert.NotEmpty(Aevor.Table.TableState.hand ada (state events))
    let events = step practiceRoom events ada (SubmitReaction(window, SpendResource(character, "resolve", 1)))
    Assert.Equal(1, (state events).ReactionWindows[window].Intentions.Length)

    let played = Practice.record (events |> List.skip table.Events.Length) table |> Result.defaultWith failwith
    Assert.True(played.Events.Length > start.Length)

    // Reset returns the room to its start; the same script runs again.
    let again = Practice.reset played
    Assert.Equal<EventEnvelope list>(start, again.Events)
    Assert.Empty((state again.Events).Rolls)
    Assert.Empty(Aevor.Table.TableState.hand ada (state again.Events))

[<Fact>]
let ``practice never accepts or adopts live-room events (AV-138)`` () =
    let live = started liveRoom [ ada ]
    Assert.True((Practice.begin' live).IsError)
    let _, table = practised ()
    Assert.True((Practice.record (live |> List.truncate 1) table).IsError)

[<Fact>]
let ``practice changes no research count and the live table is untouched (AV-138)`` () =
    let live = step liveRoom (consenting liveRoom [ ada ] (started liveRoom [ ada ])) ada (FlagFriction Confusion)
    let liveBefore = live
    let _, table = practised ()
    let practiceEvents = step practiceRoom (consenting practiceRoom [ ada ] table.Events) ada (FlagFriction Friction)
    let practiceEvents = step practiceRoom (step practiceRoom practiceEvents gm EndSession) ada (SubmitDebrief "Fun.")

    let without = Evidence.countsOf [ liveRoom, live ]
    let withPractice = Evidence.countsOf [ liveRoom, live; practiceRoom, practiceEvents ]
    Assert.Equal({ Rooms = 1; Flags = 1; Debriefs = 0 }, without)
    Assert.Equal(without, withPractice)
    Assert.Equal<EventEnvelope list>(liveBefore, live)

[<Fact>]
let ``a practice room has no session summary`` () =
    let _, table = practised ()
    let result = SessionSummary.build (viewerOf table.Events gm) table.Events
    Assert.Equal(SessionSummary.practiceRoom.Code, (match result with Error r -> r.Code | Ok _ -> ""))
