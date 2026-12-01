namespace Aevor.Server

open System.IO
open System.Reflection
open Aevor.Contracts
open Aevor.Rules

/// The release configuration the host ships: packages/manifest.json, embedded
/// in this assembly (DF-AEVOR-2026-0014, decisions 12 and 14). The default
/// starter revision lives here and nowhere else, and is validated against
/// every shipped package at start-up and before each room is created.
module PackageConfiguration =
    [<Literal>]
    let private Resource = "aevor-package-manifest.json"

    /// The manifest this build ships.
    let embedded () : Result<PackageManifest.Manifest, string> =
        use stream = Assembly.GetExecutingAssembly().GetManifestResourceStream Resource

        match stream with
        | null -> Error "The package manifest is missing from this build."
        | s ->
            use reader = new StreamReader(s)
            PackageManifest.parse (reader.ReadToEnd())

    /// The configured default starter revision, or why it cannot be used.
    let defaultStarter () : Result<PackageRevision, string> =
        embedded () |> Result.bind (fun manifest -> PackageManifest.defaultFrom manifest Presets.builtIn)
