/// Requirement traceability (WI-0001, EQ-084). docs/requirements.md is the
/// authoritative text: every AV ID in it must be in requirements/av-catalog.json
/// with the same stage and text, and must be named by an open or complete
/// Praxis work item. Each ID is allocated to exactly one implementation
/// package work item (docs/OWNERSHIP.md).
module Aevor.Foundation.Tests.TraceabilityTests

open System.Text.Json
open System.Text.RegularExpressions
open Xunit
open Aevor.Tests

type private Row = { Id: string; Stage: string; Text: string }

let private documented =
    lazy
        (Regex.Matches(Repository.read "docs/requirements.md", @"^\| (AV-\d{3}) \| ([PEC]) \| (.+?) \|\s*$", RegexOptions.Multiline)
         |> Seq.map (fun m ->
             { Id = m.Groups[1].Value
               Stage = m.Groups[2].Value
               Text = m.Groups[3].Value.Trim() })
         |> List.ofSeq)

let private stageFact =
    Map.ofList [ "P", "stage-pilot"; "E", "stage-experiments"; "C", "stage-campaign" ]

type private Entry =
    { Id: string
      Name: string
      Facts: string list
      Notes: string }

let private catalogue =
    lazy
        (let doc = JsonDocument.Parse(Repository.read "requirements/av-catalog.json")

         doc.RootElement.GetProperty("requirements").EnumerateArray()
         |> Seq.map (fun r ->
             { Id = r.GetProperty("id").GetString()
               Name = r.GetProperty("name").GetString()
               Facts =
                 r.GetProperty("appliesWhen").EnumerateArray()
                 |> Seq.map (fun f -> f.GetProperty("fact").GetString())
                 |> List.ofSeq
               Notes = r.GetProperty("notes").GetString() })
         |> List.ofSeq)

type private WorkItem =
    { Id: string
      Status: string
      Tags: string list
      Named: Set<string> }

let private workItems =
    lazy
        (let doc = JsonDocument.Parse(Repository.read ".ros/work/queue.json")

         doc.RootElement.GetProperty("items").EnumerateArray()
         |> Seq.map (fun i ->
             let text = i.GetProperty("title").GetString() + " " + i.GetProperty("description").GetString()

             { Id = i.GetProperty("id").GetString()
               Status = i.GetProperty("status").GetString()
               Tags = i.GetProperty("tags").EnumerateArray() |> Seq.map (fun t -> t.GetString()) |> List.ofSeq
               Named = Regex.Matches(text, @"AV-\d{3}") |> Seq.map (fun m -> m.Value) |> Set.ofSeq })
         |> List.ofSeq)

let private isOpenOrComplete (item: WorkItem) = item.Status <> "abandoned"

[<Fact>]
let ``the requirements document defines 165 unique AV IDs`` () =
    let ids = documented.Value |> List.map (fun r -> r.Id)
    Assert.Equal<int>(165, ids.Length)
    Assert.Equal<int>(ids.Length, (List.distinct ids).Length)

[<Fact>]
let ``every documented ID is in the catalogue with its stage and verbatim text, and nothing else is`` () =
    let entries = catalogue.Value |> List.map (fun e -> e.Id, e) |> Map.ofList

    let problems =
        documented.Value
        |> List.choose (fun row ->
            match entries.TryFind row.Id with
            | None -> Some $"{row.Id} is missing from requirements/av-catalog.json"
            | Some e when e.Name <> row.Text -> Some $"{row.Id} text differs from docs/requirements.md"
            | Some e when e.Facts <> [ stageFact[row.Stage] ] -> Some $"{row.Id} stage is not {row.Stage}"
            | Some _ -> None)

    let extra =
        catalogue.Value
        |> List.filter (fun e -> not (documented.Value |> List.exists (fun r -> r.Id = e.Id)))
        |> List.map (fun e -> $"{e.Id} is catalogued but not in docs/requirements.md")

    Assert.Empty(problems @ extra)

[<Fact>]
let ``every documented ID is named by an open or complete work item`` () =
    let named = workItems.Value |> List.filter isOpenOrComplete |> List.map (fun w -> w.Named) |> Set.unionMany

    let unnamed =
        documented.Value |> List.map (fun r -> r.Id) |> List.filter (fun id -> not (named.Contains id))

    Assert.Empty(unnamed)

[<Fact>]
let ``every documented ID is allocated to exactly one implementation package work item`` () =
    let packages =
        workItems.Value
        |> List.filter (fun w -> isOpenOrComplete w && List.contains "implementation-package" w.Tags)

    let problems =
        documented.Value
        |> List.choose (fun row ->
            match packages |> List.filter (fun w -> w.Named.Contains row.Id) with
            | [ _ ] -> None
            | [] -> Some $"{row.Id}: no implementation package"
            | many -> Some $"""{row.Id}: {many |> List.map (fun w -> w.Id) |> String.concat ", "}""")

    Assert.Empty(problems)

[<Fact>]
let ``the catalogue's allocation agrees with the package work items`` () =
    let packages =
        workItems.Value
        |> List.filter (fun w -> isOpenOrComplete w && List.contains "implementation-package" w.Tags)

    let problems =
        catalogue.Value
        |> List.choose (fun e ->
            let allocated = Regex.Match(e.Notes, @"Allocated to (EQ-\d{3})").Groups[1].Value.ToLowerInvariant()

            match packages |> List.tryFind (fun w -> w.Named.Contains e.Id) with
            | Some w when List.contains allocated w.Tags -> None
            | Some w -> Some $"{e.Id}: catalogue says {allocated}, {w.Id} is tagged {w.Tags}"
            | None -> Some $"{e.Id}: no package work item")

    Assert.Empty(problems)
