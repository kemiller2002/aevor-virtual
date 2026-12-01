module Aevor.Table.Tests.HandoffTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private coin = CardDefinitionId "universal-4"
let private rope = CardDefinitionId "universal-2"
let private lantern = CardDefinitionId "universal-1"

/// Room N: two players with a character each, a started session.
let private roomN () =
    let events = startedOn itemful.Revision [ ada; ben ]
    let events = step events gm (AddCharacter("Mara", Some ada))
    let events = step events gm (AddCharacter("Tomas", Some ben))
    let s = state events
    let by seat = s.Characters.Values |> Seq.find (fun c -> c.Owner = Some seat) |> _.Id
    events, by ada, by ben

/// Brings units to a character as the drop feature's GrantPossession does (the event is the contract).
let private grant events entity card quantity condition =
    let (CardDefinitionId c) = card
    let id = ItemId $"item-{c}-{(state events).Items.Count}"
    let fact = { Item = id; Definition = card; Quantity = quantity; Condition = condition }
    appendEvents events gm [ SeatsAndGameMasters(set [ ada ]), PossessionGranted(fact, entity) ], id

let private committed events =
    (state events).Handoffs.Values |> Seq.exactlyOne |> _.Handoff

let private commit events entities =
    let after = step events gm (CommitHandoff entities)
    after, committed after

/// Room N+1 under `revision`, initialized from the handoff as the host would.
let private roomN1 (revision: PackageRevision) (handoff: Handoff) =
    let created = step [] gm (CreateRoom("Night two", revision, None))
    step created gm (InitializeFromHandoff handoff), created

let private units events id holder = ItemLedger.units (state events).Items[id] holder

[<Fact>]
let ``confirming a handoff records the campaign, the continuing characters and their items with identity, quantity, owner, condition and visibility (AV-042)`` () =
    let events, a, b = roomN ()
    let withRope, unique = grant events a rope 1 (Some "worn")
    let stacked, stack = grant withRope a coin 5 None
    let after, handoff = commit stacked [ a; b ]
    let confirmed = added stacked after |> List.exactlyOne
    Assert.Equal(GameMasters, confirmed.Audience)
    Assert.Equal(CampaignId "room-1", handoff.Campaign)
    Assert.Equal(room, handoff.Source)
    Assert.Equal(itemful.Revision, handoff.Rules)
    let mara = handoff.Characters |> List.find (fun c -> c.Character = a)
    Assert.Equal(Some ada, mara.Owner)
    Assert.Equal(Some $"{ada}", mara.OwnerName)
    let carriedRope = mara.Items |> List.find (fun i -> i.Fact.Item = unique)
    Assert.Equal({ Item = unique; Definition = rope; Quantity = 1; Condition = Some "worn" }, carriedRope.Fact)
    Assert.Equal(OwnerAndGameMasters, carriedRope.Visibility)
    Assert.Equal(5, (mara.Items |> List.find (fun i -> i.Fact.Item = stack)).Fact.Quantity)
    Assert.Empty((handoff.Characters |> List.find (fun c -> c.Character = b)).Items)
    accounted after [ unique, 1; stack, 5 ]

[<Fact>]
let ``only a game master confirms, of real characters, once the session has started, and never from a blind playtest (AV-042)`` () =
    let events, a, _ = roomN ()
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (CommitHandoff [ a ])))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (CommitHandoff [])))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (CommitHandoff [ EntityId "ghost" ])))
    let withCreature = step events gm (AddCreature("Wolf", []))
    let wolf = (state withCreature).Characters.Values |> Seq.find (fun c -> c.Name = "Wolf") |> _.Id
    // A creature without capabilities is still a character entity; groups are refused by id.
    let grouped = step withCreature gm (FormGroup("Pack", [ wolf ], []))
    let pack = (state grouped).Groups.Keys |> Seq.head
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run grouped gm (CommitHandoff [ pack ])))
    let blind = step events gm (DeclareBlindPlaytest "packet-1")
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run blind gm (CommitHandoff [ a ])))
    let notStarted = step [] gm (CreateRoom("Early", itemful.Revision, None))
    Assert.True((run notStarted gm (CommitHandoff [ a ])) |> Result.isError)

