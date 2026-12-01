/// The fault log (OWNER-2026-12-01-01, AV-061, AV-078): faults the host's Aegis
/// boundary records are stored in aevor.fault_log with a code, an exception
/// type, a route template, a status and a correlation id, and never with a
/// message, a stack trace, a body, a credential or gameplay content. The table
/// is bounded, and a failing write never fails a request.
module Aevor.Persistence.Tests.FaultLogTests

open System
open System.IO
open System.Net.Http
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Hosting.Server.Features
open Microsoft.Extensions.Configuration
open Npgsql
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Persistence
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let run a = Async.RunSynchronously a

let postgres (test: unit -> unit) =
    match Postgres.connection with
    | None -> Assert.False(Postgres.required, "AEVOR_REQUIRE_POSTGRES is set but AEVOR_TEST_DATABASE is not")
    | Some _ -> test ()

/// Text that must never reach the table: an exception message holding private
/// gameplay content, in the shape a driver or a rule might raise.
let marker = "MARKER-9c41 Ada holds the Ace of Knives"

/// A made-up operational key for the tests (32 characters or more).
let testKey = (OperationalCorrelation.keyFrom "test-only-operational-key-0123456789abcdef").Value

let down (store: EventStore) (failure: unit -> exn) (isDown: unit -> bool) =
    { store with
        Append =
            fun room expected command decided ->
                if isDown () then
                    async { return raise (failure ()) }
                else
                    store.Append room expected command decided }

/// Every row, as its own text, read as the database owner.
let rowsOf (db: Postgres.Database) =
    use connection = db.Source.OpenConnection()
    use cmd = new NpgsqlCommand("SELECT f::text FROM aevor.fault_log f ORDER BY fault_id", connection)
    use reader = cmd.ExecuteReader()
    [ while reader.Read() do
          yield reader.GetString 0 ]

let scalar (db: Postgres.Database) (sql: string) =
    use connection = db.Source.OpenConnection()
    use cmd = new NpgsqlCommand(sql, connection)
    cmd.ExecuteScalar()

/// Faults are written after the response has been sent; wait for them.
let eventually (what: string) (condition: unit -> bool) =
    let deadline = DateTime.UtcNow.AddSeconds 10.0

    while not (condition ()) && DateTime.UtcNow < deadline do
        Thread.Sleep 50

    Assert.True(condition (), what)

let columns (db: Postgres.Database) (sql: string) =
    use connection = db.Source.OpenConnection()
    use cmd = new NpgsqlCommand(sql, connection)
    use reader = cmd.ExecuteReader()
    reader.Read() |> ignore
    [ for i in 0 .. reader.FieldCount - 1 -> if reader.IsDBNull i then "" else string (reader.GetValue i) ]

[<Fact>]
let ``a fault is stored with its code, type, route template, status and correlation, and no message text`` () =
    postgres (fun () ->
        use s = stores Postgres
        let db = Option.get s.Database
        use appSource = NpgsqlDataSource.Create db.AppConnectionString
        let failing = ref false
        // A driver-style failure, then a programming defect: both messages hold the marker.
        let failure = ref (fun () -> IOException marker :> exn)

        use server =
            new Server(s, (fun store -> down store (fun () -> failure.Value ()) (fun () -> failing.Value)), faults = PostgresFaultLog.writer appSource ignore, correlationKey = Some testKey)

        let gm, players, created = table server [ "Ada" ]
        let ada = players.Head
        failing.Value <- true
        let io = ada.Submit(CommandId(Guid.NewGuid()), roll Table)
        Assert.Equal(503, io.Status)
        failure.Value <- fun () -> InvalidOperationException marker :> exn
        let defect = ada.Submit(CommandId(Guid.NewGuid()), roll Table)
        Assert.Equal(500, defect.Status)
        failing.Value <- false

        eventually "both faults are stored" (fun () -> (rowsOf db).Length = 2)
        let (RoomId room) = created.Room

        let stored = columns db "SELECT fault_type, error_code, route, http_status::text, correlation_id, room_correlation, room_id FROM aevor.fault_log ORDER BY fault_id LIMIT 1"
        Assert.Equal<string list>([ "System.IO.IOException"; Faults.PersistenceUnavailable; "/api/rooms/{room}/commands"; "503" ], List.take 4 stored)
        Assert.NotEmpty stored[4]
        // Opaque: the room's id appears nowhere; its correlation id is the keyed HMAC, 32 hex characters.
        Assert.Equal(OperationalCorrelation.ofRoom testKey room, stored[5])
        Assert.NotEqual<string>(room, stored[5])
        Assert.Equal("", stored[6])

        let unhandled = columns db "SELECT fault_type, error_code, route, http_status::text, correlation_id, room_correlation, room_id FROM aevor.fault_log ORDER BY fault_id DESC LIMIT 1"
        Assert.Equal<string list>([ "System.InvalidOperationException"; Faults.Unexpected; "/api/rooms/{room}/commands"; "500" ], List.take 4 unhandled)
        Assert.NotEmpty unhandled[4]

        // The marker, the card it names, the credential and the raw path appear nowhere in the table.
        let table = String.concat "\n" (rowsOf db)
        Assert.DoesNotContain("MARKER", table)
        Assert.DoesNotContain("Ace of Knives", table)
        Assert.DoesNotContain(ada.Credential, table)
        Assert.DoesNotContain(gm.Credential, table)
        Assert.DoesNotContain($"/api/rooms/{room}", table)
        Assert.DoesNotContain("MARKER", String.concat "\n" server.Logs)
        Assert.DoesNotContain("MARKER", io.Body + defect.Body))

