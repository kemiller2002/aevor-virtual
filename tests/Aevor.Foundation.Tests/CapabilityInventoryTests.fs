/// The capability inventory (AV-152, AV-165): its release pins equal what the
/// repository actually consumes, and every system not adopted has a reason
/// and a revisit condition.
module Aevor.Foundation.Tests.CapabilityInventoryTests

open System.IO
open System.Security.Cryptography
open System.Text.Json
open System.Text.RegularExpressions
open Xunit
open Aevor.Tests

let private inventory =
    lazy (JsonDocument.Parse(Repository.read "docs/architecture/capability-inventory.json").RootElement)

let private adopted =
    lazy
        (inventory.Value.GetProperty("adopted").EnumerateArray()
         |> Seq.map (fun e ->
             e.GetProperty("system").GetString(), (e.GetProperty("version").GetString(), e.GetProperty("conditorManaged").GetBoolean()))
         |> Map.ofSeq)

let private conditor =
    lazy
        (JsonDocument.Parse(Repository.read "conditor.json").RootElement.GetProperty("components").EnumerateArray()
         |> Seq.map (fun c -> c.GetProperty("id").GetString(), c.GetProperty("version").GetString())
         |> Map.ofSeq)

[<Fact>]
let ``every Conditor component is in the inventory at the same version`` () =
    let problems =
        conditor.Value
        |> Map.toList
        |> List.choose (fun (id, version) ->
            match adopted.Value.TryFind id with
            | Some(v, true) when v = version -> None
            | Some(v, managed) -> Some $"{id}: conditor.json {version}, inventory {v} (conditorManaged={managed})"
            | None -> Some $"{id} is pinned in conditor.json but not adopted in the inventory")

    let undeclared =
        adopted.Value
        |> Map.toList
        |> List.filter (fun (id, (_, managed)) -> managed && not (conditor.Value.ContainsKey id))
        |> List.map (fun (id, _) -> $"{id} claims Conditor management but is not in conditor.json")

    Assert.Empty(problems @ undeclared)

[<Fact>]
let ``the registry authority is the file Conditor pinned`` () =
    let path = Repository.path ".conditor/authority/resolved-release-set.json"
    let actual = SHA256.HashData(File.ReadAllBytes path) |> System.Convert.ToHexString |> fun s -> s.ToLowerInvariant()
    let pinned = JsonDocument.Parse(Repository.read "conditor.json").RootElement.GetProperty("registryAuthority").GetProperty("sha256").GetString()
    let recorded = inventory.Value.GetProperty("registryAuthority").GetProperty("sha256").GetString()
    Assert.Equal(pinned, actual)
    Assert.Equal(pinned, recorded)

[<Fact>]
let ``npm and NuGet pins equal the inventory`` () =
    let packageJson = Repository.read "package.json"
    let packagesProps = Repository.read "Directory.Packages.props"
    let version id = fst adopted.Value[id]
    let limen, forma, theme, folio = version "limen", version "forma", version "echelon-theme", version "folio"
    let aegis, routing = Regex.Escape(version "aegis"), Regex.Escape(version "limen-fsharp")
    Assert.Contains($"\"@echelon-foundry/limen\": \"{limen}\"", packageJson)
    Assert.Contains($"design-system-{forma}.tgz", packageJson)
    Assert.Contains($"echelon-theme-{theme}.tgz", packageJson)
    Assert.Contains($"print-components-{folio}.tgz", packageJson)
    Assert.Matches(Regex($"EchelonFoundry.Aegis.Core\" Version=\"{aegis}\""), packagesProps)
    Assert.Matches(Regex($"EchelonFoundry.Limen.Routing\" Version=\"{routing}\""), packagesProps)

[<Fact>]
let ``every system not adopted has a reason and a revisit condition`` () =
    let problems =
        inventory.Value.GetProperty("notAdopted").EnumerateArray()
        |> Seq.choose (fun e ->
            let text (p: string) = e.GetProperty(p).GetString()

            if System.String.IsNullOrWhiteSpace(text "reason") || System.String.IsNullOrWhiteSpace(text "revisitWhen") then
                Some(text "system")
            else
                None)
        |> List.ofSeq

    Assert.Empty(problems)

[<Fact>]
let ``the systems the requirements name are all accounted for`` () =
    let all =
        [ yield! adopted.Value |> Map.keys
          yield!
              inventory.Value.GetProperty("notAdopted").EnumerateArray()
              |> Seq.map (fun e -> e.GetProperty("system").GetString()) ]
        |> Set.ofList

    let named =
        [ "praxis"; "ordo"; "conditor"; "limen"; "forma"; "echelon-theme"; "aegis"; "strata"; "dokimos"
          "folio"; "arca"; "fides"; "vitium"; "vigila"; "transitus"; "iter"; "percepta"
          "visual-engineering"; "communication-engineering" ]

    Assert.Empty(named |> List.filter (fun n -> not (all.Contains n)))

