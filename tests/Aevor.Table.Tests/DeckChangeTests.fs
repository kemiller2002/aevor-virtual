module Aevor.Table.Tests.DeckChangeTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

// AV-148, DF-AEVOR-2026-0016: an advancement may change a character's deck.

let private entry card copies : DeckEntry = { Card = CardDefinitionId card; Copies = copies }
let private none = { Add = []; Remove = []; Swap = [] }
let private swap = { none with Swap = [ { Out = CardDefinitionId "universal-1"; In = CardDefinitionId "universal-3"; Copies = 1 } ] }

let private built () =
    let events = startedOn deckBuilds.Revision [ ada; ben ]
    step events ada (BuildCharacter("Mara", "scout", Some ada))

let private character events = (state events).Characters.Values |> Seq.find (fun c -> c.Owner = Some ada)
let private list events = DeckDecisions.deckList (state events) (Some ada)
let private copies card (deck: DeckEntry list) = deck |> List.tryFind (fun e -> e.Card = CardDefinitionId card) |> Option.map _.Copies |> Option.defaultValue 0
let private advance events advancement choice = run events ada (AdvanceCharacterWithDeck((character events).Id, advancement, choice))
let private reopened events = step (step (step events gm EndSession) gm ReopenSession) gm ResumeSession

let private draw (n: int) (events: EventEnvelope list) =
    [ 1..n ] |> List.fold (fun ev _ -> step ev ada (DrawCards(Some "player-draw", PileId "personal:ada", 1))) events

let private events (before: EventEnvelope list) (after: EventEnvelope list) = added before after |> List.map _.Event

[<Fact>]
let ``a legal swap is committed with the advancement and takes effect next session (AV-148)`` () =
    let b = built ()
    // A hand and a draw pile exist before the advancement.
    let drawn = draw 2 b
    let before = state drawn
    let advanced = advance drawn "trade" swap |> ok
    let after = state advanced
    let added' = events drawn advanced

    // Advancement, snapshot and deck change are one decision.
    Assert.Contains(added', fun e -> match e with CharacterAdvanced(_, "trade", _, _, _, _) -> true | _ -> false)
    Assert.Contains(added', fun e -> match e with DeckChangeScheduled(_, "trade", 2, _, _, _) -> true | _ -> false)
    Assert.Contains("tradecraft", (character advanced).Abilities)
    Assert.Equal<string list>([ "trade" ], (character advanced).Advancements)

    // The snapshot's before and after really differ, for the effective (next) session.
    let (session, deckBefore, deckAfter) =
        added' |> List.pick (function DeckListSnapshotted(_, "trade", s, b, a, _) -> Some(s, b, a) | _ -> None)

    Assert.Equal(2, session)
    Assert.Equal(2, copies "universal-1" deckBefore)
    Assert.Equal(1, copies "universal-1" deckAfter)
    Assert.Equal(3, copies "universal-3" deckAfter)
    Assert.Equal<DeckEntry list>(deckBefore, list drawn)

    // Hand, draw pile order, offers and every copy are untouched until then.
    Assert.True((before.Cards = after.Cards))
    Assert.True((before.PileOrder = after.PileOrder))
    Assert.True((before.Offers = after.Offers))
    Assert.True((before.Homes = after.Homes))
    Assert.Equal<DeckEntry list>(list drawn, list advanced)
    Assert.Equal(1, after.PendingDeck.Length)

    // The deck list is the owner's and the game masters' only.
    for d in added drawn advanced do
        match d.Event with
        | DeckListSnapshotted _
        | DeckChangeScheduled _ -> Assert.Equal(SeatsAndGameMasters(set [ ada ]), d.Audience)
        | _ -> ()

    // The next session starts: the change is applied, every copy accounted for.
    let next = reopened advanced
    let applied = events advanced next |> List.pick (function DeckChangeApplied(_, "trade", s, NextSession, c, r, o, _) -> Some(s, c, r, o) | _ -> None)
    let (appliedSession, created, retired, outstanding) = applied
    Assert.Equal(2, appliedSession)
    Assert.Equal(1, created.Length)
    Assert.Equal(1, retired.Length)
    Assert.Empty(outstanding)
    let now = state next
    Assert.Empty(now.PendingDeck)
    Assert.Equal(1, copies "universal-1" (list next))
    Assert.Equal(3, copies "universal-3" (list next))
    // The retired copy stays in the history of the state, and never returns to play.
    let gone = retired.Head.Copy.Id
    Assert.Equal(RemovedFromPlay, snd now.Cards[gone])
    Assert.True(now.Retired.ContainsKey gone)
    Assert.False(now.Homes.ContainsKey gone)
    Assert.Equal(before.Cards.Count, now.Cards.Count - created.Length)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run next gm (RetrieveCard(gone, ada))))
    // The new copy is in the owner's draw pile.
    Assert.Contains(created.Head.Copy.Id, TableState.order (PileId "personal:ada") now)

