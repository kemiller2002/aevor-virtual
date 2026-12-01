module Aevor.Table.Tests.ExperimentTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private dealt seats = step (started seats) gm (TriggerDraws(OpeningDeal, "o"))
let private hand events seat = TableState.hand seat (state events)
let private choiceOf events = (state events).Choices.Keys |> Seq.head
let private ruling events = (state events).Rulings.Keys |> Seq.head

// ---- choices (AV-024, AV-033, AV-041) ------------------------------------

[<Fact>]
let ``an optional effect is accepted once by the seat it is for (AV-033)`` () =
    let events = started [ ada; ben ]
    let raised = step events gm (RaiseChoice(OptionalEffect, "Take 1 damage to draw a card", None, Some ada))
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), (List.last raised).Audience)
    let id = choiceOf raised
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run raised ben (ResolveChoice(id, ChoiceAccepted))))
    let accepted = step raised ada (ResolveChoice(id, ChoiceAccepted))
    Assert.Equal(Some(ChoiceAccepted, ada), (state accepted).Choices[id].Resolution)
    // Reconnecting and tapping again cannot apply it twice.
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run accepted ada (ResolveChoice(id, ChoiceAccepted))))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run accepted ada (ResolveChoice(id, ChoiceDeclined))))

[<Fact>]
let ``a player may decline, and the GM may resolve for them`` () =
    let raised = step (started [ ada ]) gm (RaiseChoice(OptionalEffect, "x", None, Some ada))
    Assert.True((run raised ada (ResolveChoice(choiceOf raised, ChoiceDeclined))).IsOk)
    Assert.True((run raised gm (ResolveChoice(choiceOf raised, ChoiceDeclined))).IsOk)

[<Fact>]
let ``an unresolved outcome is settled only by the GM with a recorded ruling (AV-024)`` () =
    let events = step (started [ ada ]) ada (roll Table)
    let subject = (state events).Rolls.Keys |> Seq.head
    let raised = step events gm (RaiseChoice(UnresolvedOutcome, "Does the door give way?", Some subject, None))
    let id = choiceOf raised
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run raised ada (ResolveChoice(id, ChoiceAccepted))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run raised gm (ResolveChoice(id, ChoiceAccepted))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run raised gm (ResolveChoice(id, ChoiceRuled(RulingId "ghost")))))
    let ruled = step raised gm (RecordRuling "It gives way, noisily.")
    let settled = step ruled gm (ResolveChoice(id, ChoiceRuled(ruling ruled)))
    Assert.Equal(Some(ChoiceRuled(ruling ruled), gm), (state settled).Choices[id].Resolution)

[<Fact>]
let ``a proposed detail is accepted, amended or declined and the decision is attributed (AV-041)`` () =
    let events = started [ ada ]
    let proposed = step events ada (RaiseChoice(ProposedDetail, "The innkeeper owes Mara a favour", None, None))
    let id = choiceOf proposed
    Assert.Equal(Table, (List.last proposed).Audience)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run proposed ada (ResolveChoice(id, ChoiceAccepted))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run proposed gm (ResolveChoice(id, ChoiceAmended " "))))
    let amended = step proposed gm (ResolveChoice(id, ChoiceAmended "The innkeeper owes Mara a small favour"))
    Assert.Equal(Some(ChoiceAmended "The innkeeper owes Mara a small favour", gm), (state amended).Choices[id].Resolution)
    Assert.Contains(added proposed amended, fun (e: EventEnvelope) -> e.Audience = Table)

[<Fact>]
let ``raising a choice is checked`` () =
    let events = started [ ada; ben ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (RaiseChoice(OptionalEffect, "x", None, Some ada))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (RaiseChoice(UnresolvedOutcome, "x", None, None))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RaiseChoice(OptionalEffect, "x", None, None))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RaiseChoice(ProposedDetail, " ", None, None))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RaiseChoice(UnresolvedOutcome, "x", Some(RollId "ghost"), None))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RaiseChoice(OptionalEffect, "x", None, Some(SeatId "ghost")))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (ResolveChoice(ChoiceId "ghost", ChoiceAccepted))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step events gm PauseSession) gm (RaiseChoice(ProposedDetail, "x", None, None))))

// ---- rules transition (AV-015) -------------------------------------------