/// AV-165: each adopted system's normal entry point still uses its supported
/// interface. A `uses` entry names a file and the text that shows the use.
[<Fact>]
let ``every adopted system's entry point uses its supported interface`` () =
    let problems =
        inventory.Value.GetProperty("adopted").EnumerateArray()
        |> Seq.collect (fun e ->
            let system = e.GetProperty("system").GetString()
            let uses = e.GetProperty("uses").EnumerateArray() |> List.ofSeq

            if uses.IsEmpty then
                [ $"{system} names no entry point use" ]
            else
                uses
                |> List.choose (fun u ->
                    let path = u.GetProperty("path").GetString()
                    let text = u.GetProperty("contains").GetString()

                    if not (File.Exists(Repository.path path)) then Some $"{system}: {path} does not exist"
                    elif not ((Repository.read path).Contains text) then Some $"{system}: {path} no longer contains '{text}'"
                    else None))
        |> List.ofSeq

    Assert.Empty(problems)

/// How an optional provider resolves (AV-164, Echelon integration standard
/// §1, §8): absence is normal, a declared but unusable provider is
/// misconfigured, and neither may stop core behaviour.
type Resolution =
    | Available of system: string
    | Unavailable
    | Misconfigured of diagnostic: string

/// Resolves a consumed capability against the providers the Registry lists
/// for it and the systems the pinned release set contains.
let resolve (contractVersion: int) (providers: (string * int) list) (releaseSet: Set<string>) =
    match providers |> List.filter (fun (system, _) -> releaseSet.Contains system) with
    | [] -> Unavailable
    | present ->
        match present |> List.tryFind (fun (_, v) -> v = contractVersion) with
        | Some(system, _) -> Available system
        | None ->
            let found = present |> List.map (fun (s, v) -> $"{s} v{v}") |> String.concat ", "
            Misconfigured $"needs contract v{contractVersion}; the release set offers {found}"

let private releaseSet =
    lazy
        (JsonDocument.Parse(Repository.read ".conditor/authority/resolved-release-set.json").RootElement.GetProperty("components").EnumerateArray()
         |> Seq.map (fun c -> c.GetProperty("systemId").GetString())
         |> Set.ofSeq)

let private consumes =
    lazy
        (inventory.Value.GetProperty("optionalConsumes").EnumerateArray()
         |> Seq.map (fun c ->
             let providers =
                 c.GetProperty("registryProviders").EnumerateArray()
                 |> Seq.map (fun p -> p.GetProperty("system").GetString(), p.GetProperty("contractVersion").GetInt32())
                 |> List.ofSeq

             c.GetProperty("capability").GetString(), c.GetProperty("contractVersion").GetInt32(), providers, c.GetProperty("expected").GetString())
         |> List.ofSeq)

[<Fact>]
let ``each optional provider resolves as the inventory records against the pinned release set`` () =
    Assert.NotEmpty(consumes.Value)

    for capability, version, providers, expected in consumes.Value do
        let actual =
            match resolve version providers releaseSet.Value with
            | Available _ -> "available"
            | Unavailable -> "unavailable"
            | Misconfigured _ -> "misconfigured"

        Assert.True((expected = actual), $"{capability}: inventory says {expected}, resolution is {actual}")

[<Fact>]
let ``an optional provider resolves available, unavailable or misconfigured, never an error`` () =
    let providers = [ "vigila", 1 ]
    Assert.Equal(Available "vigila", resolve 1 providers (Set.ofList [ "praxis"; "vigila" ]))
    Assert.Equal(Unavailable, resolve 1 providers (Set.ofList [ "praxis" ]))
    Assert.Equal(Unavailable, resolve 1 [] (Set.ofList [ "praxis"; "vigila" ]))

    match resolve 2 providers (Set.ofList [ "vigila" ]) with
    | Misconfigured diagnostic -> Assert.Contains("vigila v1", diagnostic)
    | other -> failwith $"an incompatible contract resolved as {other}"

/// AV-164: required build-time dependencies are reproducibly pinned. NuGet
/// versions are exact, npm dependencies are exact versions or release-asset
/// URLs, and the npm lockfile is committed.
[<Fact>]
let ``build-time dependencies are pinned to exact versions`` () =
    let floating = Regex(@"[\*\^~><\[\(]|\bx\b|latest")

    let nuget =
        Regex.Matches(Repository.read "Directory.Packages.props", "PackageVersion Include=\"([^\"]+)\" Version=\"([^\"]+)\"")
        |> Seq.filter (fun m -> floating.IsMatch m.Groups[2].Value)
        |> Seq.map (fun m -> $"NuGet {m.Groups[1].Value} {m.Groups[2].Value}")

    let package = JsonDocument.Parse(Repository.read "package.json").RootElement

    let npm =
        [ "dependencies"; "devDependencies" ]
        |> Seq.collect (fun section ->
            match package.TryGetProperty section with
            | true, deps -> deps.EnumerateObject() |> Seq.map (fun d -> d.Name, d.Value.GetString())
            | _ -> Seq.empty)
        |> Seq.filter (fun (_, v) -> not (v.StartsWith "https://") && floating.IsMatch v)
        |> Seq.map (fun (n, v) -> $"npm {n} {v}")

    Assert.Empty(Seq.append nuget npm |> List.ofSeq)
    Assert.True(File.Exists(Repository.path "package-lock.json"), "package-lock.json is not committed")
