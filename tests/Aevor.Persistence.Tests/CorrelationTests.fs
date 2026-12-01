/// Operational correlation, retention and the metrics token (OWNER decision 18,
/// AV-061, AV-078): fault-log rows are tied to a room only by an opaque keyed id
/// that stays out of exports and metrics, the log expires at 14 days or 10000
/// rows, nothing sensitive is stored, and a restart with a new metrics secret
/// retires the old one.
module Aevor.Persistence.Tests.CorrelationTests

open System
open System.IO
open System.Net.Http
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Hosting.Server.Features
open Microsoft.Extensions.Configuration
open Npgsql
open Xunit
open Aevor.Contracts
open Aevor.Research
open Aevor.Session
open Aevor.Persistence
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Persistence.Tests.FaultLogTests
open Aevor.Tests

let private roomOf (RoomId room) = room

[<Fact>]
let ``the correlation id is a keyed, opaque hash of the room, and without a key none is recorded`` () =
    let a = OperationalCorrelation.ofRoom testKey "room-a"
    let b = OperationalCorrelation.ofRoom testKey "room-b"
    let other = (OperationalCorrelation.keyFrom "another-test-only-key-0123456789abcdef0").Value
    Assert.Matches("^[0-9a-f]{32}$", a)
    Assert.NotEqual<string>(a, b)
    Assert.Equal<string>(a, OperationalCorrelation.ofRoom testKey "room-a")
    Assert.NotEqual<string>(a, OperationalCorrelation.ofRoom other "room-a")
    Assert.DoesNotContain("room-a", a)
    Assert.True((OperationalCorrelation.keyFrom "too-short").IsNone)
    Assert.True((Correlation.ofRoom None (RoomId "room-a")).IsNone)

[<Fact>]
let ``deploy/room-correlation.sh computes the id the host stores, from the key in the environment only`` () =
    let script = Path.Combine(Postgres.repository.Value, "deploy", "room-correlation.sh")
    let info = Diagnostics.ProcessStartInfo("bash", [ script; "room-a" ], RedirectStandardOutput = true, RedirectStandardError = true)
    info.Environment["AEVOR__OPERATIONS__CORRELATIONKEY"] <- "test-only-operational-key-0123456789abcdef"
    use proc = Diagnostics.Process.Start info
    let output = proc.StandardOutput.ReadToEnd().Trim()
    proc.WaitForExit()
    Assert.Equal(0, proc.ExitCode)
    Assert.Equal<string>(OperationalCorrelation.ofRoom testKey "room-a", output)

[<Fact>]
let ``the correlation id stays out of research exports, metrics and every response a seat sees`` () =
    postgres (fun () ->
        use s = stores Postgres
        let db = Option.get s.Database
        use appSource = NpgsqlDataSource.Create db.AppConnectionString
        let failing = ref false

        use server =
            new Server(
                s,
                (fun store -> down store (fun () -> IOException marker :> exn) (fun () -> failing.Value)),
                faults = PostgresFaultLog.writer appSource ignore,
                correlationKey = Some testKey
            )

        let gm, players, created = table server [ "Ada" ]
        let ada = players.Head
        ada.Command(RecordConsent { Scopes = [ ShareFlags; ShareInExport ]; Experience = Some Familiar }) |> accepted |> ignore
        ada.Command(FlagFriction RuleLookup) |> accepted |> ignore
        failing.Value <- true
        Assert.Equal(503, (ada.Submit(CommandId(Guid.NewGuid()), roll Table)).Status)
        failing.Value <- false
        eventually "the fault is stored" (fun () -> (rowsOf db).Length = 1)
        let corr = OperationalCorrelation.ofRoom testKey (roomOf created.Room)
        Assert.Equal(1L, scalar db $"SELECT count(*) FROM aevor.fault_log WHERE room_correlation = '{corr}'" :?> int64)

        let exported = gm.Send(HttpMethod.Get, gm.RoomPath "/research-export")
        Assert.Equal(200, exported.Status)
        let metrics = (gm.Metrics()).Body
        let seen =
            [ exported.Body; metrics ] @ gm.Traffic @ ada.Traffic @ [ (gm.Send(HttpMethod.Get, gm.RoomPath "/status")).Body ]

        for body in seen do
            Assert.DoesNotContain(corr, body)

        // A metric name is only fixed words and codes, never an id of any kind.
        for name in (decode<Map<string, int64>> (gm.Metrics())).Keys do
            Assert.DoesNotContain(corr, name)
            Assert.DoesNotContain(roomOf created.Room, name))

