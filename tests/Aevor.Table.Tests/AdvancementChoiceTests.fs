module Aevor.Table.Tests.AdvancementChoiceTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

// AV-148, owner decision 16 (DF-AEVOR-2026-0016 v1.1.0): advancement choices.

let private none = { Add = []; Remove = []; Swap = [] }

let private table () =
    let events = startedOn choices.Revision [ ada; ben ]
    let events = step events ada (BuildCharacter("Mara", "scout", Some ada))
    step events ben (BuildCharacter("Wren", "drifter", Some ben))

let private of' events seat = (state events).Characters.Values |> Seq.find (fun c -> c.Owner = Some seat)
let private choose events seat advancement = run events seat (AdvanceCharacterWithDeck((of' events seat).Id, advancement, none))
let private kinds before after = added before after |> List.map _.Event

[<Fact>]
let ``an occupational option is open to that occupation only (AV-148, decision 16)`` () =
    let t = table ()
    Assert.True((choose t ada "scout-lore").IsOk)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (choose t ben "scout-lore"))
    Assert.Contains("lore", (of' (step t ada (AdvanceCharacterWithDeck((of' t ada).Id, "scout-lore", none))) ada).Abilities)

[<Fact>]
let ``an earned option is open across occupations, and a higher one waits until it is earned (AV-148, decision 16)`` () =
    let t = table ()
    // Four Resolve, earned by both occupations, unlocks "insight" for each.
    Assert.True((choose t ada "insight").IsOk)
    Assert.True((choose t ben "insight").IsOk)
    // Five is not yet earned by either.
    Assert.Equal(RejectionCode.invalidInput, refusalCode (choose t ada "deep-insight"))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (choose t ben "deep-insight"))
    // Ada earns a point of Resolve with her own occupation's advancement; the drifter has no such path.
    let raised = step t gm (AdjustResource((of' t ada).Id, "resolve", 1))
    Assert.True((choose raised ada "deep-insight").IsOk)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (choose raised ben "deep-insight"))

[<Fact>]
let ``a player may advance only her own character (AV-148, decision 16)`` () =
    let t = table ()
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run t ben (AdvanceCharacterWithDeck((of' t ada).Id, "insight", none))))

[<Fact>]
let ``an advancement the package makes wait is recorded as a request and changes nothing (AV-148, decision 16)`` () =
    let t = table ()
    let before = state t
    let requested = choose t ada "sanctioned" |> ok
    let after = state requested
    let e = kinds t requested
    Assert.Equal(1, e.Length)
    Assert.True(match e.Head with AdvancementRequested(_, _, "sanctioned", _, s) -> s = ada | _ -> false)
    Assert.Equal(1, after.PendingAdvancements.Length)
    Assert.True((before.Characters = after.Characters))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (choose requested ada "sanctioned"))

[<Fact>]
let ``a game master approves a request: it applies like a chosen advancement and the decision is recorded (AV-148, decision 16)`` () =
    let t = table ()
    let requested = choose t ada "sanctioned" |> ok
    let id = (state requested).PendingAdvancements.Head.Id
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run requested ada (ApproveAdvancement id)))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run requested gm (ApproveAdvancement(AdvancementRequestId "nope"))))
    let approved = step requested gm (ApproveAdvancement id)
    Assert.Contains("rank", (of' approved ada).Abilities)
    Assert.Equal<string list>([ "sanctioned" ], (of' approved ada).Advancements)
    Assert.Empty((state approved).PendingAdvancements)
    let e = kinds requested approved
    Assert.Contains(e, fun x -> match x with CharacterAdvanced(_, "sanctioned", _, _, _, _) -> true | _ -> false)
    Assert.Contains(e, fun x -> match x with AdvancementDecided(i, true, None, s) -> i = id && s = gm | _ -> false)

[<Fact>]
let ``a rejection needs a reason, changes nothing and is recorded (AV-148, decision 16)`` () =
    let t = table ()
    let requested = choose t ada "sanctioned" |> ok
    let id = (state requested).PendingAdvancements.Head.Id
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run requested gm (RejectAdvancement(id, " "))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run requested ada (RejectAdvancement(id, "no"))))
    let rejected = step requested gm (RejectAdvancement(id, "Not yet."))
    Assert.Empty((state rejected).PendingAdvancements)
    Assert.True(((state requested).Characters = (state rejected).Characters))
    Assert.Contains(kinds requested rejected, fun x -> match x with AdvancementDecided(i, false, Some "Not yet.", _) -> i = id | _ -> false)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run rejected gm (ApproveAdvancement id)))

[<Fact>]
let ``a game master advances past the rules with a recorded override, and may skip approval (AV-148, decision 16)`` () =
    let t = table ()
    Assert.Equal(RejectionCode.invalidInput, refusalCode (choose t ben "scout-lore"))
    let id = (of' t ben).Id
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run t ben (OverrideAdvancement(id, "scout-lore", none, "please"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run t gm (OverrideAdvancement(id, "scout-lore", none, " "))))
    let overridden = step t gm (OverrideAdvancement(id, "scout-lore", none, "Trained with the scouts off-screen."))
    Assert.Contains("lore", (of' overridden ben).Abilities)
    let e = kinds t overridden
    Assert.Contains(e, fun x -> match x with AdvancementOverridden(_, "scout-lore", reason, unmet, s) -> reason.StartsWith "Trained" && not unmet.IsEmpty && s = gm | _ -> false)
    // A game master advancing directly needs no approval either.
    let direct = step t gm (AdvanceCharacterWithDeck((of' t ada).Id, "sanctioned", none))
    Assert.Contains("rank", (of' direct ada).Abilities)

[<Fact>]
let ``advancement requests and decisions replay from the log and from a checkpoint (AV-148, AV-121)`` () =
    let t = table ()
    let requested = choose t ada "sanctioned" |> ok
    let id = (state requested).PendingAdvancements.Head.Id
    let approved = step requested gm (ApproveAdvancement id)
    Assert.Equal(1, (state requested).PendingAdvancements.Length)
    let later = approved |> List.skip requested.Length
    Assert.True((state approved = List.fold Decider.evolve (state requested) later))

[<Fact>]
let ``a pregenerated character with no occupation changes the seat's one personal deck at the next session (AV-148, WI-0242)`` () =
    let events = startedOn Presets.advancementDemo.Revision [ ada ]
    let events = step events gm (AddCharacter("Mara", Some ada))
    let c = (state events).Characters.Values |> Seq.find (fun c -> c.Owner = Some ada)
    // The seat's deck exists once she has drawn from it.
    let drawn = step events ada (DrawCards(Some "player-draw", PileId "personal:ada", 1))
    let swap = { none with Swap = [ { Out = CardDefinitionId "universal-1"; In = CardDefinitionId "universal-2"; Copies = 1 } ] }
    let requested = step drawn ada (AdvanceCharacterWithDeck(c.Id, "second-wind", swap))
    Assert.Equal(1, (state requested).PendingAdvancements.Length)
    let id = (state requested).PendingAdvancements.Head.Id
    let approved = step requested gm (ApproveAdvancement id)
    Assert.Equal(1, (state approved).PendingDeck.Length)
    Assert.Contains(kinds requested approved, fun e -> match e with DeckChangeScheduled(_, "second-wind", 2, _, _, _) -> true | _ -> false)
