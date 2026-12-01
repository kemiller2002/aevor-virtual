module App.Engine.Tests.RemoteTests

open System
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol
open Aevor.Engine.ServerWire

// The client against the session server's wire (AV-126, AV-127, AV-154): each
// test plays the browser, answering the engine's Http requests by hand.

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = ""; Hash = "" }
let private initialize hash = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Hash = hash }, None))
let private event (model: Model) name value = Update.step (Some model) (Event(name, None, Some value, None))

let private https (requests: Request list) =
    requests |> List.choose (function | Http(id, m, url, _, body) -> Some(id, m, url, body) | _ -> None)

let private answer (model: Model) id status body = Update.step (Some model) (HttpResult(id, HttpSucceeded(status, body)))

let private flagValue (model: Model) name = Project.view model |> List.exists (fun (k, v) -> k = name && v = View.Value(View.Flag true))
let private ack = { CommandId = CommandId(Guid.Empty); First = Sequence 1L; Last = Sequence 1L }
let private emptyPage room = Codec.encode ({ Events = []; Next = Cursor.start (RoomId room); SnapshotRequired = false }: CatchUpResponse)

/// A remote table joined as seat-9, caught up and reconciled.
let private seated () =
    let model, _ = initialize "#/join/r1?invite=abc"
    let model, _ = event model "joinName" "Bo"
    let model, requests = event model "claimSeat" ""
    let id, _, url, body = https requests |> List.exactlyOne
    Assert.EndsWith("/api/rooms/r1/join", url)
    Assert.Contains("\"Invite\":\"abc\"", body.Value)
    let joined = Codec.encode ({ Room = RoomId "r1"; Seat = Some(SeatId "seat-9"); Credential = Some "secret"; Outcome = CommandOutcome.Accepted ack }: JoinedBody)
    let model, requests = answer model id 200 joined
    Assert.True(requests |> List.exists (function | StorageSet(_, "aevor.seat.r1", v) -> v = "seat-9|secret" | _ -> false))
    let read = https requests |> List.find (fun (_, m, u, _) -> m = "GET" && u.Contains "/events?after=0")
    let id, _, _, _ = read
    let model, _ = answer model id 200 (emptyPage "r1")
    model

[<Fact>]
let ``joining by invitation takes the seat the server chose and keeps its credential on this device`` () =
    let model = seated ()
    Assert.Equal(Some(SeatId "seat-9"), model.Seat)
    Assert.True(model.Sync.Connected)
    Assert.True(model.Sync.Reconciled)

[<Fact>]
let ``a command is sent with a fresh id and the bearer credential, and confirmed by the server's answer`` () =
    let model = seated ()
    // The room has not started, so play waits; starting is the one action allowed.
    let model, requests = event model "startSession" ""
    let id, method, url, body = https requests |> List.exactlyOne
    Assert.Equal("POST", method)
    Assert.EndsWith("/api/rooms/r1/commands", url)
    Assert.Contains("StartSession", body.Value)
    Assert.Equal(1, model.Sync.Submissions.Count)
    let command = model.Sync.Submissions |> Map.toList |> List.head |> fst
    let model, _ = answer model id 200 (Codec.encode (CommandOutcome.Accepted { ack with CommandId = command }))
    Assert.True(match model.Sync.Submissions[command] with | Confirmed _ -> true | _ -> false)

[<Fact>]
let ``a lost answer is resolved by asking for the outcome of the same id, and resent under that id if it never committed`` () =
    let model = seated ()
    let model, requests = event model "startSession" ""
    let sendId, _, _, firstBody = https requests |> List.exactlyOne
    let command = model.Sync.Submissions |> Map.toList |> List.head |> fst
    // The connection drops with the answer unseen.
    let model, _ = Update.step (Some model) (HttpResult(sendId, HttpUnknown "connection-lost"))
    Assert.False(model.Sync.Connected)
    Assert.Equal(Unknown, model.Sync.Submissions[command])
    // The next poll succeeds: the client asks what became of the command.
    let model, requests = Update.step (Some model) (Woke "wake-1")
    let readId, _, _, _ = https requests |> List.find (fun (_, m, u, _) -> m = "GET" && u.Contains "/events")
    let model, requests = answer model readId 200 (emptyPage "r1")
    let askId, _, askUrl, _ = https requests |> List.find (fun (_, _, u, _) -> u.Contains "/outcomes/")
    let (CommandId g) = command
    Assert.EndsWith($"/outcomes/{g}", askUrl)
    // It never committed (404): sent again under the very same id, never a new one.
    let model, requests = answer model askId 404 "{\"Code\":\"AEVOR.COMMAND.UNKNOWN\",\"Message\":\"none\"}"
    let _, _, resendUrl, resendBody = https requests |> List.exactlyOne
    Assert.EndsWith("/commands", resendUrl)
    Assert.Equal(firstBody.Value, resendBody.Value)
    Assert.Equal(Pending, model.Sync.Submissions[command])

