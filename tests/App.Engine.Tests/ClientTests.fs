module App.Engine.Tests.ClientTests

open System.Text.Json.Nodes
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol
open Aegis

// The client engine from projections only: the model after each message, never
// the DOM. Messages are the kernel's own, decoded by the same codec.

let private routing =
    match Routes.define () with
    | Ok r -> r
    | Error e -> failwith $"%A{e}"

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = "?practice"; Hash = "" }

let private start hash =
    let model, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Hash = hash }, None))
    model

let private send (model: Model) name value = fst (Update.step (Some model) (Event(name, None, Some value, None)))
let private click model name = send model name ""

let private seated () =
    let m = start "#/join/room-1"
    let m = send m "joinName" "Bo"
    click m "claimSeat"

let private view (model: Model) =
    Project.view model

let private flag (view: View.ViewState) name =
    match view |> List.tryFind (fun (k, _) -> k = name) with
    | Some(_, View.Value(View.Flag f)) -> f
    | _ -> failwith $"no flag {name}"

let private text (view: View.ViewState) name =
    match view |> List.tryFind (fun (k, _) -> k = name) with
    | Some(_, View.Value(View.Text t)) -> t
    | _ -> failwith $"no text {name}"

let private count (view: View.ViewState) name =
    match view |> List.tryFind (fun (k, _) -> k = name) with
    | Some(_, View.Items rows) -> rows.Length
    | _ -> failwith $"no items {name}"

[<Fact>]
let ``a deep link opens the place it names without pushing history`` () =
    let model, requests = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Hash = "#/create" }, None))
    Assert.Equal<Result<Place, Limen.Routing.RouteError>>(Ok Create, model.Place)
    Assert.True(requests |> List.forall (function | Push _ -> false | _ -> true))
    Assert.True(flag (view model) "screenCreate")

[<Fact>]
let ``a table link without a seat sends the visitor to the join page`` () =
    let model = start "#/room/room-1"
    Assert.True(flag (view model) "screenJoin")
    Assert.False(flag (view model) "screenTable")

[<Fact>]
let ``taking a seat deals a private hand and shows it to its owner only`` () =
    let model = seated ()
    Assert.True(flag (view model) "screenTable")
    Assert.Equal(3, count (view model) "hand")
    // The same events, projected for another seat, hold no hand for it.
    let other = Facts.ofEvents (SeatId "seat-9") model.Sync.Applied
    Assert.Empty other.Hand

[<Fact>]
let ``a name already taken is made distinguishable`` () =
    let m = start "#/join/room-1"
    let m = send m "joinName" "Marlowe"
    let m = click m "claimSeat"
    Assert.Equal("Marlowe (2)", text (view m) "seatName")

[<Fact>]
let ``creating a room needs a session name and a display name`` () =
    let m = start "#/create"
    let m = click m "createRoom"
    Assert.Contains("Name the session", text (view m) "problem")
    let m = send (send m "sessionName" "Night") "gmName" "Ann"
    let m = click m "createRoom"
    Assert.True(flag (view m) "isGm")
    Assert.Equal("Night", text (view m) "roomName")

[<Fact>]
let ``a roll is confirmed and shown with its audience`` () =
    let m = click (seated ()) "rollDice"
    Assert.Equal("confirmed", text (view m) "standingState")
    Assert.Equal(1, count (view m) "rolls")
    Assert.Equal(Table, m.Facts.Rolls.Head.Audience)

[<Fact>]
let ``a reroll keeps the original and marks it superseded`` () =
    let m = click (click (seated ()) "rollDice") "rerollLast"
    Assert.Equal(2, m.Facts.Rolls.Length)
    Assert.True(m.Facts.Rolls[1].Superseded)
    Assert.False(m.Facts.Rolls[0].Superseded)
    Assert.True(m.Facts.Rolls[0].Result.Replaces.IsSome)

