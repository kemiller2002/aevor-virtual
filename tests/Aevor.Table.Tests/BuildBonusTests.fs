module Aevor.Table.Tests.BuildBonusTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private room () = startedOn builds.Revision [ ada; ben ]
let private build events seat = step events seat (BuildCharacter("Mara", "scout", Some seat))
let private characterOf events seat = (state events).Characters.Values |> Seq.find (fun c -> c.Owner = Some seat)

// ---- builds (AV-147) -----------------------------------------------------

[<Fact>]
let ``a build seats the occupation's abilities, allocations and starting deck (AV-147)`` () =
    let events = room ()
    let built = build events ada
    let c = characterOf built ada
    Assert.Equal(Some "scout", c.Occupation)
    Assert.Equal<string list>([ "tracking"; "stealth" ], c.Abilities)
    Assert.Equal(4, c.Resources["resolve"])
    Assert.True((state built).Piles.ContainsKey(PileId "personal:ada"))

[<Fact>]
let ``a build is checked whole before anything is created (AV-147)`` () =
    let events = room ()
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (BuildCharacter("Mara", "pirate", Some ada))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ada (BuildCharacter(" ", "scout", Some ada))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (BuildCharacter("Mara", "scout", Some ben))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (BuildCharacter("Mara", "scout", None))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (BuildCharacter("Mara", "scout", Some(SeatId "ghost")))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step events gm PauseSession) ada (BuildCharacter("Mara", "scout", Some ada))))
    Assert.True((run events gm (BuildCharacter("Npc", "scout", None))).IsOk)

[<Fact>]
let ``guidance explains each occupation's prerequisites and conflicts (AV-147)`` () =
    let g = BuildRules.guidance builds |> List.exactlyOne
    Assert.Equal<string list>([ "tracking" ], g.Prerequisites)
    Assert.Equal<string list>([ "brawling" ], g.Conflicts)

[<Fact>]
let ``an occupation that breaks its own prerequisites fails validation`` () =
    let bad = { builds with Occupations = [ { builds.Occupations.Head with Requires = [ "flying" ]; Conflicts = [ "stealth" ]; Allocations = [ "resolve", 9; "grit", 1 ]; StartingDeck = Some "encounter" } ] }
    let problems = PackageValidation.validate bad |> List.map _.Field
    Assert.Equal(5, problems |> List.filter ((=) "occupations[scout]") |> List.length)
    Assert.NotEmpty(BuildRules.validate bad "scout")

// ---- advancement (AV-148) ------------------------------------------------

[<Fact>]
let ``an advancement grants abilities and keeps the sheet before and after (AV-148)`` () =
    let built = build (room ()) ada
    let c = (characterOf built ada).Id
    let advanced = step built ada (AdvanceCharacter(c, "keen-eye"))
    let sheet = added built advanced |> List.pick (fun e -> match e.Event with CharacterAdvanced(_, _, grants, before, after, revision) -> Some(grants, before, after, revision) | _ -> None)
    let (grants, before, after, revision) = sheet
    Assert.Equal<string list>([ "marksmanship" ], grants)
    Assert.Equal<(string * int) list>([ "resolve", 4 ], before)
    Assert.Equal<(string * int) list>([ "resolve", 5 ], after)
    Assert.Equal(builds.Revision, revision)
    Assert.Contains("marksmanship", (characterOf advanced ada).Abilities)
    Assert.Equal(5, (characterOf advanced ada).Resources["resolve"])

[<Fact>]
let ``an advancement is refused for missing prerequisites, repeats, bounds and strangers`` () =
    let built = build (room ()) ada
    let c = (characterOf built ada).Id
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run built ada (AdvanceCharacter(c, "master-tracker"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run built ada (AdvanceCharacter(c, "nope"))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run built ben (AdvanceCharacter(c, "keen-eye"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run built ada (AdvanceCharacter(EntityId "ghost", "keen-eye"))))
    let once = step built ada (AdvanceCharacter(c, "keen-eye"))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run once ada (AdvanceCharacter(c, "keen-eye"))))
    // Resolve is at its ceiling of 5 now; another +1 would break the range.
    let ceiling = { builds with Advancements = [ { builds.Advancements.Head with Id = "again"; Requires = [ "tracking" ]; Grants = [ "extra" ]; ResourceChanges = [ "resolve", 2 ]; Deck = None; Unlocks = []; Approval = NoApproval } ] }
    Assert.True((PackageValidation.validate ceiling).IsEmpty)

