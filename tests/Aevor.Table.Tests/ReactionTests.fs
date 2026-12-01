module Aevor.Table.Tests.ReactionTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

/// A started room with ada and ben dealt in, a character for ada and a public
/// roll by ada that the GM has opened a window on.
let private setup revision =
    let events = startedOn revision [ ada; ben ]
    let events = step events gm (TriggerDraws(OpeningDeal, "o"))
    let events = step events gm (AddCharacter("Mara", Some ada))
    let events = step events ada (roll Table)
    let events = step events gm (OpenReactionWindow((state events).Rolls.Keys |> Seq.head))
    events, (state events).ReactionWindows.Keys |> Seq.head, (state events).Characters.Keys |> Seq.head

let private cardOf events seat = TableState.hand seat (state events) |> List.head
let private spend character = SpendResource(character, "resolve", 1)

[<Fact>]
let ``the GM opens a window on a roll, once per outcome (AV-131)`` () =
    let events, window, _ = setup Presets.starterRevision
    Assert.Equal(ReactionLifecycle.Open, (state events).ReactionWindows[window].Status)
    let roll = (state events).ReactionWindows[window].Subject
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run events gm (OpenReactionWindow roll)))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (OpenReactionWindow(RollId "ghost"))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (OpenReactionWindow roll)))

[<Fact>]
let ``two phones submit a card and a spend; both intentions survive (AV-132)`` () =
    let events, window, character = setup Presets.starterRevision
    let a = step events ada (SubmitReaction(window, spend character))
    let b = step a ben (SubmitReaction(window, PlayCardReaction(cardOf events ben)))
    let intentions = (state b).ReactionWindows[window].Intentions
    Assert.Equal(2, intentions.Length)
    Assert.Equal<SeatId list>([ ada; ben ], intentions |> List.map fst)

[<Fact>]
let ``ineligible reactions are refused with the reason (AV-039)`` () =
    let events, window, character = setup Presets.starterRevision
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run events ben (SubmitReaction(window, PlayCardReaction(cardOf events ada)))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ben (SubmitReaction(window, spend character))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (SubmitReaction(window, SpendResource(character, "resolve", 9)))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (SubmitReaction(window, SpendResource(character, "resolve", 0)))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (SubmitReaction(ReactionWindowId "ghost", Pass))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events (SeatId "stranger") (SubmitReaction(window, Pass))))
    let a = step events ada (SubmitReaction(window, spend character))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run a ada (SubmitReaction(window, spend character))))

[<Fact>]
let ``a paused room refuses a reaction (AV-123)`` () =
    let events, window, _ = setup Presets.starterRevision
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step events gm PauseSession) ada (SubmitReaction(window, Pass))))

[<Fact>]
let ``closing needs no pass from every seat and a late submission receives the decision (AV-131, AV-133)`` () =
    let events, window, character = setup Presets.starterRevision
    let ruled = step events gm (RecordRuling "Mara acted first.")
    let ruling = (state ruled).Rulings.Keys |> Seq.head
    let closed = step ruled gm (CloseReactionWindow(window, Some ruling))
    Assert.Equal(ReactionLifecycle.Closed, (state closed).ReactionWindows[window].Status)

    match run closed ada (SubmitReaction(window, spend character)) with
    | Error r ->
        Assert.Equal(RejectionCode.windowClosed, r.Code)
        Assert.Contains("Mara acted first.", r.Explanation)
        Assert.Contains("review", r.Explanation)
    | Ok _ -> failwith "accepted"

    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run closed gm (CloseReactionWindow(window, None))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (CloseReactionWindow(window, None))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (CloseReactionWindow(window, Some(RulingId "ghost")))))

[<Fact>]
let ``reopening with a linked ruling preserves what was submitted (AV-133)`` () =
    let events, window, character = setup Presets.starterRevision
    let a = step events ada (SubmitReaction(window, spend character))
    let closed = step a gm (CloseReactionWindow(window, None))
    let ruled = step closed gm (RecordRuling "Reopened for Ben.")
    let ruling = (state ruled).Rulings.Keys |> Seq.head
    let reopened = step ruled gm (ReopenReactionWindow(window, ruling))
    Assert.Equal(1, (state reopened).ReactionWindows[window].Intentions.Length)
    Assert.Equal(Some ruling, (state reopened).ReactionWindows[window].Ruling)
    Assert.True((run reopened ben (SubmitReaction(window, Pass))).IsOk)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run closed gm (ReopenReactionWindow(window, RulingId "ghost"))))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run reopened gm (ReopenReactionWindow(window, ruling))))