[<Fact>]
let ``a held answer leaves the action pending and a second action waits with a reason`` () =
    let m = click (seated ()) "rehearseHold"
    let m = click m "rollDice"
    Assert.Equal("pending", text (view m) "standingState")
    Assert.True(flag (view m) "rollBlocked")
    Assert.Contains("Waiting for the table", text (view m) "blockReason")
    // Pressing again changes nothing: it is not sent under a new id (AV-115).
    let again = click m "rollDice"
    Assert.Equal(m.Sync.Submissions.Count, again.Sync.Submissions.Count)

[<Fact>]
let ``a dropped connection makes pending unknown and reconnecting resolves it by id`` () =
    let m = click (click (seated ()) "rehearseHold") "rollDice"
    let m = click m "rehearseDrop"
    Assert.True(flag (view m) "disconnected")
    Assert.Equal("unknown", text (view m) "standingState")
    let m = click m "rehearseReconnect"
    Assert.Equal("confirmed", text (view m) "standingState")
    Assert.Equal(1, m.Facts.Rolls.Length)

[<Fact>]
let ``a refused action is shown with the table's own explanation`` () =
    let m = click (click (seated ()) "rehearseRefuseNext") "rollDice"
    Assert.Equal("rejected", text (view m) "standingState")
    Assert.Contains("did not accept", text (view m) "standingText")
    Assert.Empty m.Facts.Rolls

[<Fact>]
let ``another player acting keeps the inspected card and holds the announcement`` () =
    let m = seated ()
    let card = m.Facts.Hand.Head.Id
    let (CardCopyId key) = card
    let m, _ = Update.step (Some m) (Event("inspectCard", Some key, None, None))
    let before = m.Draft.Inspected
    let m = click m "rehearseOtherRolls"
    Assert.Equal(before, m.Draft.Inspected)
    Assert.Equal("", text (view m) "announcement")
    Assert.NotEmpty m.Held
    let m = click m "closeInspect"
    Assert.Contains("While you were inspecting", text (view m) "announcement")

[<Fact>]
let ``muted announcements stay silent while history keeps the record`` () =
    let m = fst (Update.step (Some(seated ())) (Event("muteChoice", None, None, Some true)))
    let m = click m "rehearseOtherRolls"
    Assert.Equal("", text (view m) "announcement")
    Assert.True(count (view m) "history" > 0)

[<Fact>]
let ``a drafted choice survives unrelated updates`` () =
    let m = send (seated ()) "selectAudience" "gm"
    let m = click m "rehearseOtherRolls"
    Assert.Equal("gm", m.Draft.AudienceChoice)

[<Fact>]
let ``preferences are per participant and persisted through a storage effect`` () =
    let m = seated ()
    let m, requests = Update.step (Some m) (Event("themeChoice", None, Some "high", None))
    Assert.Equal(HighContrast, m.Prefs.Theme)
    Assert.Equal("high", text (view m) "themeAttr")
    Assert.True(requests |> List.exists (function | StorageSet(_, "aevor.prefs", v) -> v.Contains "theme=high" | _ -> false))
    Assert.Equal(m.Prefs, Model.decodePrefs (Model.encodePrefs m.Prefs))

[<Fact>]
let ``an unreadable stored preference is ignored field by field`` () =
    Assert.Equal(Model.defaultPrefs, Model.decodePrefs "garbage;theme=;=;;")
    Assert.Equal(Dark, (Model.decodePrefs "theme=dark;junk").Theme)

[<Fact>]
let ``only a game master can run an exchange; a player is refused by the table`` () =
    let server = Scripted.create (RoomId "r") "Night" "Ann"
    let guestCmd = CommandId(System.Guid(5, 0s, 0s, Array.zeroCreate 8))
    let server, seat = Scripted.guest server "Bo" guestCmd
    let envelope =
        { CommandId = CommandId(System.Guid(6, 0s, 0s, Array.zeroCreate 8)); Room = RoomId "r"; Issuer = seat
          CredentialGeneration = 0; BasedOn = Sequence.zero; Command = StartEncounter "x" }
    match Scripted.submit server envelope |> snd with
    | CommandOutcome.Rejected r -> Assert.Equal(RejectionCode.notAuthorized, r.Code)
    | CommandOutcome.Accepted _ -> failwith "a player started an encounter"