[<Fact>]
let ``advancement prerequisites and clashes are checked in the rules`` () =
    Assert.Equal(Error "It needs marksmanship, stealth.", BuildRules.advancement builds [ "tracking" ] "master-tracker")
    Assert.True((BuildRules.advancement builds [ "tracking"; "marksmanship" ] "keen-eye").IsError)
    Assert.True((BuildRules.advancement builds [ "tracking" ] "keen-eye").IsOk)
    let missing = { builds with Advancements = [ { builds.Advancements.Head with Requires = [ "nothing-grants-this" ] } ] }
    Assert.Contains(MissingReference, PackageValidation.validate missing |> List.map _.Kind)

// ---- bonuses, cost, replacement (AV-117) --------------------------------

[<Fact>]
let ``a conditional bonus adds cards when its condition holds and a cost is charged (AV-117)`` () =
    let built = build (room ()) ada
    let drawn = step built ada (DrawCards(Some "bonus-draw", PileId "personal", 1))
    // Hand is empty so the bonus adds two: three cards, and one Resolve is paid.
    Assert.Equal(3, (TableState.hand ada (state drawn)).Length)
    Assert.Equal(3, (characterOf drawn ada).Resources["resolve"])
    // With a card in hand the bonus no longer applies.
    let again = step drawn ada (DrawCards(Some "bonus-draw", PileId "personal", 1))
    Assert.Equal(4, (TableState.hand ada (state again)).Length)

[<Fact>]
let ``a seat that cannot pay is refused the draw with the reason (AV-117)`` () =
    let built = build (room ()) ada
    let c = (characterOf built ada).Id
    let broke = step built gm (AdjustResource(c, "resolve", -4))
    let attempt = step broke ada (DrawCards(Some "bonus-draw", PileId "personal", 1))
    Assert.Equal(0, (TableState.hand ada (state attempt)).Length)
    Assert.Contains(added broke attempt, fun (e: EventEnvelope) -> match e.Event with DrawShort(_, _, 0, why) -> why.Contains "cannot pay" | _ -> false)
    Assert.Equal(0, (characterOf attempt ada).Resources["resolve"])

[<Fact>]
let ``a draw with no cost owner cannot pay`` () =
    let attempt = step (room ()) ada (DrawCards(Some "bonus-draw", PileId "personal", 1))
    Assert.Equal(0, (TableState.hand ada (state attempt)).Length)

[<Fact>]
let ``a replacement rule applies when the first grants nothing (AV-117)`` () =
    let rules = builds.DrawRules |> List.map (fun r -> if r.Id = "player-draw" then { r with Replacement = Some "fallback"; Quantity = Fixed 1 } else r)
    Assert.Empty(PackageValidation.validate { builds with DrawRules = rules })
    // A package whose replacements loop is refused.
    let loop = rules |> List.map (fun r -> if r.Id = "fallback" then { r with Replacement = Some "player-draw" } else r)
    Assert.Contains(PackageValidation.validate { builds with DrawRules = loop }, fun p -> p.Detail.Contains "cycle")

[<Fact>]
let ``ambiguous bonus priorities and bad references are validation problems (AV-117)`` () =
    let rule = builds.DrawRules |> List.find (fun r -> r.Id = "bonus-draw")
    let tied = { rule with Bonuses = [ { Id = "a"; Condition = HandAtMost 0; Extra = 1; Priority = 1 }; { Id = "b"; Condition = ResourceAtLeast("grit", 1); Extra = 0; Priority = 1 } ]; Cost = Some { Resource = "grit"; Amount = 0 }; Replacement = Some "ghost" }
    let problems = PackageValidation.validate { builds with DrawRules = builds.DrawRules |> List.map (fun r -> if r.Id = "bonus-draw" then tied else r) }
    let fields = problems |> List.map _.Field
    Assert.Contains("drawRules[bonus-draw].bonuses", fields)
    Assert.Contains("drawRules[bonus-draw].bonuses[b]", fields)
    Assert.Contains("drawRules[bonus-draw].cost", fields)
    Assert.Contains("drawRules[bonus-draw].replacement", fields)

