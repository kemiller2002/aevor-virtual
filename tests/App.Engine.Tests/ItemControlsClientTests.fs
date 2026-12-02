module App.Engine.Tests.ItemControlsClientTests

// Giving, taking and the game master's quantity and condition (AV-042,
// DF-AEVOR-2026-0017 v1.1.0), and the handoff preview.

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


let private roles (r: Set<Role>) = r

let private tableAs (rs: Set<Role>) (events: (Audience * RoomEvent) list) =
    let model = table events
    { model with Facts = { model.Facts with Seats = model.Facts.Seats |> Map.map (fun _ s -> { s with Roles = rs }) } }

let private held = [ Table, PossessionGranted(fact "i1" coin 5, mine) ]
let private take (model: Model) (item: string) = Update.step (Some model) (Event("takeFromScene", Some item, None, None))

[<Fact>]
let ``a game master gives a stack in a named condition with GrantPossession, and one plain unit as before (AV-042)`` () =
    let gm = tableAs (set [ GameMaster ]) []
    let gm, _ = pick gm "pickPossessionOwner" "c1"
    let gm, _ = pick gm "pickPossessionCard" "coin"
    let plain, _ = click gm "givePossession"
    Assert.Equal<RoomCommand list>([ ChangePossession(mine, coin, true) ], sent plain)
    let gm, _ = pick gm "possessionQuantity" "3"
    let gm, _ = pick gm "possessionCondition" "worn"
    let stacked, requests = click gm "givePossession"
    Assert.Equal(1, (https requests).Length)
    Assert.Equal<RoomCommand list>([ GrantPossession(mine, coin, 3, Some "worn") ], sent stacked)

[<Fact>]
let ``giving to another character says who and how many, then sends one TransferPossession (AV-042)`` () =
    let model = table held
    let model, _ = pick model "pickDropItem" "i1|c1"
    let model, _ = pick model "dropQuantity" "2"
    Assert.True(flag model "showMove")
    Assert.Equal("Choose who to give it to.", text model "giveSummary")
    Assert.True(flag model "giveBlocked")
    let model, _ = pick model "pickTransferTarget" "c2"
    Assert.Equal("Give 2 of Coin from Mara to Tomas. Both ends change together.", text model "giveSummary")
    let given, requests = click model "transferPossession"
    Assert.Equal(1, (https requests).Length)
    Assert.Equal<RoomCommand list>([ TransferPossession(ItemId "i1", mine, theirs, 2) ], sent given)
    // Too many, or the same character, is declined in words and nothing is sent.
    let over, _ = pick (fst (pick model "dropQuantity" "9")) "pickTransferTarget" "c2"
    let declined, requests = click over "transferPossession"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Mara holds only 5.", declined.Standing)

[<Fact>]
let ``a seat takes units from the scene into its own character (AV-042)`` () =
    let model = table (held @ [ Table, PossessionDropped(fact "i1" coin 3, mine, seat, None) ])
    let model, _ = pick model "dropQuantity" "2"
    let taken, requests = take model "i1"
    Assert.Equal(1, (https requests).Length)
    Assert.Equal<RoomCommand list>([ RecoverPossession(ItemId "i1", 2, mine) ], sent taken)
    Assert.Contains("Take puts 2 into Mara", text model "takeHint")

[<Fact>]
let ``the handoff preview shows each type's policy before confirming (AV-042)`` () =
    let gm = tableAs (set [ GameMaster ]) []
    let effects =
        { Handoff = HandoffId "preview"
          Policy = { Injuries = Carry; Resources = []; Consequences = Carry }
          Characters =
            [ { Character = mine
                Injuries = [ { Injury = { Id = "inj:c1:wounded"; Condition = "wounded" }; Action = Carry; Becomes = Some "wounded" } ]
                Resources = [ { Resource = "resolve"; Before = 1; After = 3; Action = Reset } ] } ]
          Consequences = [ { Id = ChoiceId "k"; Text = "The ferryman remembers."; Scope = ScopeTable; Action = Carry; Becomes = Some "The ferryman remembers." } ] }
    let handoff = { Id = HandoffId "preview"; Campaign = CampaignId "r1"; Source = RoomId "r1"; Rules = package.Revision; Characters = [] }
    let model = { gm with HandoffPreview = Some { Handoff = handoff; Effects = Some effects } }
    let lines = rows model "handoffEffects" |> List.map (fun r -> r["text"])
    Assert.Equal<string list>([ "Mara: injury wounded carries on."; "Mara: Resolve 1 to 3 (is reset)."; "Open consequence The ferryman remembers. carries on (seen by the table)." ], lines)
    // Choosing a character asks the host for the preview.
    let _, requests = Update.step (Some gm) (Event("pickHandoff", Some "c1", None, None))
    Assert.Contains("/handoff-preview?characters=c1", (https requests |> List.exactlyOne |> fun (_, _, url) -> url))
