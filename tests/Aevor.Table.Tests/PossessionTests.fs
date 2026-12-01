module Aevor.Table.Tests.PossessionTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private lantern = CardDefinitionId "universal-1"
let private rope = CardDefinitionId "universal-2"

let private table () =
    let events = startedOn builds.Revision [ ada; ben ]
    let built = step events ada (BuildCharacter("Mara", "scout", Some ada))
    built, (state built).Characters.Values |> Seq.find (fun c -> c.Owner = Some ada) |> _.Id

let private held events c = ((state events).Characters |> Map.find c).Possessions

[<Fact>]
let ``a game master gives and takes a possession, and the character holds exactly those (AV-042)`` () =
    let built, c = table ()
    let given = step (step built gm (ChangePossession(c, lantern, true))) gm (ChangePossession(c, rope, true))
    Assert.Equal<CardDefinitionId list>([ lantern; rope ], held given c)
    let taken = step given gm (ChangePossession(c, lantern, false))
    Assert.Equal<CardDefinitionId list>([ rope ], held taken c)

[<Fact>]
let ``a possession change is checked: game master only, a defined card, a real change (AV-042)`` () =
    let built, c = table ()
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run built ada (ChangePossession(c, lantern, true))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run built gm (ChangePossession(c, CardDefinitionId "nothing", true))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run built gm (ChangePossession(EntityId "ghost", lantern, true))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run built gm (ChangePossession(c, lantern, false))))
    let given = step built gm (ChangePossession(c, lantern, true))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run given gm (ChangePossession(c, lantern, true))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step given gm PauseSession) gm (ChangePossession(c, rope, true))))

[<Fact>]
let ``a possession is the owner's and the game masters' to see, never another player's (AV-042, AV-061)`` () =
    let built, c = table ()
    let envelope = step built gm (ChangePossession(c, lantern, true)) |> added built |> List.exactlyOne
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), envelope.Audience)
    Assert.True(Audience.admits { Seat = ada; Roles = set [ Player ] } envelope.Audience)
    Assert.False(Audience.admits { Seat = ben; Roles = set [ Player ] } envelope.Audience)
    // A character nobody owns is the game masters' alone.
    let npc = step built gm (AddCharacter("Ferryman", None))
    let id = (state npc).Characters.Values |> Seq.find (fun x -> x.Owner.IsNone) |> _.Id
    Assert.Equal(GameMasters, (step npc gm (ChangePossession(id, rope, true)) |> added npc |> List.exactlyOne).Audience)

[<Fact>]
let ``the next-session preview and the saved carry-over list the character's possessions (AV-042)`` () =
    let built, c = table ()
    let given = step built gm (ChangePossession(c, lantern, true))
    let preview = TableExtrasDecisions.carryPreview (fun r -> Some(if r = builds.Revision then builds else failwith "rules")) (state given) [ c ] |> ok
    Assert.Equal<string list>([ "universal-1" ], preview.Characters.Head.Possessions)
    let saved = step given gm (SaveCarryOver [ c ])
    Assert.Equal<string list>([ "universal-1" ], (state saved).CarryOvers.Head.Characters.Head.Possessions)
    // Taken away, it is not carried.
    let gone = step (step given gm (ChangePossession(c, lantern, false))) gm (SaveCarryOver [ c ])
    Assert.Empty((state gone).CarryOvers.Head.Characters.Head.Possessions)
