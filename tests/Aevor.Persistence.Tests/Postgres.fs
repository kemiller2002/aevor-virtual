/// PostgreSQL for the store tests (DF-AEVOR-2026-0010): when
/// AEVOR_TEST_DATABASE holds a connection string to a server where the role
/// may create databases, a template database is built once from the Strata
/// project in db/ and every test gets its own copy. Without it, only the
/// in-memory cases run; the PostgreSQL CI job sets AEVOR_REQUIRE_POSTGRES so
/// a missing database fails instead of passing quietly.
module Aevor.Persistence.Tests.Postgres

open System
open System.IO
open System.Text.Json
open Npgsql

let connection =
    match Environment.GetEnvironmentVariable "AEVOR_TEST_DATABASE" with
    | null -> None
    | value when String.IsNullOrWhiteSpace value -> None
    | value -> Some value

let required =
    Environment.GetEnvironmentVariable "AEVOR_REQUIRE_POSTGRES" = "1"

let repository =
    lazy
        (let rec up (dir: DirectoryInfo) =
            if File.Exists(Path.Combine(dir.FullName, "App.slnx")) then dir.FullName
            else
                match dir.Parent with
                | null -> failwith "App.slnx not found above the test directory"
                | parent -> up parent

         up (DirectoryInfo AppContext.BaseDirectory))

/// The Strata project's object files in dependency order: the room table,
/// the other tables, indexes, routines, triggers.
let schemaFiles () =
    let db = Path.Combine(repository.Value, "db")
    use manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(db, "strata.json")))

    let files =
        manifest.RootElement.GetProperty("include").EnumerateArray()
        |> Seq.map (fun e -> e.GetString() |> string)
        |> List.ofSeq

    let rank (file: string) =
        if file.EndsWith "/tables/room.sql" then 0
        elif file.Contains "/tables/" then 1
        elif file.Contains "/indexes/" then 2
        elif file.Contains "/routines/" then 3 // a SQL routine's body names tables
        else 4

    files |> List.sortBy (fun f -> rank f, f) |> List.map (fun f -> Path.Combine(db, f))

/// db/migrations/*.sql in name order: what deploy/migrate.sh applies after the baseline.
let migrationFiles () =
    let dir = Path.Combine(repository.Value, "db", "migrations")

    if Directory.Exists dir then
        Directory.GetFiles(dir, "*.sql") |> Array.sort |> List.ofArray
    else
        []

let private withDatabase (cs: string) (name: string) =
    NpgsqlConnectionStringBuilder(cs, Database = name).ConnectionString

let private admin (cs: string) (sql: string) =
    use connection = new NpgsqlConnection(withDatabase cs "postgres")
    connection.Open()
    use cmd = new NpgsqlCommand(sql, connection)
    cmd.ExecuteNonQuery() |> ignore

/// Drops a test database. FORCE has to end sessions of other logins (the
/// application and purge logins), which this login may not signal: a pooled
/// connection that is still closing makes PostgreSQL answer 42501 ("permission
/// denied to terminate process"). That race made unrelated tests fail
/// intermittently, so retry briefly; a real permission problem still fails.
let private dropDatabase (cs: string) (name: string) =
    let rec attempt n =
        try
            admin cs $"DROP DATABASE IF EXISTS {name} WITH (FORCE)"
        with :? PostgresException as e when e.SqlState = "42501" && n < 40 ->
            NpgsqlConnection.ClearAllPools()
            Threading.Thread.Sleep 150
            attempt (n + 1)

    attempt 1

/// The application's login: reads, inserts and the few updates it needs,
/// never DELETE (DF-AEVOR-2026-0012).
[<Literal>]
let AppLogin = "aevor_test_app"

/// A login in aevor_purger, for the purge path's tests.
[<Literal>]
let PurgeLogin = "aevor_test_purger"

let private run = Guid.NewGuid().ToString("N").Substring(0, 8)

let private template =
    lazy
        (let cs = Option.get connection
         let name = $"aevor_tpl_{run}"
         admin cs $"CREATE DATABASE {name}"
         use source = NpgsqlDataSource.Create(withDatabase cs name)
         use connection = source.OpenConnection()

         use create = new NpgsqlCommand("CREATE SCHEMA aevor", connection)
         create.ExecuteNonQuery() |> ignore

         // The purge role and a login in it (DF-AEVOR-2026-0012); roles are
         // cluster-wide, so they are created once and reused.
         admin
             cs
             $"""DO $$BEGIN
                   IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'aevor_purger') THEN CREATE ROLE aevor_purger NOLOGIN; END IF;
                   IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{AppLogin}') THEN
                     CREATE ROLE {AppLogin} LOGIN PASSWORD '{AppLogin}';
                   END IF;
                   IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{PurgeLogin}') THEN
                     CREATE ROLE {PurgeLogin} LOGIN PASSWORD '{PurgeLogin}' IN ROLE aevor_purger;
                   END IF;
                 END$$"""

         for file in schemaFiles () @ migrationFiles () do
             use cmd = new NpgsqlCommand(File.ReadAllText file, connection)
             cmd.ExecuteNonQuery() |> ignore

         // The application role of DF-AEVOR-2026-0012: no DELETE anywhere.
         use usage =
             new NpgsqlCommand(
                 $"GRANT USAGE ON SCHEMA aevor TO aevor_purger, {AppLogin};
                   GRANT SELECT, INSERT ON ALL TABLES IN SCHEMA aevor TO {AppLogin};
                   GRANT UPDATE ON aevor.room, aevor.seat_credential, aevor.room_invite, aevor.seat_recovery TO {AppLogin};
                   REVOKE ALL ON aevor.fault_log FROM {AppLogin};
                   GRANT INSERT ON aevor.fault_log TO {AppLogin};
                   REVOKE ALL ON FUNCTION aevor.fault_log_expire() FROM PUBLIC;
                   REVOKE ALL ON FUNCTION aevor.fault_log_scope(text) FROM PUBLIC;
                   GRANT EXECUTE ON FUNCTION aevor.fault_log_expire() TO {AppLogin};
                   GRANT EXECUTE ON FUNCTION aevor.fault_log_scope(text) TO {AppLogin};
                   REVOKE ALL ON FUNCTION aevor.purge_fault_log(text) FROM PUBLIC;
                   GRANT EXECUTE ON FUNCTION aevor.purge_fault_log(text) TO aevor_purger",
                 connection
             )

         usage.ExecuteNonQuery() |> ignore

         AppDomain.CurrentDomain.ProcessExit.Add(fun _ ->
             NpgsqlConnection.ClearAllPools()
             dropDatabase cs name)

         name)

/// A fresh database with the schema, dropped on dispose.
type Database() =
    let cs = Option.get connection
    let name = $"aevor_t_{Guid.NewGuid():N}"
    let templateName = template.Value

    do
        lock template (fun () -> admin cs $"CREATE DATABASE {name} TEMPLATE {templateName}")

    let source = NpgsqlDataSource.Create(withDatabase cs name)

    let purger =
        NpgsqlDataSource.Create(
            NpgsqlConnectionStringBuilder(withDatabase cs name, Username = PurgeLogin, Password = PurgeLogin).ConnectionString
        )

    member _.Source = source
    member _.Purger = purger
    member _.AppConnectionString =
        NpgsqlConnectionStringBuilder(withDatabase cs name, Username = AppLogin, Password = AppLogin).ConnectionString
    member _.ConnectionString = withDatabase cs name

    interface IDisposable with
        member _.Dispose() =
            source.Dispose()
            purger.Dispose()
            NpgsqlConnection.ClearAllPools()
            dropDatabase cs name