[<Fact>]
let ``the application role may insert into the fault log and nothing else`` () =
    postgres (fun () ->
        use s = stores Postgres
        let db = Option.get s.Database
        use appSource = NpgsqlDataSource.Create db.AppConnectionString

        let attempt (sql: string) =
            use connection = appSource.OpenConnection()
            use cmd = new NpgsqlCommand(sql, connection)
            cmd.ExecuteNonQuery() |> ignore

        attempt "INSERT INTO aevor.fault_log (occurred_at, fault_type, error_code, correlation_id) VALUES (now(), 'T', 'AEVOR.X', 'c')"

        for sql in [ "SELECT * FROM aevor.fault_log"; "DELETE FROM aevor.fault_log"; "UPDATE aevor.fault_log SET fault_type = 'x'"; "TRUNCATE aevor.fault_log" ] do
            let ex = Assert.Throws<PostgresException>(fun () -> attempt sql)
            Assert.Equal("42501", ex.SqlState)

        // Columns are bounded: a long text cannot be stored.
        let tooLong = Assert.Throws<PostgresException>(fun () -> attempt $"INSERT INTO aevor.fault_log (occurred_at, fault_type, error_code, correlation_id) VALUES (now(), '{String('x', 201)}', 'AEVOR.X', 'c')")
        Assert.Equal("23514", tooLong.SqlState))

[<Fact>]
let ``the fault log keeps only its newest 10000 rows`` () =
    postgres (fun () ->
        use s = stores Postgres
        let db = Option.get s.Database
        use appSource = NpgsqlDataSource.Create db.AppConnectionString

        // 10050 rows in one statement: the cap trigger runs once and trims to 10000.
        scalar db "INSERT INTO aevor.fault_log (occurred_at, fault_type, error_code, correlation_id) SELECT now(), 'T', 'AEVOR.X', 'c' || n FROM generate_series(1, 10050) n" |> ignore
        Assert.Equal(10000L, scalar db "SELECT count(*) FROM aevor.fault_log" :?> int64)
        Assert.Equal(51L, scalar db "SELECT min(fault_id) FROM aevor.fault_log" :?> int64)

        // One more through the application's own writer: the oldest goes, the count holds.
        let record: FaultRecord =
            { OccurredAt = DateTimeOffset.UtcNow
              FaultType = "System.IO.IOException"
              ErrorCode = Faults.PersistenceUnavailable
              Route = Some "/api/rooms/{room}/events"
              Status = Some 503
              CorrelationId = "after-the-cap"
              RoomCorrelation = None }

        run (PostgresFaultLog.writer appSource (fun () -> failwith "the write must succeed") record)
        Assert.Equal(10000L, scalar db "SELECT count(*) FROM aevor.fault_log" :?> int64)
        Assert.Equal(52L, scalar db "SELECT min(fault_id) FROM aevor.fault_log" :?> int64)
        Assert.Equal(1L, scalar db "SELECT count(*) FROM aevor.fault_log WHERE correlation_id = 'after-the-cap'" :?> int64))

let private unreachable = "Host=127.0.0.1;Port=1;Username=nobody;Password=made-up;Database=none;Timeout=2;Command Timeout=2"

[<Fact>]
let ``a failing fault write is swallowed and counted, and the request is answered as usual`` () =
    use s = stores Memory
    use source = NpgsqlDataSource.Create unreachable
    let failures = ref 0
    let isDown = ref false
    let failure () = IOException marker :> exn

    let writer = PostgresFaultLog.writer source (fun () -> Interlocked.Increment failures |> ignore)
    use server = new Server(s, (fun store -> down store failure (fun () -> isDown.Value)), faults = writer)
    let _, players, _ = table server [ "Ada" ]
    isDown.Value <- true
    let reply = players.Head.Submit(CommandId(Guid.NewGuid()), roll Table)
    isDown.Value <- false
    Assert.Equal(503, reply.Status)
    Assert.Equal(Faults.PersistenceUnavailable, (decode<Wire.Problem> reply).Code)
    eventually "the failed write is counted" (fun () -> failures.Value = 1)