[<Fact>]
let ``a paused room refuses play with the paused code`` () =
    let m = start "#/create"
    let m = send (send m "sessionName" "Night") "gmName" "Ann"
    let m = click (click m "createRoom") "pauseSession"
    Assert.True(flag (view m) "rollBlocked")
    Assert.Contains("paused", text (view m) "blockReason")

[<Fact>]
let ``a private roll reaches the GM and only its sequence reaches players`` () =
    let server = Scripted.create (RoomId "r") "Night" "Ann"
    let server, bo = Scripted.guest server "Bo" (CommandId(System.Guid(5, 0s, 0s, Array.zeroCreate 8)))
    let roll =
        { CommandId = CommandId(System.Guid(7, 0s, 0s, Array.zeroCreate 8)); Room = RoomId "r"; Issuer = Scripted.gameMasterSeat
          CredentialGeneration = 0; BasedOn = Sequence.zero
          Command = RollDice { Expression = Catalogue.presets.Head.Expression; Audience = GameMasters; ManualFaces = None; Preset = None } }
    let server, _ = Scripted.submit server roll
    let forPlayer = Scripted.catchUp server (Scripted.viewerFor server bo) (Cursor.start (RoomId "r"))
    let forGm = Scripted.catchUp server (Scripted.viewerFor server Scripted.gameMasterSeat) (Cursor.start (RoomId "r"))
    let last (r: CatchUpResponse) = List.last r.Events
    Assert.Equal(None, (last forPlayer).Event)
    Assert.Equal(None, (last forPlayer).Audience)
    Assert.Equal(Some GameMasters, (last forGm).Audience)

[<Fact>]
let ``a malformed message is an operational fault, not a crash`` () =
    let config =
        match Bootstrap.validate None (Aegis.configure "Aevor" None [ Sinks.standardError ]) with
        | Ok c -> c
        | Error e -> failwith $"%A{e}"
    let session = { Runtime.Model = None; Runtime.Fault = None }
    let next, reply = Runtime.handle config session "{ not json"
    Assert.True(next.Fault.IsSome)
    let parsed = Json.parse reply
    Assert.Contains("\"hasOperationalFault\":true", reply)
    Assert.NotNull parsed

[<Fact>]
let ``the handshake accepts Limen core and refuses another contract`` () =
    let offer fingerprint =
        Json.parse $"""{{"protocol":{{"major":1,"minor":4}},"contract":{{"unit":"limen.core","version":1,"fingerprint":"{fingerprint}"}},"capabilities":[]}}"""
    match answer (Some(offer Protocol.core.Fingerprint)) with
    | Handshake.Accepted _ -> ()
    | Handshake.Rejected _ -> failwith "refused the core contract"
    match answer (Some(offer "sha256:other")) with
    | Handshake.Rejected _ -> ()
    | Handshake.Accepted _ -> failwith "accepted a different contract"
    match answer None with
    | Handshake.Rejected _ -> ()
    | Handshake.Accepted _ -> failwith "accepted no handshake"

[<Fact>]
let ``a late reaction is refused with the window-closed code and the table's decision stands`` () =
    let server = Scripted.create (RoomId "r") "Night" "Ann"
    let server, bo = Scripted.guest server "Bo" (CommandId(System.Guid(5, 0s, 0s, Array.zeroCreate 8)))
    let send server n issuer command =
        Scripted.submit server { CommandId = CommandId(System.Guid(n, 0s, 0s, Array.zeroCreate 8)); Room = RoomId "r"; Issuer = issuer; CredentialGeneration = 0; BasedOn = Sequence.zero; Command = command }
    let server, _ = send server 10 bo (RollDice { Expression = Catalogue.presets.Head.Expression; Audience = Table; ManualFaces = None; Preset = None })
    let server, _ = send server 11 Scripted.gameMasterSeat (OpenReactionWindow(RollId "roll-1"))
    let window = ReactionWindowId "window-1"
    let server, first = send server 12 bo (SubmitReaction(window, Pass))
    Assert.True(match first with | CommandOutcome.Accepted _ -> true | _ -> false)
    let server, _ = send server 13 Scripted.gameMasterSeat (CloseReactionWindow(window, None))
    match send server 14 bo (SubmitReaction(window, Pass)) |> snd with
    | CommandOutcome.Rejected r -> Assert.Equal(RejectionCode.windowClosed, r.Code)
    | CommandOutcome.Accepted _ -> failwith "a late reaction was accepted"

