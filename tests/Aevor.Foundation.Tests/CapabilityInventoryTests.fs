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
