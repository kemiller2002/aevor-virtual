module App.Engine.Tests.PossessionTests

// The game master's possession and advancement controls (AV-042, AV-148): the
// engine sends ChangePossession and AdvanceCharacter from what the pinned
// package defines, refuses anyone else without asking the host, and hides the
// controls at a practice table, whose scripted server runs neither command.

open System
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = ""; Hash = "" }
let private pick (model: Model) name (v: string) = Update.step (Some model) (Event(name, None, Some v, None))
let private click (model: Model) name = Update.step (Some model) (Event(name, None, None, None))
let private chose (model: Model) (picks: (string * string) list) = picks |> List.fold (fun m (n, v) -> fst (pick m n v)) model
let private https (requests: Request list) = requests |> List.choose (function | Http(id, m, url, _, _) -> Some(id, m, url) | _ -> None)
let private value (model: Model) name = Project.view model |> List.find (fun (k, _) -> k = name) |> snd
let private text model name = match value model name with | View.Value(View.Text t) -> t | _ -> failwith name
let private flag model name = match value model name with | View.Value(View.Flag f) -> f | _ -> failwith name
let private rows model name = match value model name with | View.Items r -> r |> List.map (fun row -> row |> List.map (fun (k, v) -> k, (match v with | View.Text t -> t | View.Flag f -> string f | _ -> "")) |> Map.ofList) | _ -> failwith name
let private sent (model: Model) = model.Remote.Envelopes |> Map.toList |> List.map snd

let private card id name : CardDefinition =
    { Id = CardDefinitionId id; Name = name; CardType = "universal"; Effect = $"{name} effect."; Timing = None; Cost = None; Flavor = None; Art = None; TextOnly = false }

let private advancement id label : Advancement = { Id = id; Label = label; Requires = []; Grants = []; ResourceChanges = []; Deck = None; Unlocks = []; Approval = NoApproval }

let private package (advancements: Advancement list) : RulesPackage =
    { Revision = { Package = PackageId "pinned-pack"; Revision = 7 }
      Name = "Pinned pack"
      BasedOn = None
      Resources = []
      DicePresets = []
      Cards = [ card "lantern" "Lantern"; card "rope" "Rope" ]
      Decks = []
      DrawRules = []
      Occupations = []
      Advancements = advancements
      Attributions = []
      Capabilities = []
      Items = []
      Handoff = None
      DegreeTables = []
      Settings =
        { Seats = { LateJoin = DealOpeningOnJoin; Reclaim = RetainHand; ControllerChange = RetainHand }
          HandLimit = None
          PublicHandCounts = true
          PublicDiscardFaces = true
          ReactionPolicy = { WhoMayReact = "any-seat"; Priority = None }
          Turns = { Order = Initiative; TimerSeconds = None; NarrativePrompt = None }
          Groups = GroupPolicy.established } } 

let private line n event : ProjectedEvent =
    { Sequence = Sequence n; CausedBy = CommandId Guid.Empty; Issuer = Some(SeatId "seat-9"); Audience = Some Table; Event = Some event; EventId = None }

let private ann = EntityId "c1"
let private seat = SeatId "seat-9"

/// The events the viewer was sent, folded into facts with the seats and room state kept.
let private happened (model: Model) (events: RoomEvent list) =
    let folded = Facts.ofEventsWith (Package.card model) seat (events |> List.mapi (fun i e -> line (int64 i + 1L) e))
    { model with Facts = { folded with Seats = model.Facts.Seats; RoomState = Active } }

/// A real table in play, the viewer holding `roles`, with Ann's character and the package.
let private seated (roles: Set<Role>) (advancements: Advancement list) =
    let model, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Hash = "#/join/r1?invite=abc" }, None))
    let model = { model with Seat = Some seat; Sync = { ClientSync.reconnected (ClientSync.start (RoomId "r1")) with Reconciled = true }; Rules = Some { Package = package advancements; Complete = true } }
    let info: SeatInfo = { Id = seat; Name = "Marlowe"; Roles = roles; State = Occupied }
    let model = { model with Facts = { model.Facts with Seats = Map.ofList [ seat, info ]; RoomState = Active } }
    happened model [ CharacterAdded(ann, "Ann", Some(SeatId "seat-2")) ]