let private pausedWithCharacter () =
    let events = step (started [ ada ]) gm (AddCharacter("Mara", Some ada))
    step events gm PauseSession

[<Fact>]
let ``a transition at a pause boundary applies every migration together (AV-015)`` () =
    let paused = pausedWithCharacter ()
    let character = (state paused).Characters.Keys |> Seq.head
    let transitioned = step paused gm (TransitionRules tighter.Revision)
    let s = state transitioned
    Assert.Equal(Some tighter.Revision, s.Rules)
    // Resolve 3 is clamped to the new ceiling of 2 in the same command.
    Assert.Contains(added paused transitioned, fun (e: EventEnvelope) -> e.Event = ResourceAdjusted(character, "resolve", 3, 2))
    Assert.Equal(2, s.Characters[character].Resources["resolve"])

[<Fact>]
let ``a transition needs a pause, a later revision of the same package and a GM`` () =
    let paused = pausedWithCharacter ()
    let active = started [ ada ]
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run active gm (TransitionRules tighter.Revision)))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run paused ada (TransitionRules tighter.Revision)))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run paused gm (TransitionRules Presets.starterRevision)))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run paused gm (TransitionRules { Package = PackageId "other"; Revision = 2 })))

[<Fact>]
let ``a transition that would strand cards retains the original state (AV-015)`` () =
    let paused = step (dealt [ ada ]) gm PauseSession
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run paused gm (TransitionRules withoutCards.Revision)))
    Assert.Equal(Some Presets.starterRevision, (state paused).Rules)

[<Fact>]
let ``the preview lists the migrations without changing anything`` () =
    let paused = pausedWithCharacter ()
    let s = state paused
    let migrations = RulesTransition.preview s Presets.starter tighter
    Assert.Equal(1, migrations.Length)
    Assert.Equal(Some Presets.starterRevision, s.Rules)

// ---- conditions and objectives (AV-040) ----------------------------------

let private withCharacter () =
    let events = step (started [ ada; ben ]) gm (AddCharacter("Mara", Some ada))
    events, (state events).Characters.Keys |> Seq.head

[<Fact>]
let ``conditions are set and cleared by the owner or a GM (AV-040)`` () =
    let events, c = withCharacter ()
    let injured = step events ada (SetCondition(c, "injured", true, Lasting))
    Assert.True((state injured).Characters[c].Conditions.ContainsKey "injured")
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run injured ben (SetCondition(c, "injured", false, Lasting))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run injured ada (SetCondition(c, "injured", true, Lasting))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (SetCondition(c, "injured", false, Lasting))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (SetCondition(c, " ", true, Lasting))))
    Assert.False((state (step injured gm (SetCondition(c, "injured", false, Lasting)))).Characters[c].Conditions.ContainsKey "injured")

[<Fact>]
let ``temporary modifiers lapse at the end of the exchange or encounter (AV-040)`` () =
    let events, c = withCharacter ()
    let events = step events gm (StartEncounter "Ambush")
    let encounter = (state events).ActiveEncounter.Value
    let events = step events gm (AdvanceExchange encounter)
    let events = step events gm (SetCondition(c, "dazed", true, UntilEndOfExchange))
    let events = step events gm (SetCondition(c, "hunted", true, UntilEndOfEncounter))
    let events = step events gm (SetCondition(c, "scarred", true, Lasting))
    let next = step events gm (AdvanceExchange encounter)
    Assert.Equal<string list>([ "hunted"; "scarred" ], (state next).Characters[c].Conditions |> Map.keys |> List.ofSeq)
    let ended = step next gm (EndEncounter(encounter, "Escaped"))
    Assert.Equal<string list>([ "scarred" ], (state ended).Characters[c].Conditions |> Map.keys |> List.ofSeq)

[<Fact>]
let ``objectives are recorded and completed by the GM during an encounter (AV-040)`` () =
    let events = step (started [ ada ]) gm (StartEncounter "Heist")
    let encounter = (state events).ActiveEncounter.Value
    let one = step events gm (RecordObjective(encounter, "Reach the vault", false))
    let two = step one gm (RecordObjective(encounter, "Reach the vault", true))
    Assert.Equal(true, (state two).Encounters[encounter].Objectives["Reach the vault"])
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run two gm (RecordObjective(encounter, "Reach the vault", true))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (RecordObjective(encounter, "x", false))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RecordObjective(EncounterId "ghost", "x", false))))
    let ended = step events gm (EndEncounter(encounter, "done"))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run ended gm (RecordObjective(encounter, "late", false))))