[<Fact>]
let ``the production wiring counts a failed fault write in the operator's metrics`` () =
    let token = "test-only-wiring-token-0123456789abcdef"
    let builder = WebApplication.CreateBuilder()
    builder.WebHost.UseUrls("http://127.0.0.1:0") |> ignore

    builder.Configuration.AddInMemoryCollection(
        dict [ "Aevor:Database", unreachable; "Aevor:Operations:MetricsToken", token ]
    )
    |> ignore

    let app = Application.build builder (Application.compose builder.Configuration)
    app.StartAsync().Wait()

    try
        let address =
            match (app :> IApplicationBuilder).ServerFeatures.Get<IServerAddressesFeature>() with
            | null -> failwith "no server addresses"
            | feature -> Uri(Seq.head feature.Addresses)

        use client = new HttpClient(BaseAddress = address)

        let get (path: string) (bearer: string) =
            use request = new HttpRequestMessage(HttpMethod.Get, path)
            request.Headers.Authorization <- Headers.AuthenticationHeaderValue("Bearer", bearer)
            let response = client.SendAsync(request).Result
            int response.StatusCode, response.Content.ReadAsStringAsync().Result

        // The database is unreachable: the request fails, as a server error, without the driver's text.
        let status, body = get "/api/rooms/room-1/status" "some-credential"
        Assert.True(status >= 500, $"status {status}")
        Assert.DoesNotContain("127.0.0.1", body)

        eventually "the failed fault write is counted" (fun () ->
            match get "/api/metrics" token with
            | 200, counters -> counters.Contains "\"fault log write failed\""
            | _ -> false)
    finally
        app.StopAsync().Wait()

[<Fact>]
let ``only an Aegis fault report becomes a draft, and only its code, correlation, time and exception type are read`` () =
    let event (extra: string) =
        $"""{{"schema":"aegis/event/v1","eventType":"FaultRecorded","correlationId":"01ABC","timestamp":"2026-12-01T13:16:14.289Z","code":"AEVOR.PERSISTENCE.UNAVAILABLE","userMessage":"{marker}"{extra}}}"""

    let withheld = ",\"technicalDetails\":\"System.IO.IOException; its message is withheld: it may hold private gameplay content.\""
    let draft = FaultLog.draftOf (event withheld) |> Option.get
    Assert.Equal("System.IO.IOException", draft.FaultType)
    Assert.Equal("AEVOR.PERSISTENCE.UNAVAILABLE", draft.ErrorCode)
    Assert.Equal("01ABC", draft.CorrelationId)
    Assert.DoesNotContain("MARKER", sprintf "%A" draft)

    // Technical details that are not the withheld form are never stored.
    let text = FaultLog.draftOf (event $",\"technicalDetails\":\"{marker}\"") |> Option.get
    Assert.Equal("unknown", text.FaultType)

    Assert.True((FaultLog.draftOf "not json").IsNone)
    Assert.True((FaultLog.draftOf """{"eventType":"FaultAcknowledged","code":"A.B","correlationId":"c","timestamp":"2026-12-01T13:16:14Z"}""").IsNone)
    Assert.True((FaultLog.draftOf ((event "").Replace("AEVOR.PERSISTENCE.UNAVAILABLE", "has spaces and text"))).IsNone)

[<Fact>]
let ``purging a room deletes the fault-log rows of its correlation id, counts them in the scope, and leaves other rooms' rows`` () =
    postgres (fun () ->
        use s = stores Postgres
        let db = Option.get s.Database
        use server = new Server(s)
        let gm, _, created = table server [ "Ada" ]
        let (RoomId a) = created.Room
        let correlate = Correlation.ofRoom (Some testKey)
        let corrA = OperationalCorrelation.ofRoom testKey a
        let corrB = OperationalCorrelation.ofRoom testKey "other-room"

        let insert (corr: string) (n: int) =
            scalar db $"INSERT INTO aevor.fault_log (occurred_at, fault_type, error_code, correlation_id, room_correlation) SELECT now(), 'T', 'AEVOR.X', 'c' || n, '{corr}' FROM generate_series(1, {n}) n"
            |> ignore

        insert corrA 3
        insert corrB 2
        let scope = run (Purge.scope db.Source correlate created.Room)
        Assert.Equal(3L, scope["fault_log"])

        // Purge as the purger login, through the same path the host uses.
        let removed = run (Purge.run db.Purger correlate created.Room gm.Seat) |> Result.defaultWith failwith
        Assert.Equal(3L, removed["fault_log"])
        Assert.Equal(0L, scalar db $"SELECT count(*) FROM aevor.fault_log WHERE room_correlation = '{corrA}'" :?> int64)
        Assert.Equal(2L, scalar db $"SELECT count(*) FROM aevor.fault_log WHERE room_correlation = '{corrB}'" :?> int64)

        // The application role still may only insert.
        use appSource = NpgsqlDataSource.Create db.AppConnectionString
        use connection = appSource.OpenConnection()
        use cmd = new NpgsqlCommand("DELETE FROM aevor.fault_log", connection)
        Assert.Equal("42501", Assert.Throws<PostgresException>(fun () -> cmd.ExecuteNonQuery() |> ignore).SqlState))
