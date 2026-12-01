module Aevor.Table.Tests.DegreeTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private twoD6 faces audience =
    RollDice { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }; Audience = audience; ManualFaces = Some faces }

let private degreeOf events =
    events |> List.pick (fun (e: EventEnvelope) -> match e.Event with DiceRolled r -> Some r.Degree | _ -> None)

let private onR2 () = startedOn Presets.starterR2.Revision [ ada ]

[<Fact>]
let ``a roll reaches the package's named degree by total (AV-024)`` () =
    let events = onR2 ()
    let degree faces = step events ada (twoD6 faces Table) |> added events |> degreeOf |> Option.map _.Id
    Assert.Equal(Some "setback", degree [ 3; 3 ])
    Assert.Equal(Some "partial", degree [ 3; 4 ])
    Assert.Equal(Some "partial", degree [ 4; 5 ])
    Assert.Equal(Some "full", degree [ 5; 5 ])
    Assert.Equal(Some "full", degree [ 6; 6 ])

[<Fact>]
let ``the stored degree carries the package's label and replays unchanged (AV-024)`` () =
    let events = step (onR2 ()) ada (twoD6 [ 4; 5 ] Table)
    let result = (state events).Rolls.Values |> Seq.exactlyOne
    Assert.Equal(Some { Id = "partial"; Label = "Success at a cost" }, result.Degree)

[<Fact>]
let ``a room pinned to revision 1 has no degrees, and revision 1 is unchanged (AV-024)`` () =
    let events = started [ ada ]
    Assert.Equal(None, step events ada (twoD6 [ 6; 6 ] Table) |> added events |> degreeOf)
    Assert.Empty(Presets.starter.Degrees)
    Assert.Equal(Some Presets.starter, Presets.find Presets.starterRevision)

[<Fact>]
let ``a reroll gets its own degree and a GM-only roll's degree stays with the GM (AV-021, AV-024)`` () =
    let events = onR2 ()
    let first = step events ada (twoD6 [ 3; 3 ] Table)
    let original = (state first).Rolls.Values |> Seq.exactlyOne
    let request = { Expression = original.Expression; Audience = Table; ManualFaces = Some [ 6; 6 ] }
    let again = step first ada (Reroll(original.Roll, request))
    Assert.Equal(Some "full", again |> added first |> degreeOf |> Option.map _.Id)

    let hidden = step events gm (twoD6 [ 6; 6 ] GameMasters) |> added events
    let envelope = hidden |> List.exactlyOne
    Assert.Equal(GameMasters, envelope.Audience)
    Assert.False(Audience.admits { Seat = ada; Roles = set [ Player ] } envelope.Audience)