// ---- card movement (AV-032) ----------------------------------------------

[<Fact>]
let ``a card played face down is visible only to its player and the GM until turned up (AV-032)`` () =
    let events = dealt [ ada; ben ]
    let card = (hand events ada).Head
    let down = step events ada (PlayCardFaceDown card)
    let delivered = added events down
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), (delivered |> List.find (fun e -> match e.Event with CardMoved _ -> true | _ -> false)).Audience)
    Assert.Equal(InPlay, snd (state down).Cards[card])
    Assert.True((state down).FaceDown.ContainsKey card)
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run down ben (TurnCardUp card)))
    let up = step down ada (TurnCardUp card)
    Assert.False((state up).FaceDown.ContainsKey card)
    Assert.Contains(added down up, fun (e: EventEnvelope) -> e.Audience = Table && (match e.Event with CardMoved _ -> true | _ -> false))
    Assert.Equal(RejectionCode.wrongSourceZone, refusalCode (run up ada (TurnCardUp card)))
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run events ben (PlayCardFaceDown card)))

[<Fact>]
let ``a card is removed temporarily and retrieved by the GM (AV-032)`` () =
    let events = dealt [ ada; ben ]
    let card = (hand events ada).Head
    let removed = step events ada (RemoveCard card)
    Assert.Equal(RemovedFromPlay, snd (state removed).Cards[card])
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run removed ada (RetrieveCard(card, ada))))
    let back = step removed gm (RetrieveCard(card, ben))
    Assert.Equal(InHand ben, snd (state back).Cards[card])
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run events ben (RemoveCard card)))
    Assert.Equal(RejectionCode.wrongSourceZone, refusalCode (run events gm (RetrieveCard(card, ada))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run removed gm (RetrieveCard(card, SeatId "ghost"))))

[<Fact>]
let ``a transfer changes ownership and visibility together (AV-032)`` () =
    let events = dealt [ ada; ben ]
    let card = (hand events ada).Head
    let moved = step events ada (TransferCard(card, ben))
    Assert.Equal(InHand ben, snd (state moved).Cards[card])
    Assert.Equal(SeatsAndGameMasters(set [ ada; ben ]), (List.last moved).Audience)
    Assert.Equal(RejectionCode.wrongOwner, refusalCode (run events ben (TransferCard(card, ada))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (TransferCard(card, ada))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (TransferCard(card, SeatId "ghost"))))
    Assert.True((run events gm (TransferCard(card, ben))).IsOk)
    let inPile = TableState.order (PileId "personal:ada") (state events) |> List.head
    Assert.Equal(RejectionCode.wrongSourceZone, refusalCode (run events gm (TransferCard(inPile, ben))))

[<Fact>]
let ``a transfer to a full hand is refused`` () =
    let events = dealt [ ada; ben ]
    let events = step (step events ben (DrawCards(None, PileId "personal", 1))) ben (DrawCards(None, PileId "personal", 1))
    Assert.Equal(5, (hand events ben).Length)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (TransferCard((hand events ada).Head, ben))))

[<Fact>]
let ``a card moves to a named pile that serves as a shared hand (AV-032)`` () =
    let events = step (startedOn sharedHand.Revision [ ada ]) gm (TriggerDraws(OpeningDeal, "o"))
    let card = (hand events ada).Head
    let moved = step events ada (MoveToPile(card, PileId "hand"))
    Assert.Equal(InPile(PileId "hand"), snd (state moved).Cards[card])
    Assert.Equal(Table, (List.last moved).Audience)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (MoveToPile(card, PileId "personal:ada"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (MoveToPile(card, PileId "ghost"))))

// ---- notebooks, recap, carry-over (AV-145, AV-146, AV-042) ---------------