[<Fact>]
let ``a revoked seat discards the cached view and is told why`` () =
    let model = seated ()
    let model, requests = Update.step (Some model) (Woke "wake-1")
    let readId, _, _, _ = https requests |> List.find (fun (_, m, _, _) -> m = "GET")
    let model, _ = answer model readId 401 "{\"Code\":\"AEVOR.ACCESS.STALE_CREDENTIAL\",\"Message\":\"stale\"}"
    Assert.Equal(None, model.Seat)
    Assert.Contains("no longer valid", model.Problem)
    Assert.Empty model.Sync.Applied

[<Fact>]
let ``a cold start with no stored seat goes to the join page, never a blank one`` () =
    let model, requests = initialize "#/room/r1"
    let storage = requests |> List.pick (function | StorageGet(id, key) when key = "aevor.seat.r1" -> Some id | _ -> None)
    let model, _ = Update.step (Some model) (StorageResult(storage, StorageValue None))
    Assert.Equal<Result<Place, Limen.Routing.RouteError>>(Ok(Join(RoomId "r1", None)), model.Place)

[<Fact>]
let ``a cold start with a stored seat reads its offline copy and then asks the server`` () =
    let model, requests = initialize "#/room/r1"
    let seatGet = requests |> List.pick (function | StorageGet(id, key) when key = "aevor.seat.r1" -> Some id | _ -> None)
    let model, requests = Update.step (Some model) (StorageResult(seatGet, StorageValue(Some "seat-9|secret")))
    let offlineGet = requests |> List.pick (function | StorageGet(id, key) when key = ClientSync.offlineKey (RoomId "r1") (SeatId "seat-9") -> Some id | _ -> None)
    let model, requests = Update.step (Some model) (StorageResult(offlineGet, StorageValue None))
    Assert.Equal(Some(SeatId "seat-9"), model.Seat)
    Assert.Contains(https requests, fun (_, m, u, _) -> m = "GET" && u.Contains "/events")
    // Play waits until the server has been asked and has answered.
    Assert.True((Play.blocked model).IsSome)

[<Fact>]
let ``the offline record round-trips through the codec`` () =
    let sync = ClientSync.start (RoomId "r1")
    let record = ClientSync.toOffline sync
    match Codec.decode<Snapshot<OfflineView>> (Codec.encode record) with
    | Ok back -> Assert.Equal(Ok(ClientSync.start (RoomId "r1") |> fun s -> { s with Cursor = record.Cursor }), ClientSync.fromOffline (RoomId "r1") back)
    | Error e -> failwith e

[<Fact>]
let ``spending Resolve names the character this seat controls and the package's resource id, never another seat's (AV-035, WI-0072)`` () =
    let model = seated ()
    let mine = { Id = EntityId "character-mine"; Name = "Bo's character"; Owner = Some(SeatId "seat-9") }
    let theirs = { Id = EntityId "character-theirs"; Name = "Ann's character"; Owner = Some(SeatId "seat-1") }
    // Another seat's character comes first, so only the owner decides.
    let model = { model with Facts = { model.Facts with RoomState = Active; Characters = [ theirs; mine ] } }
    let spend (m: Model) = Update.step (Some m) (Event("reactSpend", Some "window-1", None, None))
    let _, requests = spend model
    let _, _, url, body = https requests |> List.exactlyOne
    Assert.EndsWith("/api/rooms/r1/commands", url)
    Assert.Contains("character-mine", body.Value)
    Assert.Contains("\"resolve\"", body.Value)
    Assert.DoesNotContain("\"Resolve\"", body.Value)
    Assert.DoesNotContain("character-theirs", body.Value)
    // A seat with no character of its own sends nothing, rather than someone else's.
    let without = { model with Facts = { model.Facts with Characters = [ theirs ] } }
    Assert.Empty(https (snd (spend without)))