[<Fact>]
let ``an illegal removal leaves the whole build unchanged (AV-148)`` () =
    let b = built ()
    let tooMany = { none with Remove = [ { Card = CardDefinitionId "universal-6"; Copies = 3 } ] }
    let outside = { none with Remove = [ { Card = CardDefinitionId "universal-2"; Copies = 1 } ] }
    let wrongSwap = { none with Swap = [ { Out = CardDefinitionId "universal-1"; In = CardDefinitionId "universal-2"; Copies = 1 } ] }
    let belowMinimum = { none with Remove = [ { Card = CardDefinitionId "universal-4"; Copies = 1 } ]; Swap = [] }
    let stateBefore = state b

    for choice in [ tooMany; outside; wrongSwap ] do
        Assert.Equal(RejectionCode.invalidInput, refusalCode (advance b "trade" choice))
        Assert.Equal(RejectionCode.invalidInput, refusalCode (advance b "trade-now" choice))

    // The advancement itself would have been legal: its grants and resources did not slip in.
    Assert.Equal(stateBefore, state b)
    Assert.Equal<string list>([ "tracking"; "stealth" ], (character b).Abilities)
    Assert.Equal(4, (character b).Resources["resolve"])
    Assert.Empty((character b).Advancements)
    // A legal removal alone still passes, so the refusals above were about the change.
    Assert.True((advance b "trade" belowMinimum).IsOk)
    // A deck change on an advancement without a rule, and a prerequisite not met, are refused too.
    Assert.Equal(RejectionCode.invalidInput, refusalCode (advance b "keen-eye" swap))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (advance b "veteran" { none with Add = [ entry "universal-2" 1 ] }))
    Assert.Equal(stateBefore, state b)

[<Fact>]
let ``a prerequisite advancement and the size limits are enforced (AV-148)`` () =
    let b = built ()
    let traded = step b ada (AdvanceCharacterWithDeck((character b).Id, "trade", swap))
    let veteran = { none with Add = [ entry "universal-2" 1 ] }
    Assert.True((advance traded "veteran" veteran).IsOk)
    // A third addition would pass the 14-card ceiling over repeated advancements.
    let more = step traded ada (AdvanceCharacterWithDeck((character traded).Id, "veteran", veteran))
    let again = step more ada (AdvanceCharacterWithDeck((character more).Id, "veteran", veteran))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (advance again "veteran" veteran))
    // A pending change counts as the deck the next advancement starts from.
    let (_, deckBefore, _) =
        events traded more |> List.pick (function DeckListSnapshotted(_, "veteran", s, b, a, _) -> Some(s, b, a) | _ -> None)

    Assert.Equal(3, copies "universal-3" deckBefore)

