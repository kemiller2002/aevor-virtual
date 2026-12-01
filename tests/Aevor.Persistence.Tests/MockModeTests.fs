/// The mock table (WI-0210, DF-AEVOR-2026-0021): the real host over in-memory
/// stores, with deterministic scenarios and faults at the transport boundary.
/// It must be impossible to reach on a real host, impossible beside PostgreSQL,
/// rebuild identically, and never deliver one seat's private cards to another.
[<Xunit.Collection("host timing")>]
module Aevor.Persistence.Tests.MockModeTests

open System
open System.Net.Http
open System.Net.Http.Headers
open System.Text
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting.Server.Features
open Microsoft.AspNetCore.Hosting
open Microsoft.Extensions.Logging
open Xunit
open Aegis
open Aevor.Contracts
open Aevor.Session
open Aevor.Server

let private aegis = Faults.configure [ Sinks.noOp ]

let private addressOf (app: WebApplication) =
    match (app :> Microsoft.AspNetCore.Builder.IApplicationBuilder).ServerFeatures.Get<IServerAddressesFeature>() with
    | null -> failwith "no server addresses"
    | feature -> Uri(Seq.head feature.Addresses)

/// The mock table, over HTTP, as `Aevor:Mock` composes it.
type private MockServer() =
    let table = MockTable aegis
    let builder = WebApplication.CreateBuilder()

    do
        builder.WebHost.UseUrls("http://127.0.0.1:0") |> ignore
        builder.Logging.ClearProviders() |> ignore

    let app = Application.buildWith builder table.Host (Some table)
    do app.StartAsync().Wait()
    member _.Table = table
    member _.Address = addressOf app

    interface IDisposable with
        member _.Dispose() =
            app.StopAsync().Wait()
            (app :> IDisposable).Dispose()

/// The ordinary host, in memory, with no mock: what a real deployment is.
type private OrdinaryServer() =
    let now () = DateTimeOffset.UtcNow
    let host = Composition.production (InMemoryEventStore.create now) (Checkpoints.inMemory ()) (InMemoryAccessStore.create ()) aegis
    let builder = WebApplication.CreateBuilder()

    do
        builder.WebHost.UseUrls("http://127.0.0.1:0") |> ignore
        builder.Logging.ClearProviders() |> ignore

    let app = Application.build builder host
    do app.StartAsync().Wait()
    member _.Address = addressOf app

    interface IDisposable with
        member _.Dispose() =
            app.StopAsync().Wait()
            (app :> IDisposable).Dispose()

let private get (client: HttpClient) (path: string) (credential: string option) =
    use request = new HttpRequestMessage(HttpMethod.Get, path)
    credential |> Option.iter (fun c -> request.Headers.Authorization <- AuthenticationHeaderValue("Bearer", c))
    use response = client.SendAsync(request).Result
    int response.StatusCode, response.Content.ReadAsStringAsync().Result

let private submit (client: HttpClient) (room: string) (credential: string) (id: Guid) (command: RoomCommand) =
    use request = new HttpRequestMessage(HttpMethod.Post, $"/api/rooms/{room}/commands")
    request.Headers.Authorization <- AuthenticationHeaderValue("Bearer", credential)

    request.Content <-
        new StringContent(
            Codec.encode ({ CommandId = CommandId id; BasedOn = Sequence.zero; Command = command }: Wire.Submit),
            Encoding.UTF8,
            "application/json"
        )

    use response = client.SendAsync(request).Result
    int response.StatusCode, response.Content.ReadAsStringAsync().Result

let private open' (table: MockTable) key =
    match Async.RunSynchronously(table.Open key) with
    | Ok room -> room
    | Error why -> failwith why

let private state (table: MockTable) (room: MockRoom) = Async.RunSynchronously(table.Truth room.Room)

let private handOf (state: Aevor.Table.TableState) (actor: MockActor) =
    state.Cards
    |> Map.toList
    |> List.choose (fun (CardCopyId id, (_, zone)) -> if zone = Aevor.Contracts.InHand(MockActor.seat actor) then Some id else None)
    |> List.sort

let private settings (pairs: (string * string) list) (key: string) =
    pairs |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd |> Option.defaultValue ""

[<Fact>]
let ``the mock needs the memory store and refuses a PostgreSQL setting by name, never its value`` () =
    Assert.Empty(Settings.problems (settings [ "Aevor:Mock", "1"; "Aevor:Store", "memory" ]))
    let beside = Settings.problems (settings [ "Aevor:Mock", "1"; "Aevor:Store", "memory"; "Aevor:Database", "Host=db;Password=do-not-print-me" ])
    Assert.Contains("Aevor:Mock", String.concat "\n" beside)
    Assert.DoesNotContain("do-not-print-me", String.concat "\n" beside)
    // No store named at all is the PostgreSQL default: refused too.
    Assert.NotEmpty(Settings.problems (settings [ "Aevor:Mock", "1"; "Aevor:Database", "Host=db" ]))
    // A mock switched off changes nothing.
    Assert.Empty(Settings.problems (settings [ "Aevor:Database", "Host=db"; "Aevor:Mock", "off" ]))

[<Fact>]
let ``a host without the mock answers 404 to every mock address and says it is not a mock`` () =
    use server = new OrdinaryServer()
    use client = new HttpClient(BaseAddress = server.Address)

    for path in [ "/api/mock/scenarios"; "/api/mock/scenarios/table/state"; "/api/mock/faults" ] do
        Assert.Equal(404, fst (get client path None))

    use post = new HttpRequestMessage(HttpMethod.Post, "/api/mock/scenarios/table/reset")
    Assert.Equal(404, int (client.SendAsync(post).Result.StatusCode))
    // The launcher address is no launcher here: it serves nothing mock.
    let status, body = get client "/?mock=table&seat=gm" None
    Assert.DoesNotContain("aevor.seat.", body)
    Assert.NotEqual(200, status)
    let _, version = get client "/api/version" None
    Assert.Contains("\"Mock\":null", version)

