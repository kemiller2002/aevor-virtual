/// No participant data in the repository (DF-AEVOR-2026-0019 item 8): a research
/// export, its CSV summaries or a participant code must never be committed.
/// This runs in the build-and-test job, so a pull request that adds one fails
/// there. It cannot see what is sent by email or attached to an issue; that part
/// is recorded policy (docs/research/export-register.md).
module Aevor.Foundation.Tests.ExportGuardTests

open System.IO
open System.Text.RegularExpressions
open Xunit
open Aevor.Tests

/// Why a file looks like participant data, if it does. Source code and
/// documents may name the fields; only data files and export-named files count.
let looksLikeExport (path: string) (content: string) : string option =
    let name = Path.GetFileName(path).ToLowerInvariant()
    let extension = Path.GetExtension(name)
    let dataFile = List.contains extension [ ".json"; ".jsonl"; ".ndjson"; ".csv"; ".tsv"; ".txt"; ".log"; ".zip"; ".gz"; ".xlsx" ]

    if (dataFile || extension = "") && Regex.IsMatch(name, @"research[-_ ]?export|participants?[-_]?export|export[-_]?\d{4}") then
        Some "the file name is that of a research export"
    elif not dataFile then
        None
    elif Regex.IsMatch(content, @"\bP-[0-9a-f]{8}\b") then
        Some "it holds a participant code"
    elif content.Contains "\"schemaVersion\"" && content.Contains "\"events\"" && (content.Contains "\"Participant\"" || content.Contains "\"participants\"" || content.Contains "\"contributingParticipants\"") then
        Some "it has the shape of an export document"
    elif Regex.IsMatch(content, @"^(participant,role,experience,consent_scopes|session,(table_size|participants),)", RegexOptions.Multiline) then
        Some "it has the header of an export summary"
    else
        None

let private skipped = [ "/node_modules/"; "/bin/"; "/obj/"; "/.git/"; "/test-results/"; "/dist/" ]

[<Fact>]
let ``the guard recognises an export document, its summaries and a participant code`` () =
    let document = """{"schemaVersion":2,"events":[{"Participant":"P-0a1b2c3d"}]}"""
    Assert.True((looksLikeExport "notes/run.json" document).IsSome)
    Assert.True((looksLikeExport "data/research-export-room.json" "{}").IsSome)
    Assert.True((looksLikeExport "data/people.csv" "participant,role,experience,consent_scopes,cards_drawn\nx,player").IsSome)
    Assert.True((looksLikeExport "data/session.csv" "session,table_size,contributing_participants\nx,3,2").IsSome)
    Assert.True((looksLikeExport "data/codes.txt" "seen P-deadbeef here").IsSome)
    // A document about exports is not an export.
    Assert.True((looksLikeExport "docs/operations/research-export-handling.md" "How to handle an export").IsNone)
    // Source and documents may talk about the fields, and a placeholder is not a code.
    Assert.True((looksLikeExport "src/Export.fs" "participant,role,experience,consent_scopes").IsNone)
    Assert.True((looksLikeExport "docs/note.md" "codes look like P-0a1b2c3d").IsNone)
    Assert.True((looksLikeExport "data/example.json" """{"code":"P-xxxxxxxx"}""").IsNone)

[<Fact>]
let ``no tracked file in the repository is shaped like participant data (item 8)`` () =
    let found =
        Directory.EnumerateFiles(Repository.root.Value, "*", SearchOption.AllDirectories)
        |> Seq.filter (fun p ->
            let normal = p.Replace('\\', '/')
            not (skipped |> List.exists normal.Contains))
        |> Seq.filter (fun p -> FileInfo(p).Length < 5_000_000L)
        |> Seq.choose (fun p ->
            let content = try File.ReadAllText p with _ -> ""
            looksLikeExport p content |> Option.map (fun why -> $"{Path.GetRelativePath(Repository.root.Value, p)}: {why}"))
        |> List.ofSeq

    Assert.True(found.IsEmpty, "export-shaped files: " + String.concat "; " found)