[<Fact>]
let ``a partial stack is carried as what is held, and a unit left in the scene is not carried unless recovered (AV-042)`` () =
    let events, a, _ = roomN ()
    let stacked, stack = grant events a coin 5 None
    let dropped = appendEvents stacked ada [ Table, PossessionDropped({ Item = stack; Definition = coin; Quantity = 2; Condition = None }, a, ada, None) ]
    let _, handoff = commit dropped [ a ]
    Assert.Equal(3, (handoff.Characters.Head.Items |> List.exactlyOne).Fact.Quantity)
    // Recovered, the same units come back into the next handoff.
    let recovered = appendEvents dropped gm [ Table, PossessionRecovered({ Item = stack; Definition = coin; Quantity = 2; Condition = None }, a, gm) ]
    let _, again = commit recovered [ a ]
    Assert.Equal(5, (again.Characters.Head.Items |> List.exactlyOne).Fact.Quantity)
    // An item wholly dropped is carried by nobody.
    let single, one = grant events a rope 1 None
    let gone = appendEvents single ada [ Table, PossessionDropped({ Item = one; Definition = rope; Quantity = 1; Condition = None }, a, ada, None) ]
    let _, empty = commit gone [ a ]
    Assert.Empty empty.Characters.Head.Items
    accounted gone [ one, 1 ]

[<Fact>]
let ``an unowned character's items stay with the game masters when carried (AV-042, AV-061)`` () =
    let events, _, _ = roomN ()
    let npc = step events gm (AddCharacter("Ferryman", None))
    let ferry = (state npc).Characters.Values |> Seq.find (fun c -> c.Owner.IsNone) |> _.Id
    let held, _ = grant npc ferry coin 1 None
    let _, handoff = commit held [ ferry ]
    Assert.Equal(GameMastersOnly, (handoff.Characters.Head.Items |> List.exactlyOne).Visibility)

[<Fact>]
let ``the next room is initialized once from the handoff: same characters, same items, same quantities, no controller yet (AV-042)`` () =
    let events, a, b = roomN ()
    let withRope, unique = grant events a rope 1 (Some "worn")
    let stacked, stack = grant withRope a coin 5 None
    let _, handoff = commit stacked [ a; b ]
    let next, created = roomN1 itemful.Revision handoff
    let init = added created next |> List.find (fun e -> match e.Event with RoomInitializedFromHandoff _ -> true | _ -> false)
    Assert.Equal(GameMasters, init.Audience)
    // The characters are announced to the table first, under the same ids.
    let announced = added created next |> List.choose (fun e -> match e.Event with CharacterAdded(id, _, None) -> Some(id, e.Audience) | _ -> None)
    Assert.Equal<(EntityId * Audience) list>([ a, Table; b, Table ], announced)
    let s = state next
    Assert.Equal(Some(CampaignId "room-1"), s.Campaign)
    Assert.Equal(Some(handoff.Id, room), s.InitializedFrom)
    Assert.Equal<Set<EntityId>>(set [ a; b ], s.Characters.Keys |> Set.ofSeq)
    Assert.Equal(None, s.Characters[a].Owner)
    Assert.Equal(1, units next unique (HeldBy a))
    Assert.Equal(5, units next stack (HeldBy a))
    Assert.Equal(Some "worn", s.Items[unique].Condition)
    Assert.Equal(CarriedFrom handoff.Id, s.Items[stack].Origin)
    accounted next [ unique, 1; stack, 5 ]
    // Initializing again, under any command id, is refused and adds nothing.
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run next gm (InitializeFromHandoff handoff)))
    accounted next [ unique, 1; stack, 5 ]

[<Fact>]
let ``resuming a room and recovering a seat never grant an item twice (AV-042, AV-005)`` () =
    let events, a, _ = roomN ()
    let stacked, stack = grant events a coin 4 None
    let _, handoff = commit stacked [ a ]
    let next, _ = roomN1 itemful.Revision handoff
    let seated = step next ada (ClaimSeat "Ada") |> fun e -> step e gm StartSession
    let before = units seated stack (HeldBy a)
    let paused = step (step (step seated gm PauseSession) gm ResumeSession) gm PauseSession |> fun e -> step e gm ResumeSession
    let recovered = step paused gm (RecoverSeat ada)
    Assert.Equal(before, units recovered stack (HeldBy a))
    Assert.Equal(4, (state recovered).Items[stack].Issued)
    accounted recovered [ stack, 4 ]

[<Fact>]
let ``a fresh room outside the campaign has no carried items and its own campaign (AV-042)`` () =
    let fresh = step [] gm (CreateRoom("Another table", itemful.Revision, None))
    let s = state fresh
    Assert.Empty s.Items
    Assert.Equal(None, s.Campaign)
    Assert.Equal(None, s.InitializedFrom)
    let started = step (step fresh ada (ClaimSeat "Ada")) gm StartSession
    let withCharacter = step started gm (AddCharacter("Mara", Some ada))
    let id = (state withCharacter).Characters.Keys |> Seq.head
    let _, handoff = commit withCharacter [ id ]
    // Its handoff belongs to its own campaign, never the one that was carried on elsewhere.
    Assert.Equal(CampaignId "room-1", handoff.Campaign)
    Assert.Empty(handoff.Characters.Head.Items)