[<Fact>]
let ``a fault row older than 14 days goes, the 10000-row cap still holds, and expiry runs without a new fault`` () =
    postgres (fun () ->
        use s = stores Postgres
        let db = Option.get s.Database
        use appSource = NpgsqlDataSource.Create db.AppConnectionString

        let insertAt (age: string) (n: int) (tag: string) =
            scalar db $"INSERT INTO aevor.fault_log (occurred_at, fault_type, error_code, correlation_id) SELECT now() - interval '{age}', 'T', 'AEVOR.X', '{tag}' || n FROM generate_series(1, {n}) n" |> ignore

        let count (where: string) = scalar db $"SELECT count(*) FROM aevor.fault_log WHERE {where}" :?> int64
        insertAt "15 days" 3 "old"
        insertAt "13 days" 2 "recent"
        // The trigger already ran for those statements: only the fresh rows remain.
        Assert.Equal(0L, count "correlation_id LIKE 'old%'")
        Assert.Equal(2L, count "correlation_id LIKE 'recent%'")

        // Expiry on its own (the host's hourly call), not triggered by an insert: age the rows in place.
        scalar db "ALTER TABLE aevor.fault_log DISABLE TRIGGER fault_log_cap" |> ignore
        insertAt "20 days" 4 "stale"
        scalar db "ALTER TABLE aevor.fault_log ENABLE TRIGGER fault_log_cap" |> ignore
        Assert.Equal(4L, count "correlation_id LIKE 'stale%'")
        Assert.Equal(4L, run (PostgresFaultLog.expire appSource))
        Assert.Equal(0L, count "correlation_id LIKE 'stale%'")
        Assert.Equal(2L, count "correlation_id LIKE 'recent%'")

        // Whichever removes a row first: 10001 fresh rows keep 10000, and an old row among them goes too.
        scalar db "ALTER TABLE aevor.fault_log DISABLE TRIGGER fault_log_cap" |> ignore
        insertAt "1 hour" 10000 "fresh"
        insertAt "16 days" 1 "ancient"
        scalar db "ALTER TABLE aevor.fault_log ENABLE TRIGGER fault_log_cap" |> ignore
        run (PostgresFaultLog.expire appSource) |> ignore
        Assert.Equal(0L, count "correlation_id LIKE 'ancient%'")
        Assert.Equal(10000L, count "true")
        Assert.Equal(0L, count "correlation_id LIKE 'recent%'") // the two oldest of the newest-10000 window made way
        )

