/// The release-readiness checklist (EQ-090, docs/release/READINESS.md)
/// accounts for every catalogued requirement exactly once, and its curated
/// statuses name only catalogued requirements and known statuses.
module Aevor.Foundation.Tests.ReadinessTests

open System.Text.Json
open System.Text.RegularExpressions
open Xunit
open Aevor.Tests

let private catalogue =
    lazy
        (JsonDocument.Parse(Repository.read "requirements/av-catalog.json").RootElement.GetProperty("requirements").EnumerateArray()
         |> Seq.map (fun r -> r.GetProperty("id").GetString())
         |> List.ofSeq)

[<Fact>]
let ``the checklist lists every requirement once`` () =
    let text = Repository.read "docs/release/READINESS.md"
    let all = text.Substring(text.IndexOf "## Every requirement")

    let listed =
        Regex.Matches(all, @"^\| (AV-\d{3}) \|", RegexOptions.Multiline)
        |> Seq.map (fun m -> m.Groups[1].Value)
        |> List.ofSeq

    Assert.Equal<string list>(catalogue.Value, listed)

[<Fact>]
let ``curated statuses name catalogued requirements and known statuses`` () =
    let curated = JsonDocument.Parse(Repository.read "docs/release/readiness.json").RootElement.GetProperty("requirements")
    let known = set [ "tested"; "partial"; "untested"; "open"; "deferred" ]
    let ids = set catalogue.Value

    let problems =
        curated.EnumerateObject()
        |> Seq.choose (fun e ->
            match e.Value.TryGetProperty "status" with
            | _ when not (ids.Contains e.Name) -> Some $"{e.Name} is not catalogued"
            | true, s when not (known.Contains(s.GetString())) -> Some $"{e.Name}: unknown status {s.GetString()}"
            | _ -> None)
        |> List.ofSeq

    Assert.Empty(problems)
