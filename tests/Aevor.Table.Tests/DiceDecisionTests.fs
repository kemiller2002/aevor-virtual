module Aevor.Table.Tests.DiceDecisionTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private rolls (events: EventEnvelope list) =
    events |> List.choose (fun (e: EventEnvelope) -> match e.Event with DiceRolled r -> Some(e, r) | _ -> None)

[<Fact>]
let ``a player's table roll stores faces, modifier and total once (AV-018, AV-020)`` () =
    let events = started [ ada ]
    let after = step events ada (roll Table)
    let (envelope, result) = rolls (added events after) |> List.exactlyOne
    Assert.Equal(Table, envelope.Audience)
    Assert.Equal(2, result.Faces.Length)
    Assert.Equal(result.Faces |> List.sumBy _.Face, result.Total - result.Modifier)
    Assert.Equal(Some result, (state after).Rolls |> Map.tryFind result.Roll)

[<Fact>]
let ``a GM-only roll stays GM-only and a player cannot hide a roll from themselves (AV-021)`` () =
    let events = started [ ada ]
    Assert.Equal(GameMasters, (step events gm (roll GameMasters) |> List.last).Audience)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (roll GameMasters)))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (roll (Seats(set [ ben ])))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (roll ServerOnly)))
    Assert.True((run events ada (roll (SeatsAndGameMasters(set [ ada ])))).IsOk)

[<Fact>]
let ``out-of-bounds pools are rejected with the reason (AV-018)`` () =
    let events = started [ ada ]
    let big = RollDice { Expression = { Groups = [ { Count = 500; Sides = 6 } ]; Modifier = 0; Operation = None }; Audience = Table; ManualFaces = None; Preset = None }
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada big))

[<Fact>]
let ``a manual physical roll is identified as player-entered (AV-020)`` () =
    let events = started [ ada ]
    let manual = RollDice { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }; Audience = Table; ManualFaces = Some [ 3; 4 ]; Preset = None }
    let (_, result) = rolls (added events (step events ada manual)) |> List.exactlyOne
    Assert.Equal(PlayerEntered ada, result.Source)
    Assert.Equal(7, result.Total)

[<Fact>]
let ``a reroll links the original and both stay on record (AV-022)`` () =
    let events = started [ ada; ben ]
    let first = step events ada (roll Table)
    let original = rolls first |> List.exactlyOne |> snd
    let request = { Expression = original.Expression; Audience = Table; ManualFaces = None; Preset = None }
    let second = step first ada (Reroll(original.Roll, request))
    let reroll = rolls (added first second) |> List.exactlyOne |> snd
    Assert.Equal(Some original.Roll, reroll.Replaces)
    Assert.Equal(2, (state second).Rolls.Count)
    // Another player may not reroll someone else's roll; a GM may.
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run first ben (Reroll(original.Roll, request))))
    Assert.True((run first gm (Reroll(original.Roll, request))).IsOk)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run first ada (Reroll(RollId "missing", request))))

[<Fact>]
let ``revealing a hidden roll publishes the original result to the chosen audience (AV-021)`` () =
    let events = started [ ada; ben ]
    let hidden = step events gm (roll GameMasters)
    let original = rolls hidden |> List.exactlyOne |> snd
    let revealed = step hidden gm (RevealRoll(original.Roll, Table))
    let delivered = added hidden revealed
    Assert.Contains(delivered, fun (e: EventEnvelope) -> e.Event = RollRevealed(original.Roll, Table))
    let (envelope, again) = rolls delivered |> List.exactlyOne
    Assert.Equal(original, again)
    Assert.Equal(Table, envelope.Audience)
    Assert.Equal(Table, (state revealed).RollAudiences[original.Roll])
    // Revealing twice, or to nobody wider, is refused; a stranger cannot reveal.
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run revealed gm (RevealRoll(original.Roll, Table))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run hidden ben (RevealRoll(original.Roll, Table))))

[<Fact>]
let ``a paused room refuses rerolls and reveals`` () =
    let events = started [ ada ]
    let first = step events gm (roll GameMasters)
    let original = rolls first |> List.exactlyOne |> snd
    let paused = step first gm PauseSession
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run paused gm (RevealRoll(original.Roll, Table))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run paused gm (Reroll(original.Roll, { Expression = original.Expression; Audience = Table; ManualFaces = None; Preset = None }))))
