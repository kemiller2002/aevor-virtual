/// Stores, a running server and HTTP devices for the multi-client tests.
module Aevor.Persistence.Tests.Harness

open System
open System.Collections.Concurrent
open System.Net.Http
open System.Net.Http.Headers
open System.Text
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Hosting.Server.Features
open Microsoft.Extensions.Logging
open Aevor.Contracts
open Aevor.Session
open Aevor.Persistence
open Aevor.Server
open Aevor.Tests

type Backend =
    | Memory
    | Postgres

/// Theory data: the in-memory store always, PostgreSQL when configured.
let backends: obj array seq =
    seq {
        yield [| box Memory |]

        if Postgres.connection.IsSome then
            yield [| box Postgres |]
    }

/// xUnit reads theory data from a static member of a type.
type Data =
    static member Backends = backends

let now () = DateTimeOffset.UtcNow

type Stores =
    { Events: EventStore
      Access: AccessStore
      Checkpoints: CheckpointStore
      Database: Postgres.Database option }

    interface IDisposable with
        member this.Dispose() =
            this.Database |> Option.iter (fun d -> (d :> IDisposable).Dispose())

let stores (backend: Backend) =
    match backend with
    | Memory ->
        { Events = InMemoryEventStore.create now
          Access = InMemoryAccessStore.create ()
          Checkpoints = Checkpoints.inMemory ()
          Database = None }
    | Postgres ->
        let database = new Postgres.Database()

        { Events = Lineage.store database.Source (PostgresEventStore.create database.Source now)
          Access = PostgresAccessStore.create database.Source now
          Checkpoints = PostgresCheckpoints.create database.Source now
          Database = Some database }

/// Every log line the server wrote, at every level.
type CapturedLogs() =
    let lines = ConcurrentQueue<string>()
    member _.Lines = lines |> List.ofSeq

    interface ILoggerProvider with
        member _.CreateLogger(category: string) =
            { new ILogger with
                member _.BeginScope(_) = null
                member _.IsEnabled _ = true

                member _.Log(level, _, state, ex, formatter) =
                    lines.Enqueue $"{level} {category} {formatter.Invoke(state, ex)} {ex}" }

        member _.Dispose() = ()

let aegis = Faults.configure [ Aegis.Sinks.noOp ]

/// The metrics token every test server uses unless told otherwise: made up for
/// the tests, 32 characters or more.
[<Literal>]
let TestMetricsToken = "test-only-metrics-token-0123456789abcdef"
let TestReviewerToken = "test-only-reviewer-token-0123456789abcdef"
let TestReviewerName = "Test Reviewer"
let TestCustodianToken = "test-only-custodian-token-0123456789abcdef"

/// A synthetic custody record for tests: made-up values, a register in a throwaway file.
let syntheticCustody () : CustodyConfig option =
    Composition.custodyFrom "synthetic test storage (not real)" "synthetic backups expire after 35 days" (System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"aevor-register-{System.Guid.NewGuid():N}.json")) TestCustodianToken

/// A running server on a loopback port over the given stores.
type Server
    (
        stores: Stores,
        ?wrap: EventStore -> EventStore,
        ?researchSalt: string,
        ?faults: FaultWriter,
        ?metricsToken: string option,
        ?reviewer: ReviewerConfig option,
        ?custody: CustodyConfig option,
        ?available: PackageRevision -> bool,
        ?correlationKey: CorrelationKey option
    ) =
    let logs = new CapturedLogs()
    let builder = WebApplication.CreateBuilder()

    do
        builder.WebHost.UseUrls("http://127.0.0.1:0") |> ignore
        builder.Logging.ClearProviders().AddProvider(logs).SetMinimumLevel(LogLevel.Trace) |> ignore

    let store = (defaultArg wrap id) stores.Events

    // With a fault writer the host records faults as production does: Aegis's
    // sink feeds it and the request middleware flushes it.
    let hostAegis =
        match faults with
        | Some write -> Faults.configure [ FaultLog.sink write ]
        | None -> aegis

    let correlationKey = defaultArg correlationKey None

    let host =
        { Composition.host store stores.Checkpoints stores.Access TestRules.decide (Composition.context now) hostAegis with
            FaultLog = faults
            CorrelationKey = correlationKey
            MetricsToken = defaultArg metricsToken (Some TestMetricsToken)
            Custody = defaultArg custody (syntheticCustody ())
            Reviewer = defaultArg reviewer (Composition.reviewerFrom TestReviewerName TestReviewerToken)
            Recovery =
                stores.Database
                |> Option.map (fun d -> Recovery.port d.Source (TestRules.catalog >> Option.isSome))
            Family = stores.Database |> Option.map (fun d -> Family.port d.Source (Some d.Purger) (Correlation.ofRoom correlationKey))
            Available = (fun r -> (TestRules.catalog >> Option.isSome) r && (defaultArg available (fun _ -> true)) r)
            Packages = TestRules.catalog
            ResearchSalt = Composition.researchSaltFrom (defaultArg researchSalt Server.TestResearchSalt) }

    let app = Application.build builder host
    do app.StartAsync().Wait()

    let address =
        let addresses = (app :> IApplicationBuilder).ServerFeatures.Get<IServerAddressesFeature>()

        match addresses with
        | null -> failwith "no server addresses"
        | feature -> Uri(Seq.head feature.Addresses)

    /// The research-export salt every test server uses unless told otherwise.
    static member TestResearchSalt = "test-research-salt-0123456789"
    member _.Address = address
    member _.Logs = logs.Lines

    interface IDisposable with
        member _.Dispose() =
            app.StopAsync().Wait()
            (app :> IDisposable).Dispose()