let private gm = seated (set [ GameMaster ])

[<Fact>]
let ``a game master gives a possession from the package's cards and the command is ChangePossession`` () =
    let model = gm [ advancement "veteran" "Veteran" ]
    Assert.True(flag model "showPossessions")
    Assert.True(flag model "canChangePossession")
    Assert.Equal<string list>([ "Lantern"; "Rope" ], rows model "possessionCards" |> List.map (fun r -> r["label"]))
    Assert.Equal<string list>([ "Ann" ], rows model "possessionPeople" |> List.map (fun r -> r["label"]))
    let model = chose model [ "pickPossessionOwner", "c1"; "pickPossessionCard", "rope" ]
    let given, requests = click model "givePossession"
    Assert.Equal(1, (https requests).Length)
    Assert.Equal<RoomCommand list>([ ChangePossession(ann, CardDefinitionId "rope", true) ], sent given)
    let taken, requests = click model "takePossession"
    Assert.Equal(1, (https requests).Length)
    Assert.Equal<RoomCommand list>([ ChangePossession(ann, CardDefinitionId "rope", false) ], sent taken)

[<Fact>]
let ``a possession command with no character or card is declined in words and nothing is sent`` () =
    let model, requests = click (gm []) "givePossession"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Choose a character and a card first.", model.Standing)

[<Fact>]
let ``possessions follow PossessionChanged and name the package's cards`` () =
    let character = CharacterAdded(ann, "Ann", Some(SeatId "seat-2"))
    let rope on = PossessionChanged(ann, CardDefinitionId "rope", on)
    let model = happened (gm []) [ character; rope true; PossessionChanged(ann, CardDefinitionId "lantern", true) ]
    Assert.Equal<string list>([ "Holds: Rope, Lantern." ], rows model "possessionRows" |> List.map (fun r -> r["held"]))
    let taken = happened model [ character; rope true; PossessionChanged(ann, CardDefinitionId "lantern", true); rope false ]
    Assert.Equal<string list>([ "Holds: Lantern." ], rows taken "possessionRows" |> List.map (fun r -> r["held"]))
    Assert.Equal<string list>([ "Holds nothing the table has recorded." ], rows (gm []) "possessionRows" |> List.map (fun r -> r["held"]))

[<Fact>]
let ``a player sees no control and is refused without a request, and sees only what the facts hold`` () =
    let model = seated (set [ Player ]) [ advancement "veteran" "Veteran" ]
    Assert.False(flag model "canChangePossession")
    Assert.False(flag model "showAdvancement")
    Assert.False(flag model "showPossessions")
    let refused, requests = click (chose model [ "pickPossessionOwner", "c1"; "pickPossessionCard", "rope" ]) "givePossession"
    Assert.Empty(https requests)
    Assert.Empty(sent refused)
    Assert.Equal(Declined "Only a game master can change possessions or advance a character.", refused.Standing)
    let refused, requests = click model "advanceCharacter"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Only a game master can change possessions or advance a character.", refused.Standing)
    // Her own possession, as the event audience lets her know it, is listed.
    let mine = happened model [ CharacterAdded(ann, "Ann", Some(SeatId "seat-2")); PossessionChanged(ann, CardDefinitionId "rope", true) ]
    Assert.True(flag mine "showPossessions")
    Assert.Equal<string list>([ "Holds: Rope." ], rows mine "possessionRows" |> List.map (fun r -> r["held"]))
    Assert.False(flag mine "canChangePossession")

[<Fact>]
let ``a game master advances a character with an advancement the package defines`` () =
    let model = gm [ advancement "veteran" "Veteran"; advancement "scout" "Scout" ]
    Assert.True(flag model "hasAdvancements")
    Assert.False(flag model "noAdvancements")
    Assert.Equal<string list>([ "Veteran"; "Scout" ], rows model "advancements" |> List.map (fun r -> r["label"]))
    let model = chose model [ "pickAdvanceOwner", "c1"; "pickAdvancement", "scout" ]
    let advanced, requests = click model "advanceCharacter"
    Assert.Equal(1, (https requests).Length)
    Assert.Equal<RoomCommand list>([ AdvanceCharacter(ann, "scout") ], sent advanced)
    let unchosen, requests = click (gm [ advancement "veteran" "Veteran" ]) "advanceCharacter"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Choose a character and an advancement first.", unchosen.Standing)