[<Fact>]
let ``AV-064 a real table reads the host's privacy statement on start and projects each section with its points`` () =
    let model, requests = initialize "#/"
    let id, method, url, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/api/privacy")
    Assert.Equal("GET", method)
    let points = [ for n in 1..9 -> $"Point {n}." ]
    let statement: PrivacyStatement =
        { Version = 1; Title = "What this table keeps"; Sections = [ { Id = "saved"; Title = "What is saved"; Points = points } ] }
    let model, _ = answer model id 200 (Codec.encode statement)
    let view = Project.view model
    let value key = view |> List.pick (fun (k, v) -> if k = key then Some v else None)
    Assert.Equal(View.Value(View.Flag true), value "privacyBeforeJoining")
    Assert.Equal(View.Value(View.Text "What this table keeps"), value "privacyTitle")
    match value "privacy" with
    | View.Items rows ->
        // Nine points: the eighth slot ends the first row, the ninth continues in a second.
        Assert.Equal(2, rows.Length)
        let shown (row: (string * View.Scalar) list) =
            [ for n in 1..8 do
                  match List.find (fst >> (=) $"skip{n}") row |> snd with
                  | View.Flag false -> yield row |> List.find (fst >> (=) $"point{n}") |> snd
                  | _ -> () ]
        Assert.Equal<View.Scalar list>((rows |> List.collect shown), points |> List.map View.Text)
        Assert.Contains(("title", View.Text "What is saved, continued"), rows[1])
    | other -> failwithf "not items: %A" other
    // A failed read is said plainly and leaves the connection alone.
    let model, requests = initialize "#/"
    let id, _, _, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/api/privacy")
    let model, _ = Update.step (Some model) (HttpResult(id, HttpFailed "offline"))
    Assert.True(model.PrivacyFailed)
    Assert.True(model.Sync.Connected = (Model.initial model.Routing model.Page).Sync.Connected)

[<Fact>]
let ``AV-064 the practice table asks the host for nothing`` () =
    let _, requests = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Query = "?practice" }, None))
    Assert.Empty(https requests)
let ``AV-001 the GM's chosen display name travels with the new room, and an empty one is left out`` () =
    let create name =
        let model, _ = initialize "#/create"
        let model, _ = event model "sessionName" "Night"
        let model, _ = event model "gmName" name
        let _, requests = event model "createRoom" ""
        let _, _, url, body = https requests |> List.exactlyOne
        Assert.EndsWith("/api/rooms", url)
        // The revision is omitted from the request, not pinned: the server resolves its default (DF-AEVOR-2026-0014).
        Assert.DoesNotContain("Rules", body.Value)
        Assert.DoesNotContain("Revision", body.Value)
        Codec.decode<CreateRoomBody> body.Value

    Assert.Equal(Ok { Name = "Night"; DisplayName = Some "Marlowe" }, create "  Marlowe ")
    Assert.Equal(Ok { Name = "Night"; DisplayName = None }, create "   ")

[<Fact>]
let ``AV-001 GameMasterNamed renames the creator's seat and keeps its game master role`` () =
    let gm = SeatId "seat-gm"
    let line n event : ProjectedEvent = { Sequence = Sequence n; CausedBy = CommandId Guid.Empty; Issuer = Some gm; Audience = Some Table; Event = Some event; EventId = None }
    let facts =
        Facts.ofEvents gm [ line 1L (RoomCreated("Night", { Package = PackageId "aevor-starter"; Revision = 2 }, gm)); line 2L (GameMasterNamed(gm, "Marlowe")) ]
    Assert.Equal("Marlowe", Facts.seatName facts gm)
    Assert.True(Facts.isGameMaster facts gm)

// -- The mock table (WI-0210, DF-AEVOR-2026-0021) ----------------------------

let private viewValue (model: Model) key = Project.view model |> List.pick (fun (k, v) -> if k = key then Some v else None)