/// What a device saw on the wire: status and raw body text.
type Reply = { Status: int; Body: string }

let decode<'T> (reply: Reply) =
    match Codec.decode<'T> reply.Body with
    | Ok value -> value
    | Error problem -> failwith $"{reply.Status} {problem}: {reply.Body}"

/// One phone or laptop. Every body it receives is kept, so a test can
/// inspect a seat's traffic for leaks (AV-061).
type Device(server: Server) =
    let client = new HttpClient(BaseAddress = server.Address)
    let traffic = ConcurrentQueue<string>()
    member val Room = RoomId "" with get, set
    member val Seat = SeatId "" with get, set
    member val Credential = "" with get, set
    member _.Traffic = traffic |> List.ofSeq

    member this.Send(method: HttpMethod, path: string, ?body: string, ?bearer: string) =
        task {
            use request = new HttpRequestMessage(method, path)

            match defaultArg bearer this.Credential with
            | "" -> ()
            | token -> request.Headers.Authorization <- AuthenticationHeaderValue("Bearer", token)

            match body with
            | Some text -> request.Content <- new StringContent(text, Encoding.UTF8, "application/json")
            | None -> ()

            use! response = client.SendAsync request
            let! text = response.Content.ReadAsStringAsync()
            traffic.Enqueue text
            return { Status = int response.StatusCode; Body = text }
        }
        |> fun t -> t.Result

    /// The Cache-Control header of a GET (research reads must not be cached).
    member this.CacheControlOf(path: string) =
        task {
            use request = new HttpRequestMessage(HttpMethod.Get, path)
            request.Headers.Authorization <- AuthenticationHeaderValue("Bearer", this.Credential)
            use! response = client.SendAsync request
            return string response.Headers.CacheControl
        }
        |> fun t -> t.Result

    /// GET /api/metrics with the operator's token (not a seat credential).
    member this.Metrics() =
        this.Send(HttpMethod.Get, "/api/metrics", bearer = TestMetricsToken)

    member this.RoomPath(suffix: string) =
        let (RoomId room) = this.Room
        $"/api/rooms/{room}{suffix}"

    member this.Submit(id: CommandId, command: RoomCommand) =
        this.Send(
            HttpMethod.Post,
            this.RoomPath "/commands",
            Codec.encode ({ CommandId = id; BasedOn = Sequence.zero; Command = command }: Wire.Submit)
        )

    member this.Command(command: RoomCommand) =
        decode<CommandOutcome> (this.Submit(CommandId(Guid.NewGuid()), command))

    member this.Events(after: Sequence, ?limit: int) =
        this.Send(HttpMethod.Get, this.RoomPath $"/events?after={Sequence.value after}&limit={defaultArg limit 200}")

    member this.Outcome(CommandId id) =
        this.Send(HttpMethod.Get, this.RoomPath $"/outcomes/{id}")

    interface IDisposable with
        member _.Dispose() = client.Dispose()

let rules = TestRules.revision

/// The GM creates a room; the returned invite is shared with the players.
let createRoom (gm: Device) =
    let reply =
        gm.Send(HttpMethod.Post, "/api/rooms", Codec.encode ({ Name = "Night one"; Rules = Some rules; DisplayName = None }: Wire.CreateRoom))

    let created = decode<Wire.RoomCreated> reply
    gm.Room <- created.Room
    gm.Seat <- created.Seat
    gm.Credential <- created.Credential
    created

let joinReply (device: Device) (room: RoomId) (invite: string) (name: string) =
    device.Room <- room

    device.Send(
        HttpMethod.Post,
        device.RoomPath "/join",
        Codec.encode ({ CommandId = CommandId(Guid.NewGuid()); Invite = invite; DisplayName = name }: Wire.Join)
    )

let join (device: Device) (room: RoomId) (invite: string) (name: string) =
    let joined = decode<Wire.Joined> (joinReply device room invite name)
    device.Seat <- Option.get joined.Seat
    device.Credential <- Option.get joined.Credential

let accepted (outcome: CommandOutcome) =
    match outcome with
    | Accepted ack -> ack
    | Rejected r -> failwith $"{r.Code}: {r.Explanation}"

let roll audience =
    RollDice
        { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 1; Operation = None }
          Audience = audience
          ManualFaces = None; Preset = None }

/// A character the device's seat adds for itself; returns its id.
let character (device: Device) =
    let ack = device.Command(AddCharacter("Hero", Some device.Seat)) |> accepted
    let page = decode<CatchUpResponse> (device.Events(Sequence(Sequence.value ack.Last - 1L)))

    page.Events
    |> List.pick (fun e ->
        match e.Event with
        | Some(CharacterAdded(id, _, _)) -> Some id
        | _ -> None)

/// A started table: a GM and the given players, seated.
let table (server: Server) (names: string list) =
    let gm = new Device(server)
    let created = createRoom gm

    let players =
        names
        |> List.map (fun name ->
            let device = new Device(server)
            join device created.Room created.Invite name
            device)

    gm.Command StartSession |> accepted |> ignore
    gm, players, created
