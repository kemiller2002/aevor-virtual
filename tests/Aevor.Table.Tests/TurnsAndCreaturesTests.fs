/// Optional turn order (AV-037) and the compact creature reference with
/// shared group pools (AV-038), as package data decided by the domain.
module Aevor.Table.Tests.TurnsAndCreaturesTests

open System
open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private explanation =
    function
    | Error(r: Refusal) -> r.Explanation
    | Ok _ -> failwith "accepted"

let private character events name owner =
    let after = step events gm (AddCharacter(name, owner))
    after, (state after).Characters |> Map.findKey (fun _ c -> c.Name = name)

let private creature events name capabilities =
    let after = step events gm (AddCreature(name, capabilities))
    after, (state after).Characters |> Map.findKey (fun _ c -> c.Name = name)

/// An encounter under the initiative package with Mara (Ada's), Bram (Ben's)
/// and a wolf the GM runs.
let private encounter () =
    let events = startedOn initiative.Revision [ ada; ben ]
    let events, mara = character events "Mara" (Some ada)
    let events, bram = character events "Bram" (Some ben)
    let events, wolf = creature events "Wolf" [ "bite" ]
    let events = step events gm (StartEncounter "Ambush")
    events, (state events).ActiveEncounter.Value, mara, bram, wolf

[<Fact>]
let ``conversational order is the default: no turns, anyone acts (AV-037)`` () =
    let events = step (started [ ada; ben ]) gm (StartEncounter "Talk")
    let id = (state events).ActiveEncounter.Value
    let events, mara = character events "Mara" (Some ada)
    let refused = run events gm (SetTurnOrder(id, [ mara ]))
    Assert.Equal(RejectionCode.invalidInput, refusalCode refused)
    Assert.Contains("conversational", explanation refused)
    // Ben and Ada act in any order, as often as the conversation goes.
    let events = step (step (step events ben (roll Table)) ada (roll Table)) ben (roll Table)
    Assert.Equal(3, (state events).Rolls.Count)
    Assert.True((state events).Turns.IsNone)

