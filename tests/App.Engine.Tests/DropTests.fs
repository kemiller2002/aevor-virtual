module App.Engine.Tests.DropTests

// A player's drop control (AV-042, DF-AEVOR-2026-0017): the engine lists the
// seat's own items, says where and how many before anything is sent, sends one
// DropPossession and shows what lies in the scene to everyone at the table.

open System
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = ""; Hash = "" }
let private pick (model: Model) name (v: string) = Update.step (Some model) (Event(name, None, Some v, None))
let private click (model: Model) name = Update.step (Some model) (Event(name, None, None, None))
let private https (requests: Request list) = requests |> List.choose (function | Http(id, m, url, _, _) -> Some(id, m, url) | _ -> None)
let private value (model: Model) name = Project.view model |> List.find (fun (k, _) -> k = name) |> snd
let private text model name = match value model name with | View.Value(View.Text t) -> t | _ -> failwith name
let private flag model name = match value model name with | View.Value(View.Flag f) -> f | _ -> failwith name
let private rows model name = match value model name with | View.Items r -> r |> List.map (fun row -> row |> List.map (fun (k, v) -> k, (match v with | View.Text t -> t | View.Flag f -> string f | _ -> "")) |> Map.ofList) | _ -> failwith name
let private sent (model: Model) = model.Remote.Envelopes |> Map.toList |> List.map snd

let private seat = SeatId "seat-9"
let private mine = EntityId "c1"
let private theirs = EntityId "c2"
let private coin = CardDefinitionId "coin"
let private lantern = CardDefinitionId "lantern"

let private card id name : CardDefinition =
    { Id = CardDefinitionId id; Name = name; CardType = "universal"; Effect = "x"; Timing = None; Cost = None; Flavor = None; Art = None; TextOnly = false }

let private package: RulesPackage =
    { Revision = { Package = PackageId "pinned-pack"; Revision = 7 }
      Name = "Pinned pack"
      BasedOn = None
      Resources = []
      DicePresets = []
      Cards = [ card "coin" "Coin"; card "lantern" "Lantern" ]
      Items = [ { Card = lantern; Restrictions = [ Undroppable ]; Conditions = [] } ]
      Handoff = None
      Decks = []
      DrawRules = []
      Occupations = []
      Advancements = []
      Attributions = []
      Capabilities = []
      DegreeTables = []
      Settings =
        { Seats = { LateJoin = DealOpeningOnJoin; Reclaim = RetainHand; ControllerChange = RetainHand }
          HandLimit = None
          PublicHandCounts = true
          PublicDiscardFaces = true
          ReactionPolicy = { WhoMayReact = "any-seat"; Priority = None }
          Turns = { Order = Conversational; TimerSeconds = None; NarrativePrompt = None }
          Groups = GroupPolicy.established } }

let private line n audience event : ProjectedEvent =
    { Sequence = Sequence n; CausedBy = CommandId Guid.Empty; Issuer = Some seat; Audience = Some audience; Event = Some event; EventId = None }

let private fact id card quantity = { Item = ItemId id; Definition = card; Quantity = quantity; Condition = None }

let private table (events: (Audience * RoomEvent) list) =
    let model, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Hash = "#/join/r1?invite=abc" }, None))
    let model = { model with Seat = Some seat; Sync = { ClientSync.reconnected (ClientSync.start (RoomId "r1")) with Reconciled = true }; Rules = Some { Package = package; Complete = true } }
    let info: SeatInfo = { Id = seat; Name = "Marlowe"; Roles = set [ Player ]; State = Occupied }
    let all =
        (Table, CharacterAdded(mine, "Mara", Some seat)) :: (Table, CharacterAdded(theirs, "Tomas", Some(SeatId "seat-2"))) :: (Table, SceneChanged(Location, "The ferry landing")) :: events
    let folded = Facts.ofEventsWith (Package.card model) seat (all |> List.mapi (fun i (a, e) -> line (int64 i + 1L) a e))
    { model with Facts = { folded with Seats = Map.ofList [ seat, info ]; RoomState = Active } }

