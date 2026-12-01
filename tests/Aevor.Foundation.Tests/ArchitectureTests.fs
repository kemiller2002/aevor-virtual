/// Dependency directions (docs/architecture/README.md, DF-AEVOR-2026-0001).
/// Each src project may reference only the projects and packages listed here;
/// a new project fails until it is added to this table and docs/OWNERSHIP.md.
module Aevor.Foundation.Tests.ArchitectureTests

open System.IO
open System.Xml.Linq
open Xunit
open Aevor.Tests

let private allowed =
    Map.ofList
        [ "src/Aevor.Contracts/Aevor.Contracts.fsproj", ([], [])
          "src/Aevor.Contracts.Json/Aevor.Contracts.Json.fsproj", ([ "Aevor.Contracts" ], [ "FSharp.SystemTextJson" ])
          "src/Aevor.Rules/Aevor.Rules.fsproj", ([ "Aevor.Contracts" ], [])
          "src/Aevor.Table/Aevor.Table.fsproj", ([ "Aevor.Contracts"; "Aevor.Rules" ], [])
          "src/Aevor.Research/Aevor.Research.fsproj", ([ "Aevor.Contracts"; "Aevor.Rules"; "Aevor.Table" ], [])
          "src/Aevor.Session/Aevor.Session.fsproj",
          ([ "Aevor.Contracts"; "Aevor.Contracts.Json"; "Aevor.Rules"; "Aevor.Table" ], [ "EchelonFoundry.Aegis.Core" ])
          "src/Aevor.Persistence/Aevor.Persistence.fsproj",
          ([ "Aevor.Contracts"; "Aevor.Session" ], [ "EchelonFoundry.Aegis.Core"; "Npgsql" ])
          "src/Aevor.Server/Aevor.Server.fsproj",
          ([ "Aevor.Contracts"; "Aevor.Rules"; "Aevor.Table"; "Aevor.Research"; "Aevor.Session"; "Aevor.Persistence" ],
           [ "EchelonFoundry.Aegis.Core" ])
          "src/engine/App.Engine.fsproj",
          ([ "Aevor.Contracts"; "Aevor.Contracts.Json" ], [ "EchelonFoundry.Aegis.Core"; "EchelonFoundry.Limen.Routing"; "EchelonFoundry.Limen.Contract"; "EchelonFoundry.Limen.Guest"; "EchelonFoundry.Limen.Store" ]) ]

let private name (x: XName) = x.LocalName

let private references (project: string) =
    let doc = XDocument.Load(Repository.path project)
    let items kind = doc.Descendants() |> Seq.filter (fun e -> name e.Name = kind) |> List.ofSeq

    let projects =
        items "ProjectReference"
        |> List.map (fun e -> Path.GetFileNameWithoutExtension(e.Attribute(XName.Get "Include").Value))

    let packages =
        items "PackageReference" |> List.map (fun e -> e.Attribute(XName.Get "Include").Value)

    projects, packages

[<Fact>]
let ``every src project is in the dependency table`` () =
    let found =
        Directory.GetFiles(Repository.path "src", "*.fsproj", SearchOption.AllDirectories)
        |> Array.map (fun p -> Path.GetRelativePath(Repository.root.Value, p).Replace('\\', '/'))
        |> Array.sort
        |> List.ofArray

    Assert.Equal<string list>(allowed |> Map.keys |> List.ofSeq |> List.sort, found)

[<Fact>]
let ``project and package references follow the dependency directions`` () =
    let problems =
        allowed
        |> Map.toList
        |> List.collect (fun (project, (projects, packages)) ->
            let actualProjects, actualPackages = references project

            [ for p in actualProjects do
                  if not (List.contains p projects) then
                      yield $"{project} must not reference {p}"
              for p in actualPackages do
                  if not (List.contains p packages) then
                      yield $"{project} must not reference package {p}" ])

    Assert.Empty(problems)

/// The rules engine and table domain stay pure (AV-075): no transport,
/// persistence, file system, console or browser.
[<Fact>]
let ``the rules engine and table domain use no I/O`` () =
    let banned =
        [ "System.Net"; "System.IO"; "HttpClient"; "Npgsql"; "Console."; "Environment."; "DateTime.Now"; "DateTimeOffset.Now"; "DateTimeOffset.UtcNow"; "Guid.NewGuid"; "Random(" ]

    let problems =
        [ "src/Aevor.Rules"; "src/Aevor.Table"; "src/Aevor.Contracts" ]
        |> List.collect (fun dir ->
            Directory.GetFiles(Repository.path dir, "*.fs")
            |> List.ofArray
            |> List.collect (fun file ->
                let text = File.ReadAllText file

                banned
                |> List.filter (fun b -> text.Contains b)
                |> List.map (fun b -> $"{Path.GetFileName file} uses {b}")))

    Assert.Empty(problems)

/// AV-077: tests compose deterministic randomness, live play never does. The
/// session host composes the cryptographic source; the only production use
/// of a fixed seed is the draw-rule preview over synthetic cards (AV-118),
/// which never touches a live deck.
[<Fact>]
let ``live play draws its randomness from the host's cryptographic source`` () =
    Assert.Contains("Random = HostRandom.cryptographic", File.ReadAllText(Repository.path "src/Aevor.Server/Composition.fs"))

    let sanctioned = set [ "src/Aevor.Contracts/Randomness.fs"; "src/Aevor.Rules/DrawRules.fs" ]

    let users =
        Directory.GetFiles(Repository.path "src", "*.fs", SearchOption.AllDirectories)
        |> Array.filter (fun f ->
            File.ReadAllLines f
            |> Array.filter (fun line -> not (line.TrimStart().StartsWith "//"))
            |> Array.exists (fun line -> line.Contains "RandomSource.deterministic" || line.Contains "let deterministic"))
        |> Array.map (fun f -> Path.GetRelativePath(Repository.root.Value, f).Replace('\\', '/'))
        |> Array.filter (fun f -> not (sanctioned.Contains f))

    Assert.Empty(users)
    let preview = File.ReadAllText(Repository.path "src/Aevor.Rules/DrawRules.fs")
    Assert.Contains("let random = RandomSource.deterministic 0UL\n        let cards prefix n = [ for i in 1..n -> CardCopyId $\"{prefix}{i}\" ]", preview.Replace("\r\n", "\n"))
