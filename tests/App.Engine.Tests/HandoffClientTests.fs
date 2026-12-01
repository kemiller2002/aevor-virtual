module App.Engine.Tests.HandoffClientTests

// The game master's handoff control (AV-042, DF-AEVOR-2026-0017): choose
// characters, see what each holds, confirm, then start the next session from
// the confirmed handoff. Players and practice tables have no control.

open System
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = ""; Hash = "" }
let private pick (model: Model) name (v: string) = Update.step (Some model) (Event(name, None, Some v, None))
let private toggle (model: Model) (key: string) = Update.step (Some model) (Event("pickHandoff", Some key, None, None))
let private click (model: Model) name = Update.step (Some model) (Event(name, None, None, None))
let private https (requests: Request list) = requests |> List.choose (function | Http(id, m, url, _, body) -> Some(id, m, url, body) | _ -> None)
let private value (model: Model) name = Project.view model |> List.find (fun (k, _) -> k = name) |> snd
let private text model name = match value model name with | View.Value(View.Text t) -> t | _ -> failwith name
let private flag model name = match value model name with | View.Value(View.Flag f) -> f | _ -> failwith name
let private rows model name = match value model name with | View.Items r -> r |> List.map (fun row -> row |> List.map (fun (k, v) -> k, (match v with | View.Text t -> t | View.Flag f -> string f | _ -> "")) |> Map.ofList) | _ -> failwith name
let private sent (model: Model) = model.Remote.Envelopes |> Map.toList |> List.map snd

let private seat = SeatId "seat-9"
let private mara = EntityId "c1"
let private coin = CardDefinitionId "coin"

let private card id name : CardDefinition =
    { Id = CardDefinitionId id; Name = name; CardType = "universal"; Effect = "x"; Timing = None; Cost = None; Flavor = None; Art = None; TextOnly = false }

let private package: RulesPackage =
    { Revision = { Package = PackageId "pinned-pack"; Revision = 7 }
      Name = "Pinned pack"; BasedOn = None; Resources = []; DicePresets = []
      Cards = [ card "coin" "Coin" ]; Items = []; Handoff = None; Decks = []; DrawRules = []; Occupations = []; Advancements = []
      Attributions = []; Capabilities = []; DegreeTables = []
      Settings =
        { Seats = { LateJoin = DealOpeningOnJoin; Reclaim = RetainHand; ControllerChange = RetainHand }
          HandLimit = None; PublicHandCounts = true; PublicDiscardFaces = true
          ReactionPolicy = { WhoMayReact = "any-seat"; Priority = None }
          Turns = { Order = Conversational; TimerSeconds = None; NarrativePrompt = None }
          Groups = GroupPolicy.established } }

let private line n audience event : ProjectedEvent =
    { Sequence = Sequence n; CausedBy = CommandId Guid.Empty; Issuer = Some seat; Audience = Some audience; Event = Some event; EventId = None }

let private handoff =
    { Id = HandoffId "h1"; Campaign = CampaignId "r1"; Source = RoomId "r1"; Rules = package.Revision
      Characters =
        [ { Character = mara; Name = "Mara"; Owner = Some seat; OwnerName = Some "Marlowe"
            Items = [ { Fact = { Item = ItemId "i1"; Definition = coin; Quantity = 3; Condition = None }; Visibility = OwnerAndGameMasters } ] } ] }

let private table (roles: Set<Role>) (events: (Audience * RoomEvent) list) =
    let model, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Hash = "#/join/r1?invite=abc" }, None))
    let model = { model with Seat = Some seat; Sync = { ClientSync.reconnected (ClientSync.start (RoomId "r1")) with Reconciled = true }; Rules = Some { Package = package; Complete = true } }
    let info: SeatInfo = { Id = seat; Name = "Marlowe"; Roles = roles; State = Occupied }
    let all = (Table, CharacterAdded(mara, "Mara", Some seat)) :: (GameMasters, PossessionGranted({ Item = ItemId "i1"; Definition = coin; Quantity = 3; Condition = None }, mara)) :: events
    let folded = Facts.ofEventsWith (Package.card model) seat (all |> List.mapi (fun i (a, e) -> line (int64 i + 1L) a e))
    { model with Facts = { folded with Seats = Map.ofList [ seat, info ]; RoomState = Active } }

