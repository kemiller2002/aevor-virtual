/// The Strata project (db/, AV-158) and the persistence adapter agree.
module Aevor.Foundation.Tests.SchemaTests

open System.IO
open System.Text.Json
open Xunit
open Aevor.Tests
open Aevor.Persistence

let private included =
    lazy
        (JsonDocument.Parse(Repository.read "db/strata.json").RootElement.GetProperty("include").EnumerateArray()
         |> Seq.map (fun e -> e.GetString())
         |> Set.ofSeq)

[<Fact>]
let ``strata.json lists exactly the object files under db/schema`` () =
    let files =
        Directory.GetFiles(Repository.path "db/schema", "*.sql", SearchOption.AllDirectories)
        |> Array.map (fun p -> Path.GetRelativePath(Repository.path "db", p).Replace('\\', '/'))
        |> Set.ofArray

    Assert.Equal<Set<string>>(files, included.Value)

[<Fact>]
let ``every table the adapter uses is declared in the schema`` () =
    for table in Schema.tables do
        Assert.Contains($"schema/{Schema.Name}/tables/{table}.sql", included.Value)

[<Fact>]
let ``the event log is append-only in the database`` () =
    let trigger = Repository.read "db/schema/aevor/triggers/room_event_append_only.sql"
    Assert.Contains("BEFORE UPDATE OR DELETE ON aevor.room_event", trigger)