[<Fact>]
let ``a real table asks the host what it is, and a host that says it is the mock table is announced as one`` () =
    let model, requests = initialize "#/"
    let id, method, _, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/api/version")
    Assert.Equal("GET", method)
    // Until the host answers, nothing claims to be a mock.
    Assert.Equal(View.Value(View.Flag false), viewValue model "mock")
    // An ordinary host says null: still no banner.
    let ordinary, _ = answer model id 200 """{"Wire":1,"EventSchema":1,"Snapshot":1,"RecoveryFile":1,"Mock":null}"""
    Assert.Equal(View.Value(View.Flag false), viewValue ordinary "mock")
    // The mock table says so, and the banner names the scenario its room belongs to.
    let mock, _ = answer model id 200 """{"Wire":1,"EventSchema":1,"Snapshot":1,"RecoveryFile":1,"Mock":"mock"}"""
    Assert.Equal(View.Value(View.Flag true), viewValue mock "mock")
    Assert.Equal(View.Value(View.Text "Mock table, not a real session"), viewValue mock "mockText")
    let inRoom = { mock with Sync = ClientSync.start (RoomId "mock-reactions") }
    Assert.Equal(View.Value(View.Text "Mock table: scenario reactions, not a real session"), viewValue inRoom "mockText")

[<Fact>]
let ``a failed read of the host's version loses nothing and shows no banner`` () =
    let model, requests = initialize "#/"
    let id, _, _, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/api/version")
    let failed, _ = Update.step (Some model) (HttpResult(id, HttpFailed "offline"))
    Assert.Equal(model.Sync.Connected, failed.Sync.Connected)
    Assert.Equal(View.Value(View.Flag false), viewValue failed "mock")

[<Fact>]
let ``the practice table asks the host nothing, so it can never be a mock`` () =
    let _, requests = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Query = "?practice" }, None))
    Assert.DoesNotContain(https requests, fun (_, _, u, _) -> u.EndsWith "/api/version")
// -- The creator chooses a starter revision, or none (decision 14) ------------

let private offeredBody (choices: (int * string) list) : string =
    let pick n : PackageRevision = { Package = PackageId "aevor-starter"; Revision = n }
    Codec.encode ({ Default = Some(pick 2); Revisions = [ for n, label in choices -> { Revision = pick n; Label = label } ] }: StarterRevisions)

[<Fact>]
let ``decision 14 the create page offers the host's revisions with the default first, and sends no revision unless one is chosen`` () =
    let model, requests = initialize "#/create"
    let id, _, url, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/starter-revisions")
    Assert.EndsWith("/api/starter-revisions", url)
    Assert.False(flagValue model "showRevisions")

    let model, _ = answer model id 200 (offeredBody [ 1, "Aevor starter, revision 1"; 2, "Aevor starter, revision 2"; 4, "Aevor starter, revision 4" ])
    Assert.True(flagValue model "showRevisions")
    let model, _ = event model "sessionName" "Night"
    let model, _ = event model "gmName" "Marlowe"

    // Nothing chosen: no Rules at all in the body.
    let _, sent = event model "createRoom" ""
    let _, _, _, body = https sent |> List.exactlyOne
    Assert.DoesNotContain("Rules", body.Value)

    // Chosen: the revision is sent explicitly; choosing the default again drops it.
    let chosen, _ = event model "pickRevision" "aevor-starter|4"
    let _, explicitly = event chosen "createRoom" ""
    let _, _, _, withRules = https explicitly |> List.exactlyOne

    match Codec.decode<CreateRoomWithRulesBody> withRules.Value with
    | Ok sentBody -> Assert.Equal({ Package = PackageId "aevor-starter"; Revision = 4 }, sentBody.Rules)
    | Error e -> failwith e

    let back, _ = event chosen "pickRevision" ""
    let _, again = event back "createRoom" ""
    Assert.DoesNotContain("Rules", (https again |> List.exactlyOne |> fun (_, _, _, b) -> b.Value))

[<Fact>]
let ``decision 14 without a list from the host, or with only one revision, the page shows no selector`` () =
    let model, requests = initialize "#/create"
    let id, _, _, _ = https requests |> List.find (fun (_, _, u, _) -> u.EndsWith "/starter-revisions")
    let failed, _ = answer model id 503 "{}"
    Assert.False(flagValue failed "showRevisions")
    let one, _ = answer model id 200 (offeredBody [ 2, "Aevor starter, revision 2" ])
    Assert.False(flagValue one "showRevisions")
    // The practice table has no host to ask and no choice to make.
    let practice, preq = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Hash = "#/create"; Query = "practice" }, None))
    Assert.Empty(https preq |> List.filter (fun (_, _, u, _) -> u.EndsWith "/starter-revisions"))
    Assert.False(flagValue practice "showRevisions")