[<Fact>]
let ``a handoff is claimed by one room only; the same room may be named again (AV-042)`` () =
    let events, a, _ = roomN ()
    let events, handoff = commit events [ a ]
    let claimed = step events gm (ClaimHandoff(handoff.Id, RoomId "next-1"))
    Assert.Equal(Some(RoomId "next-1"), (state claimed).Handoffs[handoff.Id].ClaimedBy)
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run claimed gm (ClaimHandoff(handoff.Id, RoomId "next-2"))))
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run events gm (ClaimHandoff(HandoffId "nope", RoomId "next-1"))))
    Assert.Equal(RejectionCode.handoffUnavailable, refusalCode (run events gm (ClaimHandoff(handoff.Id, room))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (ClaimHandoff(handoff.Id, RoomId "next-1"))))

[<Fact>]
let ``a carried card the next package lacks is reported and held for a recorded ruling, never lost (AV-042, DF-AEVOR-2026-0017)`` () =
    let events, a, _ = roomN ()
    let withLantern, lamp = grant events a lantern 2 None
    let stacked, stack = grant withLantern a coin 3 None
    let _, handoff = commit stacked [ a ]
    // starter revision 3 defines none of the universal cards.
    let next, created = roomN1 withoutCards.Revision handoff
    let init = added created next |> List.find (fun e -> match e.Event with RoomInitializedFromHandoff _ -> true | _ -> false)

    match init.Event with
    | RoomInitializedFromHandoff i ->
        Assert.Equal(2, i.Withheld.Length)
        Assert.All(i.Withheld, fun w -> Assert.NotEmpty w.Reason)
        Assert.Empty(i.Characters.Head.Items)
    | other -> failwith $"{other}"

    Assert.Equal(2, units next lamp (AwaitingRuling a))
    Assert.Empty((state next).Characters[a].Possessions)
    accounted next [ lamp, 2; stack, 3 ]
    // The game master rules: out of play, with the reason on record.
    let retired = step next gm (RuleOnHeldPossession(lamp, RetireHeldItem "The lantern was withdrawn in this revision."))
    Assert.Equal(2, units retired lamp Retired)
    Assert.Contains((state retired).Rulings.Values, fun text -> text.Contains "out of play")
    accounted retired [ lamp, 2; stack, 3 ]
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run retired gm (RuleOnHeldPossession(lamp, RetireHeldItem "again"))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run next ada (RuleOnHeldPossession(lamp, RetireHeldItem "mine"))))

[<Fact>]
let ``a substitute card must exist in the new package and returns the item to its character (AV-042)`` () =
    let events, a, _ = roomN ()
    let withLantern, lamp = grant events a lantern 1 None
    let _, handoff = commit withLantern [ a ]
    let next, _ = roomN1 withoutCards.Revision handoff
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run next gm (RuleOnHeldPossession(lamp, SubstituteHeldItem(CardDefinitionId "nothing", "x")))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run next gm (RuleOnHeldPossession(lamp, RetireHeldItem " "))))
    let encounter = CardDefinitionId "encounter-1"
    let swapped = step next gm (RuleOnHeldPossession(lamp, SubstituteHeldItem(encounter, "closest card")))
    Assert.Equal(1, units swapped lamp (HeldBy a))
    Assert.Equal(encounter, (state swapped).Items[lamp].Definition)
    Assert.Equal<CardDefinitionId list>([ encounter ], (state swapped).Characters[a].Possessions)
    accounted swapped [ lamp, 1 ]

[<Fact>]
let ``a seat given a restored character is shown what it holds, but not what is kept for the game masters (AV-042, AV-061)`` () =
    let events, a, _ = roomN ()
    let stacked, stack = grant events a coin 2 None
    let _, handoff = commit stacked [ a ]
    let next, _ = roomN1 itemful.Revision handoff
    let seated = step next ada (ClaimSeat "Ada")
    let started = step seated gm StartSession
    let given = step started gm (ChangeController(a, ada))
    let disclosure = added started given |> List.find (fun e -> match e.Event with PossessionsDisclosed _ -> true | _ -> false)
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), disclosure.Audience)
    match disclosure.Event with
    | PossessionsDisclosed(entity, facts) ->
        Assert.Equal(a, entity)
        Assert.Equal<ItemId list>([ stack ], facts |> List.map _.Item)
    | other -> failwith $"{other}"
    // A game-master-only item is not disclosed.
    let secret = { handoff with Characters = handoff.Characters |> List.map (fun c -> { c with Items = c.Items |> List.map (fun i -> { i with Visibility = GameMastersOnly }) }) }
    let next2, _ = roomN1 itemful.Revision secret
    let started2 = step (step next2 ada (ClaimSeat "Ada")) gm StartSession
    let given2 = step started2 gm (ChangeController(a, ada))
    Assert.DoesNotContain(added started2 given2, fun e -> match e.Event with PossessionsDisclosed _ -> true | _ -> false)