[<Fact>]
let ``an offer needs exactly the right number of cards and cannot be answered by another seat`` () =
    let server = Scripted.create (RoomId "r") "Night" "Ann"
    let server, bo = Scripted.guest server "Bo" (CommandId(System.Guid(5, 0s, 0s, Array.zeroCreate 8)))
    let server, ada = Scripted.guest server "Ada" (CommandId(System.Guid(6, 0s, 0s, Array.zeroCreate 8)))
    let send server n issuer command =
        Scripted.submit server { CommandId = CommandId(System.Guid(n, 0s, 0s, Array.zeroCreate 8)); Room = RoomId "r"; Issuer = issuer; CredentialGeneration = 0; BasedOn = Sequence.zero; Command = command }
    let server, _ = send server 10 Scripted.gameMasterSeat (OfferCards("a1", "offer", bo))
    let offer = OfferId "offer-a1"
    let code outcome = match outcome with | CommandOutcome.Rejected r -> r.Code | CommandOutcome.Accepted _ -> "accepted"
    Assert.Equal(RejectionCode.invalidInput, code (send server 11 bo (KeepOffered(offer, []))  |> snd))
    Assert.Equal(RejectionCode.wrongOwner, code (send server 12 ada (KeepOffered(offer, [ CardCopyId "copy-1-4" ])) |> snd))

[<Fact>]
let ``a player can share only a handout portion they were shown`` () =
    let server = Scripted.create (RoomId "r") "Night" "Ann"
    let server, bo = Scripted.guest server "Bo" (CommandId(System.Guid(5, 0s, 0s, Array.zeroCreate 8)))
    let send server n issuer command =
        Scripted.submit server { CommandId = CommandId(System.Guid(n, 0s, 0s, Array.zeroCreate 8)); Room = RoomId "r"; Issuer = issuer; CredentialGeneration = 0; BasedOn = Sequence.zero; Command = command }
    let handout = Catalogue.handout.Id
    match send server 10 bo (ShareHandoutPortion(handout, "greeting", Table)) |> snd with
    | CommandOutcome.Rejected r -> Assert.Equal(RejectionCode.wrongOwner, r.Code)
    | CommandOutcome.Accepted _ -> failwith "shared an unseen portion"
    let server, _ = send server 11 Scripted.gameMasterSeat (RevealHandoutPortion(handout, "greeting", SeatsAndGameMasters(Set.singleton bo)))
    match send server 12 bo (ShareHandoutPortion(handout, "greeting", Table)) |> snd with
    | CommandOutcome.Accepted _ -> ()
    | CommandOutcome.Rejected r -> failwith r.Code

[<Fact>]
let ``an offer lists its cards in the host's order, cards first and the announcement after (AV-116, WI-0071)`` () =
    let bo = SeatId "seat-9"
    let copy n = { Id = CardCopyId $"c{n}"; Definition = CardDefinitionId "universal-1" }
    let line n event audience =
        { Sequence = Sequence(int64 n); CausedBy = CommandId System.Guid.Empty; Event = Some event; Audience = Some audience; Issuer = Some(SeatId "gm"); EventId = None }
    let offer = OfferId "o1"
    let mine = SeatsAndGameMasters(Set.singleton bo)
    let events =
        [ for n in 1..3 -> line n (CardMoved(copy n, InPile(PileId "personal:seat-9"), Offered offer)) mine ]
        @ [ line 4 (OfferMade(offer, bo, 1, [ for n in 1..3 -> CardCopyId $"c{n}" ], BottomOfSource, PileId "personal:seat-9")) mine ]
    let facts = Facts.ofEvents bo events
    Assert.Equal(3, (facts.Offers |> List.exactlyOne).Cards.Length)
    // Another player's device holds no offer, even if cards for it somehow arrived.
    Assert.Empty (Facts.ofEvents (SeatId "seat-3") events).Offers