[<Fact>]
let ``with initiative the GM sets the order and only the acting entity's controller acts (AV-037)`` () =
    let events, id, mara, bram, wolf = encounter ()
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (SetTurnOrder(id, [ mara ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (SetTurnOrder(id, [ mara; mara ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (SetTurnOrder(id, [ EntityId "ghost" ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (SetTurnOrder(EncounterId "other", [ mara ]))))

    let ordered = step events gm (SetTurnOrder(id, [ wolf; mara; bram ]))
    let deadline = at.AddSeconds 30.0

    Assert.Equal<RoomEvent list>(
        [ TurnOrderSet(id, [ wolf; mara; bram ]); TurnStarted(id, wolf, Some deadline, Some "What does your character do?") ],
        added events ordered |> List.map _.Event
    )

    Assert.All(added events ordered, fun e -> Assert.Equal(Table, e.Audience))

    // The wolf's turn: players wait, with the reason; the GM may act.
    let refused = run ordered ada (roll Table)
    Assert.Equal(EntityDecisions.notYourTurn, refusalCode refused)
    Assert.Contains("Wolf's turn", explanation refused)
    Assert.True((run ordered gm (roll Table)).IsOk)

    // The prompt is mandatory: the wolf's turn ends only with a narration.
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run ordered gm (EndTurn(id, None))))
    Assert.Contains("What does your character do?", explanation (run ordered gm (EndTurn(id, Some "  "))))
    let maraTurn = step ordered gm (EndTurn(id, Some "The wolf circles."))

    Assert.Equal<RoomEvent list>(
        [ TurnEnded(id, wolf, Some "The wolf circles.", false); TurnStarted(id, mara, Some deadline, Some "What does your character do?") ],
        added ordered maraTurn |> List.map _.Event
    )

    Assert.True((run maraTurn ada (roll Table)).IsOk)
    Assert.Equal(EntityDecisions.notYourTurn, refusalCode (run maraTurn ben (roll Table)))
    Assert.Equal(EntityDecisions.notYourTurn, refusalCode (run maraTurn ben (EndTurn(id, Some "Me next"))))

    // The order wraps after the last entry.
    let bramTurn = step maraTurn ada (EndTurn(id, Some "Mara draws her blade."))
    let wolfAgain = step bramTurn ben (EndTurn(id, Some "Bram holds the door."))
    Assert.Equal(Some wolf, (state wolfAgain).Turns |> Option.map _.Current)

[<Fact>]
let ``reactions stay open out of turn (AV-037, AV-131)`` () =
    let events, id, mara, _, wolf = encounter ()
    let events = step events gm (SetTurnOrder(id, [ wolf; mara ]))
    let events = step events gm (roll Table)
    let events = step events gm (OpenReactionWindow((state events).Rolls.Keys |> Seq.head))
    let window = (state events).ReactionWindows.Keys |> Seq.head
    Assert.True((run events ben (SubmitReaction(window, Pass))).IsOk)

[<Fact>]
let ``a turn past its timer can be ended by the GM without narration and is recorded as timed out (AV-037)`` () =
    let events, id, mara, bram, _ = encounter ()
    let events = step events gm (SetTurnOrder(id, [ mara; bram ]))
    let late = at.AddSeconds 31.0
    // The controller still answers the prompt, even late.
    Assert.Equal(RejectionCode.invalidInput, refusalCode (runAt late events ada (EndTurn(id, None))))
    let ended = runAt late events gm (EndTurn(id, None)) |> ok
    Assert.Equal(TurnEnded(id, mara, None, true), (added events ended |> List.head).Event)
    Assert.Equal(TurnStarted(id, bram, Some(late.AddSeconds 30.0), Some "What does your character do?"), (List.last ended).Event)
    // Before the deadline a GM may still move the table on; it is not a timeout.
    let skipped = step events gm (EndTurn(id, None))
    Assert.Equal(TurnEnded(id, mara, None, false), (added events skipped |> List.head).Event)

[<Fact>]
let ``ending the encounter ends its turns (AV-037)`` () =
    let events, id, mara, bram, _ = encounter ()
    let events = step events gm (SetTurnOrder(id, [ bram; mara ]))
    let ended = step events gm (EndEncounter(id, "They escape."))
    Assert.True((state ended).Turns.IsNone)
    Assert.True((run ended ada (roll Table)).IsOk)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run ended ben (EndTurn(id, Some "Done"))))

[<Fact>]
let ``a creature's compact reference shows only its active capabilities (AV-038)`` () =
    let events = startedOn initiative.Revision [ ada ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (AddCreature("Wolf", [ "bite" ]))))
    let unknown = run events gm (AddCreature("Wolf", [ "fly" ]))
    Assert.Equal(RejectionCode.invalidInput, refusalCode unknown)
    Assert.Contains("fly", explanation unknown)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (AddCreature(" ", []))))

    let events, wolf = creature events "Wolf" [ "bite"; "howl"; "keen-nose" ]
    let added' = List.last events
    Assert.Equal(Table, added'.Audience)

    match added'.Event with
    | CreatureAdded(id, "Wolf", capabilities) ->
        Assert.Equal(wolf, id)
        Assert.Equal<string list>([ "bite"; "howl"; "keen-nose" ], capabilities |> List.map _.Id)
        Assert.Equal("2 harm at close range", capabilities.Head.Summary)
    | other -> failwith $"unexpected {other}"

    let reference events = Entities.reference initiative (state events) wolf |> Option.get
    let names events = (reference events).Capabilities |> List.map _.Id
    Assert.Equal<string list>([ "bite"; "howl"; "keen-nose" ], names events)
    Assert.Equal<(string * int) list>([ "Resolve", 3 ], (reference events).Resources)

    let silenced = step events gm (SetCondition(wolf, "silenced", true, UntilEndOfEncounter))
    Assert.Equal<string list>([ "bite"; "keen-nose" ], names silenced)
    let muzzled = step silenced gm (SetCondition(wolf, "muzzled", true, Lasting))
    Assert.Equal<string list>([ "keen-nose" ], names muzzled)
    Assert.Equal<string list>([ "muzzled"; "silenced" ], (reference muzzled).Conditions)
    let freed = step muzzled gm (SetCondition(wolf, "muzzled", false, Lasting))
    Assert.Equal<string list>([ "bite"; "keen-nose" ], names freed)

[<Fact>]
let ``a group shares one resource pool and its conditions (AV-038)`` () =
    let events = startedOn initiative.Revision [ ada ]
    let events, first = creature events "Wolf 1" [ "bite" ]
    let events, second = creature events "Wolf 2" [ "bite" ]
    let events, mara = character events "Mara" (Some ada)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (FormGroup("Pack", [ first; second ], [ "resolve" ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (FormGroup("Pack", [ first; second ], [ "stamina" ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (FormGroup("Pack", [], [ "resolve" ]))))

    let grouped = step events gm (FormGroup("Pack", [ first; second ], [ "resolve" ]))
    let formed = List.last grouped
    Assert.Equal(Table, formed.Audience)
    let pack = match formed.Event with GroupFormed(id, "Pack", [ a; b ], [ "resolve" ]) when a = first && b = second -> id | e -> failwith $"{e}"
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run grouped gm (FormGroup("Again", [ first ], []))))

    // One wolf spends from the pool; the other sees the same balance.
    let spent = step grouped gm (AdjustResource(first, "resolve", -2))
    Assert.Equal(ResourceAdjusted(pack, "resolve", 3, 1), (List.last spent).Event)
    let balance e = Entities.balance initiative (state spent) e "resolve"
    Assert.Equal<int list>([ 1; 1; 1 ], [ balance first; balance second; balance pack ])
    Assert.Equal(3, balance mara)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run spent gm (AdjustResource(second, "resolve", -2))))

    // A condition on the group applies to every member's reference.
    let muzzled = step spent gm (SetCondition(pack, "muzzled", true, UntilEndOfEncounter))

    for wolf in [ first; second ] do
        let reference = Entities.reference initiative (state muzzled) wolf |> Option.get
        Assert.Empty(reference.Capabilities)
        Assert.Equal(Some "Pack", reference.Group)
        Assert.Equal<(string * int) list>([ "Resolve", 1 ], reference.Resources)

[<Fact>]
let ``a player's spend from a pooled resource draws on the group (AV-038, AV-132)`` () =
    let events = step (startedOn initiative.Revision [ ada; ben ]) gm (TriggerDraws(OpeningDeal, "o"))
    let events, mara = character events "Mara" (Some ada)
    let events, bram = character events "Bram" (Some ben)
    let events = step events gm (FormGroup("Party", [ mara; bram ], [ "resolve" ]))
    let pack = (state events).Groups.Keys |> Seq.head
    // Ada adjusts her own character; the shared pool changes.
    let spent = step events ada (AdjustResource(mara, "resolve", -1))
    Assert.Equal(ResourceAdjusted(pack, "resolve", 3, 2), (List.last spent).Event)
    Assert.Equal(2, Entities.balance initiative (state spent) bram "resolve")
    // A reaction spend is checked and charged against the pool.
    let rolled = step spent gm (roll Table)
    let opened = step rolled gm (OpenReactionWindow((state rolled).Rolls.Keys |> Seq.head))
    let window = (state opened).ReactionWindows.Keys |> Seq.head
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run opened ben (SubmitReaction(window, SpendResource(bram, "resolve", 3)))))
    let submitted = step opened ben (SubmitReaction(window, SpendResource(bram, "resolve", 2)))
    let resolved = step (step submitted gm (CloseReactionWindow(window, None))) gm (ResolveReactionWindow window)
    Assert.Contains(resolved, fun e -> e.Event = ResourceAdjusted(pack, "resolve", 2, 0))
    Assert.Equal(0, Entities.balance initiative (state resolved) mara "resolve")