[<Fact>]
let ``the mock host says so at the version address, and its scenarios list`` () =
    use server = new MockServer()
    use client = new HttpClient(BaseAddress = server.Address)
    Assert.Contains("\"Mock\":\"mock\"", snd (get client "/api/version" None))
    let status, body = get client "/api/mock/scenarios" None
    Assert.Equal(200, status)

    for scenario in MockScenarios.all do
        Assert.Contains($"\"Key\":\"{scenario.Key}\"", body)

[<Fact>]
let ``every scenario builds through the real pipeline, and rebuilds with the same hands, piles and offers`` () =
    use server = new MockServer()

    for scenario in MockScenarios.all do
        let room = open' server.Table scenario.Key
        let before = state server.Table room
        let truth (s: Aevor.Table.TableState) = s.PileOrder, MockActor.all |> List.map (handOf s), s.Offers, s.Sequence
        let rebuilt = Async.RunSynchronously(server.Table.Reset scenario.Key) |> Result.defaultWith failwith
        Assert.True((truth before = truth (state server.Table rebuilt)), $"{scenario.Key} rebuilds identically")

    // The two players hold different private hands, and a shared encounter card is out.
    let room = open' server.Table "table"
    let s = state server.Table room
    Assert.Equal(3, (handOf s P1).Length)
    Assert.Equal(3, (handOf s P2).Length)
    Assert.Empty(Set.intersect (set (handOf s P1)) (set (handOf s P2)))
    Assert.True((s.Encounters |> Map.exists (fun _ e -> e.Card.IsSome)))

[<Fact>]
let ``the pending offer of a scenario is open for Ann, after an identical rebuild too`` () =
    use server = new MockServer()
    let room = open' server.Table "offer"
    let offers (r: MockRoom) = (state server.Table r).Offers |> Map.toList |> List.map (fun (id, o) -> id, o.Recipient, o.Open, o.Offered)
    let first = offers room
    Assert.Equal(1, first.Length)
    let _, recipient, isOpen, cards = first.Head
    Assert.Equal(MockActor.seat P1, recipient)
    Assert.True isOpen
    Assert.Equal(3, cards.Length)
    Assert.True((first = offers (Async.RunSynchronously(server.Table.Reset "offer") |> Result.defaultWith failwith)))

[<Fact>]
let ``playing a card removes it from its owner's hand and publishes it to the other seat only as the table may see it`` () =
    use server = new MockServer()
    use client = new HttpClient(BaseAddress = server.Address)
    let room = open' server.Table "table"
    let (RoomId id) = room.Room
    let before = state server.Table room
    let ann = handOf before P1
    let bo = handOf before P2
    let played = ann.Head
    let credential actor = $"mock-table-{MockActor.key actor}"
    let status, _ = submit client id (credential P1) (Guid.NewGuid()) (PlayCard(CardCopyId played))
    Assert.Equal(200, status)
    let after = state server.Table room
    Assert.Equal<string list>(ann |> List.filter ((<>) played), handOf after P1)
    Assert.Equal<string list>(bo, handOf after P2)

    // Bo's delivered events carry what the table may see, never Ann's remaining hand.
    let _, boEvents = get client $"/api/rooms/{id}/events?after=0&limit=500" (Some(credential P2))
    for hidden in ann |> List.filter ((<>) played) do
        Assert.DoesNotContain(hidden, boEvents)

    // And Ann's never carry Bo's.
    let _, annEvents = get client $"/api/rooms/{id}/events?after=0&limit=500" (Some(credential P1))
    for hidden in bo do
        Assert.DoesNotContain(hidden, annEvents)

    // The game master reads both hands.
    let _, gmEvents = get client $"/api/rooms/{id}/events?after=0&limit=500" (Some(credential Gm))
    for card in ann @ bo do
        Assert.Contains(card, gmEvents)

    // A reset puts the card back.
    let rebuilt = Async.RunSynchronously(server.Table.Reset "table") |> Result.defaultWith failwith
    Assert.Equal<string list>(ann, handOf (state server.Table rebuilt) P1)

[<Fact>]
let ``a rejected command commits nothing, and a lost acknowledgement leaves the command committed once under its id`` () =
    MockFaults.clear ()
    use server = new MockServer()
    use client = new HttpClient(BaseAddress = server.Address)
    let room = open' server.Table "table"
    let (RoomId id) = room.Room
    let card = (handOf (state server.Table room) P1).Head
    let start = (state server.Table room).Sequence

    MockFaults.arm id [ Commands, Reject; Commands, DropAcknowledgement ]

    let status, body = submit client id "mock-table-p1" (Guid.NewGuid()) (PlayCard(CardCopyId card))
    Assert.Equal(422, status)
    Assert.Contains("AEVOR.MOCK.REJECTED", body)
    Assert.Equal(start, (state server.Table room).Sequence)

    let command = Guid.NewGuid()
    Assert.ThrowsAny<Exception>(fun () -> submit client id "mock-table-p1" command (PlayCard(CardCopyId card)) |> ignore) |> ignore
    let committed = (state server.Table room).Sequence
    Assert.True(committed > start, "the dropped command committed")

    // The device never saw the acknowledgement, so it asks again under the same id: the original outcome, no second event.
    let status, _ = submit client id "mock-table-p1" command (PlayCard(CardCopyId card))
    Assert.Equal(200, status)
    Assert.Equal(committed, (state server.Table room).Sequence)
    Assert.Equal(2, MockFaults.history () |> List.length)