[<Fact>]
let ``a package with no advancements says so and sends nothing`` () =
    let model = gm []
    Assert.True(flag model "noAdvancements")
    Assert.False(flag model "hasAdvancements")
    Assert.Empty(rows model "advancements")
    let tried, requests = click model "advanceCharacter"
    Assert.Empty(https requests)
    Assert.Equal(Declined "The rules package defines no advancements.", tried.Standing)

[<Fact>]
let ``a practice table has neither control`` () =
    let practice, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Query = "?practice"; Hash = "#/create" }, None))
    for name in [ "showPossessions"; "showAdvancement"; "canChangePossession"; "hasAdvancements"; "noAdvancements" ] do
        Assert.False(flag practice name, name)

[<Fact>]
let ``a game master picks a deck change the advancement permits and the command is AdvanceCharacterWithDeck (AV-148)`` () =
    let rule: DeckChangeRule =
        { Additions = [ { Card = CardDefinitionId "lantern"; Copies = 1 } ]
          Removals = [ { Card = CardDefinitionId "rope"; Copies = 1 } ]
          Swaps = [ { Out = CardDefinitionId "rope"; In = CardDefinitionId "lantern"; Copies = 1 } ]
          RequiresCards = []
          RequiresAdvancements = []
          MinSize = None
          MaxSize = None
          Timing = NextSession }

    let model = gm [ { advancement "trade" "Trade" with Deck = Some rule }; advancement "plain" "Plain" ]
    let model = chose model [ "pickAdvanceOwner", "c1" ]
    // No options until an advancement with a deck rule is chosen.
    Assert.False(flag model "hasDeckChanges")
    let model = chose model [ "pickAdvancement", "trade" ]
    Assert.True(flag model "hasDeckChanges")
    Assert.Equal<string list>([ "Add Lantern"; "Remove Rope"; "Swap Rope for Lantern" ], rows model "deckChanges" |> List.map (fun r -> r["label"]))
    // Without a choice it is the plain advancement.
    Assert.Equal<RoomCommand list>([ AdvanceCharacter(ann, "trade") ], sent (fst (click model "advanceCharacter")))
    let swap = chose model [ "pickAdvanceDeck", "swap:rope>lantern" ]
    let advanced, requests = click swap "advanceCharacter"
    Assert.Equal(1, (https requests).Length)
    let expected = { Add = []; Remove = []; Swap = [ { Out = CardDefinitionId "rope"; In = CardDefinitionId "lantern"; Copies = 1 } ] }
    Assert.Equal<RoomCommand list>([ AdvanceCharacterWithDeck(ann, "trade", expected) ], sent advanced)
    // Choosing another advancement clears the deck choice and its options.
    let other = chose swap [ "pickAdvancement", "plain" ]
    Assert.False(flag other "hasDeckChanges")
    Assert.Equal("", other.Draft.AdvanceDeck)

[<Fact>]
let ``a player advances a character of her own from the options the package served her (AV-148, decision 16)`` () =
    let model = seated (set [ Player ]) [ advancement "scout" "Scout" ]
    // Ann's character belongs to another seat: no control yet.
    Assert.False(flag model "showAdvancement")
    let mine = happened model [ CharacterAdded(ann, "Ann", Some seat) ]
    Assert.True(flag mine "showAdvancement")
    Assert.False(flag mine "showPossessions" && flag mine "canChangePossession")
    Assert.Equal<string list>([ "Scout" ], rows mine "advancements" |> List.map (fun r -> r["label"]))
    let advanced, requests = click (chose mine [ "pickAdvanceOwner", "c1"; "pickAdvancement", "scout" ]) "advanceCharacter"
    Assert.Equal(1, (https requests).Length)
    Assert.Equal<RoomCommand list>([ AdvanceCharacter(ann, "scout") ], sent advanced)
    // She still cannot give possessions, and cannot advance another seat's character.
    let refused, none = click (chose mine [ "pickPossessionOwner", "c1"; "pickPossessionCard", "rope" ]) "givePossession"
    Assert.Empty(https none)
    Assert.Equal(Declined "Only a game master can change possessions or advance a character.", refused.Standing)