// ---- attribution (AV-017) ------------------------------------------------

[<Fact>]
let ``publishing needs permission for attributed text and art (AV-017)`` () =
    let attributed permission = { PackageTools.clone Presets.starter with Attributions = [ { Subject = "universal-1"; Source = "Imported art pack"; Permission = permission } ] }
    Assert.True((PackageTools.publish [ Presets.starterRevision ] (attributed Permitted)).IsOk)
    Assert.True((PackageTools.publish [ Presets.starterRevision ] (attributed Restricted)).IsError)
    Assert.True((PackageTools.publish [ Presets.starterRevision ] (attributed PermissionUnknown)).IsError)

[<Fact>]
let ``replacement art and text-only cards keep the card's identity (AV-017)`` () =
    let card = Presets.starter.Cards.Head
    let art = { card with Art = Some "replacement.png" }
    let textOnly = { card with TextOnly = true }
    Assert.Equal(card.Id, art.Id)
    Assert.Equal(card.Id, textOnly.Id)
    let package cards = { Presets.starter with Cards = cards }
    Assert.Empty(PackageValidation.validate (package (art :: Presets.starter.Cards.Tail)))
    Assert.Empty(PackageValidation.validate (package (textOnly :: Presets.starter.Cards.Tail)))
    Assert.NotEmpty(PackageValidation.validate (package ({ card with Art = Some "x.png"; TextOnly = true } :: Presets.starter.Cards.Tail)))
    let orphan = { Presets.starter with Attributions = [ { Subject = "ghost"; Source = "s"; Permission = Permitted } ] }
    Assert.Contains(MissingReference, PackageValidation.validate orphan |> List.map _.Kind)

let private snapshotOf (e: EventEnvelope) =
    match e.Event with
    | DeckListSnapshotted(entity, advancement, session, before, after, revision) -> entity, advancement, session, before, after, revision
    | _ -> failwith "not a snapshot"

[<Fact>]
let ``an advancement keeps the deck list with the session and revision, for the owner and game masters only (AV-148)`` () =
    let built = build (room ()) ada
    let c = (characterOf built ada).Id
    let before = (state built).Sessions
    Assert.Equal(1, before)
    let advanced = step built ada (AdvanceCharacter(c, "keen-eye"))

    let snapshot = added built advanced |> List.pick (fun e -> match e.Event with DeckListSnapshotted _ -> Some e | _ -> None)
    let (entity, advancement, session, deckBefore, deckAfter, revision) = snapshotOf snapshot
    Assert.Equal(c, entity)
    Assert.Equal("keen-eye", advancement)
    Assert.Equal(1, session)
    Assert.Equal(builds.Revision, revision)
    Assert.Equal<DeckEntry list>(deckBefore, deckAfter)
    // The starting deck: six universal cards, two copies each, by definition.
    Assert.Equal(6, deckBefore.Length)
    Assert.True(deckBefore |> List.forall (fun e -> e.Copies = 2))
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), snapshot.Audience)
    Assert.False(Audience.admits { Seat = ben; Roles = set [ Player ] } snapshot.Audience)
    Assert.True(Audience.admits { Seat = gm; Roles = set [ GameMaster ] } snapshot.Audience)

[<Fact>]
let ``the deck list counts a card wherever it is, and a reopened session is the next session (AV-148)`` () =
    let built = build (room ()) ada
    let c = (characterOf built ada).Id
    let drawn = step built ada (DrawCards(Some "player-draw", PileId "personal:ada", 1))
    let list events = DeckDecisions.deckList (state events) (Some ada)
    Assert.Equal<DeckEntry list>(list built, list drawn)
    let ended = step (step drawn gm EndSession) gm ReopenSession
    Assert.Equal(2, (state ended).Sessions)
    let resumed = step ended gm ResumeSession
    let (_, _, session, _, _, _) = added resumed (step resumed ada (AdvanceCharacter(c, "keen-eye"))) |> List.pick (fun e -> match e.Event with DeckListSnapshotted _ -> Some(snapshotOf e) | _ -> None)
    Assert.Equal(2, session)