[<Fact>]
let ``competing intentions without a declared priority cannot resolve without a GM ruling (AV-132)`` () =
    let events, window, character = setup Presets.starterRevision
    let events = step events ada (SubmitReaction(window, spend character))
    let events = step events ben (SubmitReaction(window, PlayCardReaction(cardOf events ben)))
    let closed = step events gm (CloseReactionWindow(window, None))
    Assert.Equal("AEVOR.REACTION.RULING_REQUIRED", refusalCode (run closed gm (ResolveReactionWindow window)))
    // With a ruling the window resolves and every intention stays on record
    // with no automatic effect: the GM applies the ruling by hand (AV-011).
    let ruled = step closed gm (RecordRuling "Ben's card first, then Mara's spend.")
    let ruling = (state ruled).Rulings.Keys |> Seq.head
    let reopened = step ruled gm (ReopenReactionWindow(window, ruling))
    let closedAgain = step reopened gm (CloseReactionWindow(window, None))
    let resolved = step closedAgain gm (ResolveReactionWindow window)
    Assert.Equal(ReactionLifecycle.Resolved, (state resolved).ReactionWindows[window].Status)
    Assert.Equal(2, (state resolved).ReactionWindows[window].Intentions.Length)
    Assert.Equal(3, (state resolved).Characters.Values |> Seq.head |> fun c -> TableState.balance Presets.starter c "resolve")

[<Fact>]
let ``declared priority orders the effects whatever the arrival order (AV-132)`` () =
    let events, window, character = setup prioritized.Revision
    let card = cardOf events ben
    // The card arrives first, the spend second; the package puts spends first.
    let events = step events ben (SubmitReaction(window, PlayCardReaction card))
    let events = step events ada (SubmitReaction(window, spend character))
    let closed = step events gm (CloseReactionWindow(window, None))
    let resolved = step closed gm (ResolveReactionWindow window)

    let effects =
        added closed resolved
        |> List.choose (fun e ->
            match e.Event with
            | ResourceAdjusted _ -> Some "spend"
            | CardMoved(_, InHand _, InPlay) -> Some "card"
            | _ -> None)

    Assert.Equal<string list>([ "spend"; "card" ], effects)
    Assert.Equal(InPlay, snd (state resolved).Cards[card])
    Assert.Equal(2, (state resolved).Characters[character].Resources["resolve"])
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run resolved gm (ResolveReactionWindow window)))

[<Fact>]
let ``eligibility is rechecked before spending at resolution (AV-132)`` () =
    let events, window, character = setup prioritized.Revision
    let card = cardOf events ben
    let events = step events ben (SubmitReaction(window, PlayCardReaction card))
    let events = step events ada (SubmitReaction(window, spend character))
    // The card leaves Ben's hand and Mara's resolve is spent elsewhere before resolution.
    let events = step events gm (DiscardCard card)
    let events = step events gm (AdjustResource(character, "resolve", -3))
    let closed = step events gm (CloseReactionWindow(window, None))
    let resolved = step closed gm (ResolveReactionWindow window)
    let effects = added closed resolved |> List.filter (fun e -> match e.Event with ResourceAdjusted _ | CardMoved _ -> true | _ -> false)
    Assert.Empty(effects)
    Assert.Equal(2, (state resolved).ReactionWindows[window].Intentions.Length)

[<Fact>]
let ``resolving needs a closed window and a GM`` () =
    let events, window, _ = setup Presets.starterRevision
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run events gm (ResolveReactionWindow window)))
    let closed = step events gm (CloseReactionWindow(window, None))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run closed ada (ResolveReactionWindow window)))
    Assert.True((run closed gm (ResolveReactionWindow window)).IsOk)

[<Fact>]
let ``a competing card and spend settle in one window when the GM closes it with a ruling (AV-132, AV-133)`` () =
    let events, window, character = setup Presets.starterRevision
    let card = cardOf events ben
    let events = step events ada (SubmitReaction(window, spend character))
    let events = step events ben (SubmitReaction(window, PlayCardReaction card))
    let ruled = step events gm (RecordRuling "Ben's card first, then Mara's spend.")
    let ruling = (state ruled).Rulings.Keys |> Seq.head
    // One close carries the ruling; no reopen is needed.
    let closed = step ruled gm (CloseReactionWindow(window, Some ruling))
    Assert.Equal<RoomEvent list>([ ReactionWindowClosed(window, Some ruling) ], added ruled closed |> List.map _.Event)
    Assert.Equal(Table, (List.last closed).Audience)
    Assert.Equal(Some ruling, (state closed).ReactionWindows[window].Ruling)
    let resolved = step closed gm (ResolveReactionWindow window)
    Assert.Equal<RoomEvent list>([ ReactionWindowResolved window ], added closed resolved |> List.map _.Event)
    let w = (state resolved).ReactionWindows[window]
    Assert.Equal(ReactionLifecycle.Resolved, w.Status)
    Assert.Equal(Some ruling, w.Ruling)
    // Both intentions stay on record; the ruling, not arrival, decides, and
    // the GM applies it by hand, so nothing was spent or played automatically.
    Assert.Equal<SeatId list>([ ada; ben ], w.Intentions |> List.map fst)
    Assert.Equal(InHand ben, snd (state resolved).Cards[card])
    Assert.Equal(3, TableState.balance Presets.starter (state resolved).Characters[character] "resolve")
    // A late submission is told the ruling.
    match run resolved ada (SubmitReaction(window, Pass)) with
    | Error r -> Assert.Contains("Ben's card first", r.Explanation)
    | Ok _ -> failwith "accepted"