[<Fact>]
let ``nothing sensitive reaches the table: not a credential, a card, a body, free text or the raw path`` () =
    postgres (fun () ->
        use s = stores Postgres
        let db = Option.get s.Database
        use appSource = NpgsqlDataSource.Create db.AppConnectionString
        let failing = ref false
        let secretCard = "Ace-of-Knives-PRIVATE-CARD"
        let freeText = "free text the player typed: my hidden plan"
        let thrownRef = ref (fun () -> IOException "unset" :> exn)

        use server =
            new Server(
                s,
                (fun store -> down store (fun () -> thrownRef.Value ()) (fun () -> failing.Value)),
                faults = PostgresFaultLog.writer appSource ignore,
                correlationKey = Some testKey
            )

        let gm, players, created = table server [ "Ada" ]
        let ada = players.Head
        let body = Codec.encode ({ CommandId = CommandId(Guid.NewGuid()); BasedOn = Sequence.zero; Command = roll Table }: Wire.Submit)
        failing.Value <- true

        // Driver-style and defect-style failures whose messages carry a credential, a card and free text.
        for failure in
            [ (fun () -> IOException $"Bearer {ada.Credential} {secretCard} {freeText}" :> exn)
              (fun () -> InvalidOperationException $"{ada.Credential} {secretCard} {freeText}" :> exn) ] do
            thrownRef.Value <- failure
            ada.Send(HttpMethod.Post, ada.RoomPath "/commands", body) |> ignore

        eventually "both faults are stored" (fun () -> (rowsOf db).Length = 2)
        let table = String.concat "\n" (rowsOf db)

        for secret in [ ada.Credential; gm.Credential; secretCard; freeText; "hidden plan"; roomOf created.Room; "/commands\"" ] do
            Assert.DoesNotContain(secret, table)

        // Free text in the URL (a room "id" that is not one) is neither stored nor hashed.
        let odd = ada.Send(HttpMethod.Post, "/api/rooms/my%20secret%20plan/commands", body)
        eventually "the odd route is answered" (fun () -> odd.Status > 0)
        System.Threading.Thread.Sleep 500
        Assert.DoesNotContain("secret plan", String.concat "\n" (rowsOf db))
        // Only three kinds of column hold text, each bounded and shaped: type, code, template.
        Assert.Equal(0L, scalar db "SELECT count(*) FROM aevor.fault_log WHERE route NOT LIKE '/api/%{room}%' AND route IS NOT NULL" :?> int64)
        Assert.Equal(0L, scalar db "SELECT count(*) FROM aevor.fault_log WHERE room_id IS NOT NULL" :?> int64))

let private appWithToken (token: string) =
    let builder = WebApplication.CreateBuilder()
    builder.WebHost.UseUrls("http://127.0.0.1:0") |> ignore
    builder.Configuration.AddInMemoryCollection(dict [ "Aevor:Store", "memory"; "Aevor:Operations:MetricsToken", token ]) |> ignore
    let app = Application.build builder (Application.compose builder.Configuration)
    app.StartAsync().Wait()

    let address =
        match (app :> IApplicationBuilder).ServerFeatures.Get<IServerAddressesFeature>() with
        | null -> failwith "no server addresses"
        | feature -> Uri(Seq.head feature.Addresses)

    app, new HttpClient(BaseAddress = address)

let private status (client: HttpClient) (token: string) =
    use request = new HttpRequestMessage(HttpMethod.Get, "/api/metrics")
    request.Headers.Authorization <- Headers.AuthenticationHeaderValue("Bearer", token)
    int (client.SendAsync(request).Result).StatusCode

[<Fact>]
let ``rotating the metrics token means restarting with a new secret: the old one then gets 401 and the new one 200`` () =
    let oldToken = "test-only-old-metrics-token-0123456789ab"
    let newToken = "test-only-new-metrics-token-0123456789ab"
    let before, beforeClient = appWithToken oldToken

    try
        Assert.Equal(200, status beforeClient oldToken)
        Assert.Equal(401, status beforeClient newToken)
    finally
        beforeClient.Dispose()
        before.StopAsync().Wait()

    // The restart: a new process with the new secret, and nothing else changed.
    let after, afterClient = appWithToken newToken

    try
        Assert.Equal(401, status afterClient oldToken)
        Assert.Equal(200, status afterClient newToken)
    finally
        afterClient.Dispose()
        after.StopAsync().Wait()

[<Theory>]
[<InlineData("")>]
[<InlineData("test-only-correlation-key-0123456789abcdef")>]
let ``an unset or long enough correlation key is accepted`` (key: string) =
    let setting (k: string) =
        match k with
        | "Aevor:Store" -> "memory"
        | "Aevor:Operations:CorrelationKey" -> key
        | _ -> ""

    Assert.Empty(Settings.problems setting)

[<Fact>]
let ``a correlation key shorter than 32 characters is refused, naming the key and never the value`` () =
    let short = "tiny-correlation-9"

    let setting (k: string) =
        match k with
        | "Aevor:Store" -> "memory"
        | "Aevor:Operations:CorrelationKey" -> short
        | _ -> ""

    let problems = Settings.problems setting |> String.concat "\n"
    Assert.Contains("Aevor:Operations:CorrelationKey", problems)
    Assert.Contains("AEVOR__OPERATIONS__CORRELATIONKEY", problems)
    Assert.DoesNotContain(short, problems)
