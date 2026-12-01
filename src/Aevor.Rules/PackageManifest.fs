namespace Aevor.Rules

open System
open System.Security.Cryptography
open System.Text
open System.Text.Json
open Aevor.Contracts

/// The version-controlled manifest of the shipped rules packages
/// (packages/manifest.json, embedded in this assembly): the digest each
/// published revision must keep, and the default starter revision a new room
/// gets (DF-AEVOR-2026-0014, decisions 12 and 14). A published revision is
/// immutable: different content under it is a problem, never a silent change.
[<RequireQualifiedAccess>]
module PackageManifest =
    type Entry =
        { Revision: PackageRevision
          Sha256: string }

    type Manifest =
        { Default: PackageRevision
          Published: Entry list }

    /// The digest of a package: SHA-256 of its canonical JSON.
    let digest (package: RulesPackage) : string =
        SHA256.HashData(Encoding.UTF8.GetBytes(PackageJson.write package)) |> Convert.ToHexString |> fun h -> h.ToLowerInvariant()

    let private text (el: JsonElement) (name: string) : string =
        match el.GetProperty(name).GetString() with
        | null -> raise (FormatException name)
        | value -> value

    let private revision (el: JsonElement) =
        { Package = PackageId(text el "package")
          Revision = el.GetProperty("revision").GetInt32() }

    /// Reads a manifest document, or says what is wrong with it.
    let parse (json: string) : Result<Manifest, string> =
        try
            use document = JsonDocument.Parse json
            let root = document.RootElement

            Ok
                { Default = revision (root.GetProperty "defaultStarter")
                  Published =
                    [ for e in root.GetProperty("published").EnumerateArray() ->
                          { Revision = revision e
                            Sha256 = text e "sha256" } ] }
        with
        | :? JsonException
        | :? System.Collections.Generic.KeyNotFoundException
        | :? InvalidOperationException
        | :? FormatException -> Error "The package manifest is not a valid manifest."

    /// Every reason the shipped packages and the manifest disagree: a
    /// published revision whose content changed, a package with no entry (a
    /// new revision must be recorded before it ships), an entry with no
    /// package, or a default that is not a shipped revision.
    let problems (manifest: Manifest) (packages: RulesPackage list) : string list =
        let name (r: PackageRevision) = let (PackageId id) = r.Package in $"{id} revision {r.Revision}"

        [ for p in packages do
              match manifest.Published |> List.tryFind (fun e -> e.Revision = p.Revision) with
              | None -> yield $"{name p.Revision} is shipped but not in the package manifest; record it as a new published revision."
              | Some e when e.Sha256 <> digest p ->
                  yield $"{name p.Revision} changed after it was published (its content no longer matches the manifest digest); publish the change as a new revision."
              | Some _ -> ()

          for e in manifest.Published do
              if not (packages |> List.exists (fun p -> p.Revision = e.Revision)) then
                  yield $"{name e.Revision} is in the package manifest but this build does not ship it."

          if not (packages |> List.exists (fun p -> p.Revision = manifest.Default)) then
              yield $"The default starter ({name manifest.Default}) is not a package this build ships." ]

    /// The manifest's default starter revision, or why it cannot be used:
    /// the manifest must agree with every shipped package (decision 14).
    let defaultFrom (manifest: Manifest) (packages: RulesPackage list) : Result<PackageRevision, string> =
        match problems manifest packages with
        | [] -> Ok manifest.Default
        | first :: _ -> Error first

/// What a room's saved events say about the offer rule that was added to
/// revision 1 in place (decision 12). Nothing is rewritten: a room keeps its
/// pin and its history; this only classifies the evidence.
[<RequireQualifiedAccess>]
module RoomEvidence =
    type RevisionEvidence =
        /// Not pinned to revision 1: the question does not arise.
        | NotAffected
        /// Pinned to revision 1 and the events show an offer, which only the
        /// altered revision could make: the room used the offer rule.
        | UsedOfferRule
        /// Pinned to revision 1 and nothing shows which artifact it ran
        /// under: ambiguous, left exactly as saved.
        | Ambiguous

    let classify (events: RoomEvent list) : RevisionEvidence =
        let pinned = events |> List.tryPick (function RoomCreated(_, rules, _) -> Some rules | _ -> None)

        match pinned with
        | Some rules when rules = Presets.starterRevision ->
            let offered =
                events |> List.exists (function OfferMade _ -> true | DrawRecorded(_, _, "offer", _, _) -> true | _ -> false)

            if offered then UsedOfferRule else Ambiguous
        | _ -> NotAffected