let private held = [ Table, PossessionGranted(fact "i1" coin 5, mine) ]

[<Fact>]
let ``a player sees a drop control for their own items, with the destination and quantity said before sending (AV-042)`` () =
    let model = table held
    Assert.True(flag model "showDrop")
    Assert.Equal<string list>([ "Mara: Coin x 5" ], rows model "dropItems" |> List.map (fun r -> r["label"]))
    Assert.Equal("Choose what to drop.", text model "dropSummary")
    Assert.True(flag model "dropBlocked")
    let model, _ = pick model "pickDropItem" "i1|c1"
    let model, _ = pick model "dropQuantity" "2"
    Assert.Equal("Drop 2 of Coin from Mara into the current scene (The ferry landing). Anyone who can see the scene will see it there.", text model "dropSummary")
    Assert.False(flag model "dropBlocked")

[<Fact>]
let ``the drop sends one DropPossession naming the item, the holder and the quantity (AV-042)`` () =
    let model, _ = pick (table held) "pickDropItem" "i1|c1"
    let model, _ = pick model "dropQuantity" "2"
    let dropped, requests = click model "dropPossession"
    Assert.Equal(1, (https requests).Length)
    Assert.Equal<RoomCommand list>([ DropPossession(ItemId "i1", mine, 2) ], sent dropped)
    Assert.Equal("", dropped.Draft.DropItem)

[<Fact>]
let ``a bad quantity, an unchosen item or a restricted item is declined in words and nothing is sent (AV-042)`` () =
    let nothing, requests = click (table held) "dropPossession"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Choose what to drop.", nothing.Standing)
    let model, _ = pick (table held) "pickDropItem" "i1|c1"
    for quantity, said in [ "0", "Say how many to drop, from 1 to 5."; "six", "Say how many to drop, from 1 to 5."; "9", "You hold only 5; drop 5 or fewer." ] do
        let model, _ = pick model "dropQuantity" quantity
        let declined, requests = click model "dropPossession"
        Assert.Empty(https requests)
        Assert.Equal(Declined said, declined.Standing)
    let lamp = table [ Table, PossessionGranted(fact "i2" lantern 1, mine) ]
    let lamp, _ = pick lamp "pickDropItem" "i2|c1"
    let declined, requests = click lamp "dropPossession"
    Assert.Empty(https requests)
    Assert.Equal(Declined "The rules do not let Lantern be dropped.", declined.Standing)

[<Fact>]
let ``another player's items are not listed, and a practice table has no control (AV-042, AV-061)`` () =
    // Only events this seat was sent reach its facts; a character it does not control lists nothing.
    let model = table [ Table, PossessionGranted(fact "i9" coin 3, theirs) ]
    Assert.False(flag model "showDrop")
    Assert.Empty(rows model "dropItems")
    let practice, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Query = "?practice"; Hash = "#/create" }, None))
    Assert.False(flag practice "showDrop")

[<Fact>]
let ``what lies in the scene is shown to everyone, and a dropped item leaves the player's list (AV-042, AV-144)`` () =
    let model = table (held @ [ Table, PossessionDropped(fact "i1" coin 2, mine, seat, Some "The ferry landing") ])
    Assert.True(flag model "showSceneItems")
    Assert.Equal<string list>([ "2 x Coin" ], rows model "sceneItemRows" |> List.map (fun r -> r["text"]))
    Assert.Equal<string list>([ "Mara: Coin x 3" ], rows model "dropItems" |> List.map (fun r -> r["label"]))
    Assert.Contains(model.Facts.History, fun h -> h.Text.Contains "dropped 2 x Coin into the scene (The ferry landing)")
    // A seat that never saw the grant still learns what lies in the scene.
    let other = table [ Table, PossessionDropped(fact "i7" coin 1, theirs, SeatId "seat-2", None) ]
    Assert.Equal<string list>([ "1 x Coin" ], rows other "sceneItemRows" |> List.map (fun r -> r["text"]))
    Assert.False(flag other "showDrop")
