module Aevor.Table.Tests.EncounterCharacterTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private withCharacter () =
    let events = started [ ada; ben ]
    let events = step events gm (AddCharacter("Mara", Some ada))
    events, (state events).Characters |> Map.toList |> List.head |> fst

[<Fact>]
let ``the GM starts an encounter and its start-of-encounter rule reveals the card (AV-036)`` () =
    let events = started [ ada ]
    let started' = step events gm (StartEncounter "Ambush")
    let s = state started'
    let encounter = s.Encounters[s.ActiveEncounter.Value]
    Assert.Equal("Ambush", encounter.Name)
    Assert.True(encounter.Card.IsSome)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (StartEncounter "Nope")))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (StartEncounter " ")))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run started' gm (StartEncounter "Second")))

[<Fact>]
let ``advancing exchanges deals the start-of-exchange refill once per exchange (AV-107)`` () =
    let events = step (started [ ada; ben ]) gm (StartEncounter "Ambush")
    let encounter = (state events).ActiveEncounter.Value
    let one = step events gm (AdvanceExchange encounter)
    Assert.Equal(1, (state one).Encounters[encounter].Exchanges)
    Assert.Equal(3, (TableState.hand ada (state one)).Length)
    let two = step one gm (AdvanceExchange encounter)
    Assert.Equal(2, (state two).Encounters[encounter].Exchanges)
    Assert.Equal(3, (TableState.hand ada (state two)).Length)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (AdvanceExchange encounter)))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (AdvanceExchange(EncounterId "ghost"))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step events gm PauseSession) gm (AdvanceExchange encounter)))

[<Fact>]
let ``ending records the outcome, closes the encounter and allows a new one`` () =
    let events = step (started [ ada ]) gm (StartEncounter "Ambush")
    let encounter = (state events).ActiveEncounter.Value
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (EndEncounter(encounter, " "))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (EndEncounter(encounter, "won"))))
    let ended = step events gm (EndEncounter(encounter, "The ambush is foiled"))
    Assert.Equal(Some "The ambush is foiled", (state ended).Encounters[encounter].Outcome)
    Assert.Equal(None, (state ended).ActiveEncounter)
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run ended gm (AdvanceExchange encounter)))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run ended gm (EndEncounter(encounter, "again"))))
    Assert.True((run ended gm (StartEncounter "Next")).IsOk)

[<Fact>]
let ``an owner spends their resource legally and sees the balance change (AV-034, AV-035)`` () =
    let events, character = withCharacter ()
    let spent = step events ada (AdjustResource(character, "resolve", -1))
    Assert.Contains(added events spent, fun e -> e.Event = ResourceAdjusted(character, "resolve", 3, 2))
    Assert.Equal(2, (state spent).Characters[character].Resources["resolve"])
    let again = step spent ada (AdjustResource(character, "resolve", -2))
    Assert.Equal(0, (state again).Characters[character].Resources["resolve"])

[<Fact>]
let ``illegal spends are refused with a reason (AV-035)`` () =
    let events, character = withCharacter ()
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (AdjustResource(character, "resolve", -4))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (AdjustResource(character, "resolve", 3))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (AdjustResource(character, "resolve", 0))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (AdjustResource(character, "grit", -1))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (AdjustResource(EntityId "ghost", "resolve", -1))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ben (AdjustResource(character, "resolve", -1))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step events gm PauseSession) ada (AdjustResource(character, "resolve", -1))))

[<Fact>]
let ``a GM may adjust any character within the package range (authorized exception)`` () =
    let events, character = withCharacter ()
    Assert.True((run events gm (AdjustResource(character, "resolve", -3))).IsOk)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (AdjustResource(character, "resolve", 4))))

[<Fact>]
let ``characters are added by the GM or for the player's own seat`` () =
    let events = started [ ada; ben ]
    Assert.True((run events ada (AddCharacter("Mara", Some ada))).IsOk)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (AddCharacter("Imposter", Some ben))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (AddCharacter("Npc", None))))
    Assert.True((run events gm (AddCharacter("Npc", None))).IsOk)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (AddCharacter(" ", None))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (AddCharacter("Ghost", Some(SeatId "ghost")))))

[<Fact>]
let ``a ruling is recorded as data and only a GM records it (AV-011)`` () =
    let events = started [ ada ]
    let ruled = step events gm (RecordRuling "The door holds.")
    Assert.Equal(1, (state ruled).Rulings.Count)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (RecordRuling "mine")))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RecordRuling " ")))

[<Fact>]
let ``a correction is a linked event and says when a secret was already disclosed (AV-050)`` () =
    let events = started [ ada ]
    let events = step events gm (roll Table)
    let events = step events gm (roll GameMasters)
    let rolls = events |> List.filter (fun (e: EventEnvelope) -> match e.Event with DiceRolled _ -> true | _ -> false)
    let publicRoll, secretRoll = rolls[0], rolls[1]
    let publicFix = step events gm (CorrectEvent(publicRoll.EventId, "Wrong modifier"))
    Assert.Contains(added events publicFix, fun e -> e.Event = EventCorrected(publicRoll.EventId, "Wrong modifier", true))
    let secretFix = step events gm (CorrectEvent(secretRoll.EventId, "Typo"))
    Assert.Contains(added events secretFix, fun e -> e.Event = EventCorrected(secretRoll.EventId, "Typo", false))
    Assert.Equal(GameMasters, (List.last secretFix).Audience)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (CorrectEvent(publicRoll.EventId, "x"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (CorrectEvent(EventId System.Guid.Empty, "x"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (CorrectEvent(publicRoll.EventId, " "))))