[<Fact>]
let ``a game master chooses characters, sees what each holds, and confirms one CommitHandoff (AV-042)`` () =
    let model = table (set [ GameMaster ]) []
    Assert.True(flag model "showHandoff")
    Assert.Equal<string list>([ "Mara: holds 3 x Coin" ], rows model "handoffRows" |> List.map (fun r -> r["label"]))
    Assert.True(flag model "handoffBlocked")
    let declined, requests = click model "commitHandoff"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Choose at least one character to hand on.", declined.Standing)
    let model, _ = toggle model "c1"
    Assert.False(flag model "handoffBlocked")
    Assert.Contains("Confirming records Mara", text model "handoffPreview")
    Assert.Contains("Anything left in the scene is not carried", text model "handoffPreview")
    let confirmed, requests = click model "commitHandoff"
    Assert.Equal(1, (https requests).Length)
    Assert.Equal<RoomCommand list>([ CommitHandoff [ mara ] ], sent confirmed)

[<Fact>]
let ``a confirmed handoff is listed and starts the next session by naming it; asking again names it again (AV-042)`` () =
    let model = table (set [ GameMaster ]) [ GameMasters, HandoffCommitted handoff ]
    Assert.True(flag model "hasHandoffs")
    Assert.Equal<string list>([ "Mara (3 x Coin). Not used yet." ], rows model "handoffCommitted" |> List.map (fun r -> r["text"]))
    let model, _ = pick model "nextSessionName" "Night two"
    let started, requests = Update.step (Some model) (Event("startNextSession", Some "h1", None, None))
    let call = https requests |> List.exactlyOne
    let _, meth, url, body = call
    Assert.Equal("POST", meth)
    Assert.EndsWith("/rooms/r1/handoffs/h1/room", url)
    Assert.Contains("Night two", Option.get body)
    Assert.DoesNotContain("Rules", Option.get body)
    // After the room claimed it, the same control says so and can open it again.
    let claimed = table (set [ GameMaster ]) [ GameMasters, HandoffCommitted handoff; GameMasters, HandoffClaimed(handoff.Id, RoomId "r2") ]
    Assert.Equal<string list>([ "Mara (3 x Coin). Started a session." ], rows claimed "handoffCommitted" |> List.map (fun r -> r["text"]))
    Assert.Equal<string list>([ "Open that session again" ], rows claimed "handoffCommitted" |> List.map (fun r -> r["action"]))
    ignore started

[<Fact>]
let ``a player has no handoff control and is refused without a request (AV-042)`` () =
    let model = table (set [ Player ]) [ GameMasters, HandoffCommitted handoff ]
    Assert.False(flag model "showHandoff")
    Assert.Empty(rows model "handoffRows")
    let refused, requests = click model "commitHandoff"
    Assert.Empty(https requests)
    Assert.Equal(Declined "Only a game master can hand the campaign on.", refused.Standing)

[<Fact>]
let ``a practice table has no handoff control (AV-042)`` () =
    let practice, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Query = "?practice"; Hash = "#/create" }, None))
    Assert.False(flag practice "showHandoff")

[<Fact>]
let ``a room started from a handoff shows the continuing character and what it holds to its game master (AV-042)`` () =
    let init = { Handoff = handoff.Id; Campaign = handoff.Campaign; Source = handoff.Source; Characters = handoff.Characters; Withheld = [] }
    let model = table (set [ GameMaster ]) [ Table, CharacterAdded(mara, "Mara", None); GameMasters, RoomInitializedFromHandoff init ]
    Assert.Equal(1, model.Facts.Characters.Length)
    Assert.Equal<string list>([ "Holds: Coin." ], rows model "possessionRows" |> List.map (fun r -> r["held"]))
    Assert.Contains(model.Facts.History, fun h -> h.Text.Contains "continues a campaign")