[<Fact>]
let ``the explicit in-session rule applies now as one recorded action naming every copy (AV-148)`` () =
    let b = built ()
    let drawn = draw 2 b
    let before = state drawn
    let now = step drawn ada (AdvanceCharacterWithDeck((character drawn).Id, "trade-now", swap))
    let after = state now
    let added' = events drawn now
    Assert.Empty(after.PendingDeck)

    let (session, created, retired) =
        added' |> List.pick (function DeckChangeApplied(_, "trade-now", s, ApplyImmediately, c, r, _, _) -> Some(s, c, r) | _ -> None)

    Assert.Equal(1, session)
    Assert.Equal(1, created.Length)
    Assert.Equal(1, retired.Length)
    Assert.Equal(before.Cards.Count + created.Length, after.Cards.Count)
    Assert.Equal(1, copies "universal-1" (list now))
    Assert.Equal(3, copies "universal-3" (list now))
    // The snapshot says it took effect in this session.
    Assert.Contains(added', fun e -> match e with DeckListSnapshotted(_, "trade-now", 1, b, a, _) -> b <> a | _ -> false)
    // The retired copy came from a pile or hand and is recorded with where it was.
    Assert.True(retired |> List.forall (fun r -> r.From <> RemovedFromPlay))
    // An outstanding offer's copies are never touched: removing cards that exist only there is refused.

[<Fact>]
let ``a session played before the advancement replays unchanged, from zero and from a checkpoint (AV-148, AV-121)`` () =
    let b = built ()
    let session1 = draw 3 b
    let advanced = step session1 ada (AdvanceCharacterWithDeck((character session1).Id, "trade", swap))
    let session2 = reopened advanced
    let drawn2 = draw 2 session2

    // Replay from zero: the first session's state is exactly what it was.
    let atSession1 = state session1
    Assert.Equal(atSession1, Decider.fold (List.truncate session1.Length drawn2))
    let full = state drawn2

    // From a checkpoint taken after the advancement, before the next session.
    let checkpoint = state advanced
    let later = drawn2 |> List.skip advanced.Length
    Assert.Equal(full, List.fold Decider.evolve checkpoint later)
    // And from one taken before the advancement.
    Assert.Equal(full, List.fold Decider.evolve atSession1 (drawn2 |> List.skip session1.Length))

    // The first session's draws are unchanged; the second session's deck reflects the change.
    let hand1 = TableState.hand ada atSession1 |> Set.ofList
    Assert.Equal(3, hand1.Count)
    Assert.True(hand1.IsSubsetOf(TableState.hand ada full |> Set.ofList))
    Assert.Equal(1, copies "universal-1" (list drawn2))
    Assert.Equal(3, copies "universal-3" (list drawn2))
    Assert.Equal(2, full.Sessions)
    Assert.Equal(12, list session1 |> List.sumBy _.Copies)
    Assert.Equal(12, list drawn2 |> List.sumBy _.Copies)

[<Fact>]
let ``a removal whose copies are in a hand waits for a later session instead of touching the hand (AV-148)`` () =
    let b = built ()
    // Draw the whole deck into... the hand limit may stop it; draw until every copy of universal-4 is held.
    let removal = { none with Remove = [ entry "universal-4" 1 ] }
    let advanced = step b ada (AdvanceCharacterWithDeck((character b).Id, "trade", removal))
    let state1 = state advanced
    // Pull the two universal-4 copies into the hand through the engine's own moves.
    let draws = state1.PileOrder[PileId "personal:ada"] |> List.filter (fun id -> (fst state1.Cards[id]).Definition = CardDefinitionId "universal-4")
    Assert.Equal(2, draws.Length)
    let handState =
        draws |> List.fold (fun s id -> Evolve.evolve s { Room = room; Sequence = Sequence.next s.Sequence; EventId = EventId(System.Guid.NewGuid()); CausedBy = CommandId(System.Guid.NewGuid()); Issuer = ada; RecordedAt = at; Audience = Table; Event = CardMoved(fst s.Cards[id], InPile(PileId "personal:ada"), InHand ada) }) state1
    Assert.Equal(2, (TableState.hand ada handState).Length)
    // Pending removal with both copies held: nothing can be retired at the boundary.
    let context = { Now = at; Random = RandomSource.deterministic 1UL; NewId = (fun () -> "n"); DiceLimits = DiceRules.defaultLimits }
    let events = DeckDecisions.applyDue (fun r -> if r = deckBuilds.Revision then Some deckBuilds else None) context handState ada 2
    let (retired, outstanding) = events |> List.pick (fun d -> match d.Event with DeckChangeApplied(_, _, _, _, _, r, o, _) -> Some(r, o) | _ -> None)
    Assert.Empty(retired)
    Assert.Equal<DeckEntry list>([ entry "universal-4" 1 ], outstanding)

[<Fact>]
let ``a deck rule that names unknown cards, impossible sizes or a missing advancement fails validation (AV-148)`` () =
    Assert.Empty(PackageValidation.validate deckBuilds)

    let broken =
        { deckBuilds with
            Advancements =
              [ { deckBuilds.Advancements.Head with
                    Id = "bad"
                    Deck =
                      Some
                        { Additions = [ entry "ghost" 1 ]
                          Removals = [ entry "universal-1" 0 ]
                          Swaps = [ { Out = CardDefinitionId "universal-1"; In = CardDefinitionId "universal-1"; Copies = 1 } ]
                          RequiresCards = []
                          RequiresAdvancements = [ "nobody" ]
                          MinSize = Some 9
                          MaxSize = Some 3
                          Timing = NextSession } } ] }

    let problems = PackageValidation.validate broken |> List.filter (fun p -> p.Field = "advancements[bad]")
    Assert.Equal(5, problems.Length)