[<Fact>]
let ``a waiting advancement is shown to its player and a game master approves or rejects it with a reason (AV-148, decision 16)`` () =
    let request = AdvancementRequestId "req-1"
    let asked = [ CharacterAdded(ann, "Ann", Some seat); AdvancementRequested(request, ann, "scout", { Add = []; Remove = []; Swap = [] }, seat) ]
    let player = happened (seated (set [ Player ]) [ advancement "scout" "Scout" ]) asked
    Assert.True(flag player "hasAdvanceWaiting")
    Assert.False(flag player "canDecideAdvancements")
    Assert.Equal<string list>([ "Waiting for a game master: Ann: Scout" ], rows player "advanceWaiting" |> List.map (fun r -> r["text"]))
    let master = happened (gm [ advancement "scout" "Scout" ]) asked
    Assert.True(flag master "canDecideAdvancements")
    Assert.Equal<string list>([ "Ann: Scout" ], rows master "advanceRequests" |> List.map (fun r -> r["label"]))
    let none, requests = click master "approveAdvancement"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Choose a waiting advancement first.", none.Standing)
    let picked = chose master [ "pickAdvanceRequest", "req-1" ]
    let approved, _ = click picked "approveAdvancement"
    Assert.Equal<RoomCommand list>([ ApproveAdvancement request ], sent approved)
    let blank, requests = click picked "rejectAdvancement"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Give a reason for rejecting it.", blank.Standing)
    let rejected, _ = click (chose picked [ "pickAdvanceReason", "Not yet." ]) "rejectAdvancement"
    Assert.Equal<RoomCommand list>([ RejectAdvancement(request, "Not yet.") ], sent rejected)
    // Once decided, it is no longer waiting.
    let decided = happened master (asked @ [ AdvancementDecided(request, true, None, seat) ])
    Assert.False(flag decided "canDecideAdvancements")

[<Fact>]
let ``a player whose package serves her no option and who has nothing waiting sees no advancement section (AV-148, decision 16)`` () =
    let model = happened (seated (set [ Player ]) []) [ CharacterAdded(ann, "Ann", Some seat) ]
    Assert.False(flag model "showAdvancement")
    Assert.False(flag model "hasAdvancements")
    // A waiting request of her own brings the section back so she can see it.
    let asked = happened model [ CharacterAdded(ann, "Ann", Some seat); AdvancementRequested(AdvancementRequestId "r1", ann, "scout", { Add = []; Remove = []; Swap = [] }, seat) ]
    Assert.True(flag asked "showAdvancement")
    // The same player with an option served to her sees it.
    let served = happened (seated (set [ Player ]) [ advancement "scout" "Scout" ]) [ CharacterAdded(ann, "Ann", Some seat) ]
    Assert.True(flag served "showAdvancement")

[<Fact>]
let ``a game master advances past the rules only with a reason, and a player has no such control (AV-148, decision 16)`` () =
    let model = gm [ advancement "scout" "Scout" ]
    Assert.True(flag model "canOverrideAdvancement")
    let picked = chose model [ "pickAdvanceOwner", "c1"; "pickAdvancement", "scout" ]
    let none, requests = click picked "overrideAdvancement"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Give a reason for advancing past the rules.", none.Standing)
    let sent' = click (chose picked [ "pickOverrideReason", "Trained off-screen." ]) "overrideAdvancement" |> fst
    Assert.Equal<RoomCommand list>([ OverrideAdvancement(ann, "scout", { Add = []; Remove = []; Swap = [] }, "Trained off-screen.") ], sent sent')
    let player = happened (seated (set [ Player ]) [ advancement "scout" "Scout" ]) [ CharacterAdded(ann, "Ann", Some seat) ]
    Assert.False(flag player "canOverrideAdvancement")
    let refused, requests = click (chose player [ "pickAdvanceOwner", "c1"; "pickAdvancement", "scout"; "pickOverrideReason", "x" ]) "overrideAdvancement"
    Assert.Empty(https requests)
    Assert.Empty(sent refused)
