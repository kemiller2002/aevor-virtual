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

let private withDatabase (cs: string) (name: string) =
    NpgsqlConnectionStringBuilder(cs, Database = name).ConnectionString

let private admin (cs: string) (sql: string) =
    use connection = new NpgsqlConnection(withDatabase cs "postgres")
    connection.Open()
    use cmd = new NpgsqlCommand(sql, connection)
    cmd.ExecuteNonQuery() |> ignore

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

         for file in schemaFiles () do
             use cmd = new NpgsqlCommand(File.ReadAllText file, connection)
             cmd.ExecuteNonQuery() |> ignore

         AppDomain.CurrentDomain.ProcessExit.Add(fun _ ->
             NpgsqlConnection.ClearAllPools()
             admin cs $"DROP DATABASE IF EXISTS {name} WITH (FORCE)")

         name)

/// A fresh database with the schema, dropped on dispose.
type Database() =
    let cs = Option.get connection
    let name = $"aevor_t_{Guid.NewGuid():N}"
    let templateName = template.Value

    do
        lock template (fun () -> admin cs $"CREATE DATABASE {name} TEMPLATE {templateName}")

    let source = NpgsqlDataSource.Create(withDatabase cs name)

    member _.Source = source
    member _.ConnectionString = withDatabase cs name

    interface IDisposable with
        member _.Dispose() =
            source.Dispose()
            NpgsqlConnection.ClearAllPools()
            admin cs $"DROP DATABASE IF EXISTS {name} WITH (FORCE)"