[<Fact>]
let ``a notebook entry is private until its author shares it (AV-145)`` () =
    let events = started [ ada; ben ]
    let noted = step events ada (AddNotebookEntry("I think the butler did it", TheoryEntry, []))
    Assert.Equal(Seats(set [ ada ]), (List.last noted).Audience)
    let entry = (state noted).Notebook.Keys |> Seq.head
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run noted ben (ShareNotebookEntry(entry, Table))))
    let shared = step noted ada (ShareNotebookEntry(entry, Seats(set [ ada; ben ])))
    let delivered = (List.last shared)
    Assert.Equal(Seats(set [ ada; ben ]), delivered.Audience)
    (match delivered.Event with
     | NotebookEntryShared(_, author, _, kind, _, _) ->
         Assert.Equal(ada, author)
         Assert.Equal(TheoryEntry, kind)
     | _ -> failwith "wrong event")
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run shared ada (ShareNotebookEntry(entry, Seats(set [ ada ])))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run noted ada (ShareNotebookEntry(entry, ServerOnly))))

[<Fact>]
let ``a note links only evidence its author was given, and sharing grants no access to it (AV-145)`` () =
    let room = step (step (step [] gm (CreateRoom("n", Presets.starterRevision, None))) ada (ClaimSeat "Ada")) ben (ClaimSeat "Ben")
    let events = step room gm (LaunchScenario(Scenarios.starter.Ref, [ "first", ada; "second", ben ]))
    let telegram = HandoutId "telegram"
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (AddNotebookEntry("see telegram", NoteEntry, [ telegram ]))))
    let given = step events gm (RevealHandoutPortion(telegram, "front", Seats(set [ ada ])))
    let noted = step given ada (AddNotebookEntry("see telegram", NoteEntry, [ telegram ]))
    let entry = (state noted).Notebook.Keys |> Seq.head
    let shared = step noted ada (ShareNotebookEntry(entry, Table))
    // Ben now reads the note but was given no portion of the handout.
    Assert.Equal(Seats(set [ ada ]), (state shared).HandoutReveals[(telegram, "front")])
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run shared ben (AddNotebookEntry("copy", NoteEntry, [ telegram ]))))

[<Fact>]
let ``a notebook entry needs text and a known entry to share`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (AddNotebookEntry(" ", NoteEntry, []))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (ShareNotebookEntry(EntryId "ghost", Table))))

[<Fact>]
let ``the GM edits the shared recap and each player keeps private reminders (AV-146)`` () =
    let events = started [ ada; ben ]
    let recap = step events gm (UpdateRecap "The party left the station at dusk.")
    Assert.Equal("The party left the station at dusk.", (state recap).Recap)
    Assert.Equal(Table, (List.last recap).Audience)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (UpdateRecap "mine")))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (UpdateRecap " ")))
    let reminded = step (step events ada (SetReminder "Ask the porter")) ada (SetReminder "Find the key")
    Assert.Equal<string list>([ "Ask the porter"; "Find the key" ], (state reminded).Reminders[ada])
    Assert.False((state reminded).Reminders.ContainsKey ben)
    Assert.Equal(Seats(set [ ada ]), (List.last reminded).Audience)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (SetReminder " ")))

[<Fact>]
let ``carry-over previews what the next session starts with and saves it for the GM (AV-042)`` () =
    let events, c = withCharacter ()
    let events = step events ada (SetCondition(c, "scarred", true, Lasting))
    let events = step events ada (SetCondition(c, "dazed", true, UntilEndOfExchange))
    let events = step events gm (RaiseChoice(UnresolvedOutcome, "Who sent the telegram?", None, None))
    let preview = TableExtrasDecisions.carryPreview Presets.find (state events) [ c ] |> Result.defaultWith (fun (r: Refusal) -> failwith r.Explanation)
    Assert.Equal<string list>([ "scarred" ], preview.Characters.Head.Conditions)
    Assert.Equal<string list>([ "Who sent the telegram?" ], preview.Consequences)
    Assert.Equal<(string * int) list>([ "resolve", 3 ], preview.Characters.Head.Resources)
    let saved = step events gm (SaveCarryOver [ c ])
    Assert.Equal(GameMasters, (List.last saved).Audience)
    Assert.Equal(1, (state saved).CarryOvers.Length)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (SaveCarryOver [ c ])))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (SaveCarryOver [])))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (SaveCarryOver [ EntityId "ghost" ])))
