namespace Aevor.Engine

open System
open System.Text.RegularExpressions
open System.Text.Json
open System.Text.Json.Nodes

/// An optional picture a theme pack supplies: a logo, a frame (an ornamental
/// rule) or art (a banner). Decorative ones need no words; the logo's
/// description is its accessible name.
type PackAsset = { Url: string; Description: string }

/// A versioned visual theme (AV-103): approved token values for the light and
/// dark schemes, and optional assets. It is Forma brand data: the same
/// manifest is compiled to CSS by Forma's BrandCompiler (brand/compile.sh) and
/// read here to decide whether the pack may be activated.
type Pack =
    { Id: string
      Name: string
      Version: string
      Light: Map<string, string>
      Dark: Map<string, string>
      Logo: PackAsset option
      Frame: PackAsset option
      Art: PackAsset option }

/// Why a pack may not be activated.
type Problem =
    | Unreadable of reason: string
    | BadIdentity of what: string
    | MissingToken of theme: string * token: string
    | NotAColour of theme: string * token: string * value: string
    | LowContrast of theme: string * pair: string * ratio: float * needed: float

[<RequireQualifiedAccess>]
module Theming =
    /// The pack the page uses when nothing else is chosen or a choice cannot
    /// be honoured.
    let baseId = "aevor"

    /// Forma's required semantic colours: a pack that omits one is refused.
    let requiredTokens =
        [ "text.primary"; "text.heading"; "text.secondary"; "text.on-secondary-surface"; "text.inverse"
          "surface.primary"; "surface.secondary"; "surface.inverse"; "surface.inverse-secondary"
          "accent.primary"; "accent.secondary"; "border.subtle"; "border.functional"
          "focus.ring"; "focus.gap"; "control.track"; "control.thumb"; "control.active" ]

    let private hex = Regex("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled)
    let private idPattern = Regex("^[a-z0-9][a-z0-9-]*$", RegexOptions.Compiled)
    let private versionPattern = Regex(@"^\d+\.\d+\.\d+$", RegexOptions.Compiled)
    let private assetPattern = Regex(@"^brand/[a-z0-9-]+/[a-z0-9._-]+\.(svg|png|webp)$", RegexOptions.Compiled)

    let private linear (channel: float) =
        let c = channel / 255.0
        if c <= 0.04045 then c / 12.92 else Math.Pow((c + 0.055) / 1.055, 2.4)

    let private luminance (colour: string) =
        let part i = Convert.ToInt32(colour.Substring(i, 2), 16) |> float |> linear
        0.2126 * part 1 + 0.7152 * part 3 + 0.0722 * part 5

    /// WCAG 2 contrast ratio of two #rrggbb colours.
    let contrast (a: string) (b: string) =
        let x, y = luminance a, luminance b
        (max x y + 0.05) / (min x y + 0.05)

    // -- Reading a manifest -----------------------------------------------------

    let private clean (s: string | null) : string =
        match s with
        | null -> ""
        | x -> x

    let private colours (theme: JsonNode) : Map<string, string> =
        match Json.tryField "color" theme with
        | Some(:? JsonObject as groups) ->
            [ for group in groups do
                  match Option.ofObj group.Value with
                  | Some(:? JsonObject as inner) ->
                      for leaf in inner do
                          match Option.ofObj leaf.Value with
                          | Some(:? JsonValue as v) ->
                              match v.TryGetValue<string>() with
                              | true, text -> yield $"{group.Key}.{leaf.Key}", clean text
                              | _ -> ()
                          | _ -> ()
                  | _ -> () ]
            |> Map.ofList
        | _ -> Map.empty

    let private asText (node: JsonNode) =
        match node with
        | :? JsonValue as v ->
            match v.TryGetValue<string>() with
            | true, t -> clean t
            | _ -> ""
        | _ -> ""

    let private asset (node: JsonNode option) : PackAsset option =
        node
        |> Option.bind (fun n ->
            match Json.tryField "url" n |> Option.map asText with
            | Some url when assetPattern.IsMatch url ->
                Some { Url = url; Description = Json.tryField "description" n |> Option.map asText |> Option.defaultValue "" }
            // An asset that is not a relative file under brand/ is never loaded: the base theme's own stands in.
            | _ -> None)

    let private text (name: string) (node: JsonNode) =
        Json.tryField name node |> Option.map asText |> Option.defaultValue ""

    // -- Validation -------------------------------------------------------------

    let private surfaces = [ "surface.primary"; "surface.secondary"; "surface.elevated" ]

    let private checkTheme (theme: string) (tokens: Map<string, string>) : Problem list =
        let missing = requiredTokens |> List.filter (tokens.ContainsKey >> not) |> List.map (fun t -> MissingToken(theme, t))

        let badColour =
            tokens
            |> Map.toList
            |> List.filter (fun (_, v) -> not (hex.IsMatch v))
            |> List.map (fun (k, v) -> NotAColour(theme, k, v))

        if not missing.IsEmpty || not badColour.IsEmpty then
            missing @ badColour
        else
            let at token = tokens[token]
            let have token = tokens.ContainsKey token

            let pair (needed: float) (fg: string) (bg: string) =
                if have fg && have bg then
                    let ratio = contrast (at fg) (at bg)
                    if ratio + 0.0001 < needed then [ LowContrast(theme, $"{fg} on {bg}", ratio, needed) ] else []
                else
                    []

            let onSurfaces needed fg = surfaces |> List.collect (pair needed fg)

            [ for fg in [ "text.primary"; "text.secondary"; "text.muted"; "accent.primary"; "status.success"; "status.warning"; "status.danger"; "status.info" ] do
                  yield! onSurfaces 4.5 fg
              yield! pair 4.5 "text.on-secondary-surface" "surface.secondary"
              yield! pair 4.5 "text.inverse" "surface.inverse"
              yield! pair 4.5 "accent.secondary" "surface.primary"
              yield! pair 4.5 "accent.hover" "surface.primary"
              // The label of a primary button.
              yield! pair 4.5 "surface.primary" "accent.primary"
              // Control boundaries and the focus indicator: 3 to 1.
              for fg in [ "border.functional"; "focus.ring" ] do
                  yield! onSurfaces 3.0 fg ]

    /// Reads and validates a pack manifest. Nothing is activated from a
    /// manifest that returns Error.
    let load (manifest: string) : Result<Pack, Problem list> =
        try
            let root = Json.parse manifest
            let id = text "id" root
            let pack = Json.tryField "pack" root
            let version = pack |> Option.map (text "version") |> Option.defaultValue ""
            let themes = Json.tryField "themes" root
            let theme name = themes |> Option.bind (Json.tryField name) |> Option.map colours |> Option.defaultValue Map.empty
            let assets = pack |> Option.bind (Json.tryField "assets")
            let assetOf name = assets |> Option.bind (Json.tryField name) |> Option.map Some |> Option.defaultValue None |> asset

            let name = Json.tryField "identity" root |> Option.map (text "name") |> Option.defaultValue id

            let identity =
                [ if not (idPattern.IsMatch id) then yield BadIdentity "the pack id is missing or malformed"
                  if not (versionPattern.IsMatch version) then yield BadIdentity "the pack version is missing or is not major.minor.patch" ]

            let light, dark = theme "light", theme "dark"
            let problems = identity @ checkTheme "light" light @ checkTheme "dark" dark

            if problems.IsEmpty then
                Ok
                    { Id = id
                      Name = (if name = "" then id else name)
                      Version = version
                      Light = light
                      Dark = dark
                      Logo = assetOf "logo"
                      Frame = assetOf "frame"
                      Art = assetOf "art" }
            else
                Error problems
        with
        | Json.MalformedInput(path, expected) -> Error [ Unreadable $"{path} is not {expected}" ]
        | :? JsonException -> Error [ Unreadable "the manifest is not valid JSON" ]

    /// A problem in the words a participant can read.
    let describe =
        function
        | Unreadable reason -> $"the pack could not be read: {reason}."
        | BadIdentity what -> $"{what}."
        | MissingToken(theme, token) -> $"the {theme} scheme has no value for {token}."
        | NotAColour(theme, token, value) -> $"the {theme} scheme's {token} is not a colour ({value})."
        | LowContrast(theme, pair, ratio, needed) -> $"in the {theme} scheme, {pair} is {ratio:F2} to 1; {needed:F1} to 1 is needed."

    // -- What is installed ------------------------------------------------------

    /// The pack manifests compiled into this engine (brand/*.brand.json), each
    /// validated: a pack that fails is listed with why, and cannot be chosen.
    let installed: Result<Pack, string * Problem list> list =
        let assembly = typeof<Pack>.Assembly

        assembly.GetManifestResourceNames()
        |> Array.filter (fun n -> n.StartsWith "brand/" && n.EndsWith ".brand.json")
        |> Array.sort
        |> Array.map (fun name ->
            let source = name.Substring(6, name.Length - 17)

            match assembly.GetManifestResourceStream name with
            | null -> Error(source, [ Unreadable "the manifest is not embedded" ])
            | stream ->
                use reader = new IO.StreamReader(stream)

                match load (reader.ReadToEnd()) with
                | Ok pack -> Ok pack
                | Error problems -> Error(source, problems))
        |> List.ofArray

    let packs = installed |> List.choose Result.toOption

    let tryPack (id: string) = packs |> List.tryFind (fun p -> p.Id = id)

    /// The base theme. The engine does not start without it.
    let basePack =
        match tryPack baseId with
        | Some pack -> pack
        | None -> invalidOp "The base Aevor theme pack is missing or invalid."

    /// The stored form of a choice: id and exact version.
    let choiceOf (pack: Pack) = $"{pack.Id}@{pack.Version}"

    /// The pack a stored choice names, and a note when it could not be honoured.
    /// A choice is pinned to a version: another version is not silently
    /// substituted. The base theme is always the fallback.
    let activate (available: Pack list) (rejected: (string * Problem list) list) (choice: string) : Pack * string =
        let fallback = available |> List.tryFind (fun p -> p.Id = baseId) |> Option.defaultValue basePack

        match choice.Split '@' with
        | [| "" |]
        | [| "aevor" |] -> fallback, ""
        | [| id; version |] ->
            match available |> List.tryFind (fun p -> p.Id = id && p.Version = version) with
            | Some pack -> pack, ""
            | None ->
                match rejected |> List.tryFind (fun (source, _) -> source = id) with
                | Some(_, problems) ->
                    let why = problems |> List.map describe |> String.concat " "
                    fallback, $"The theme pack {id} was not activated, because {why} The base theme is in use."
                | None ->
                    match available |> List.tryFind (fun p -> p.Id = id) with
                    | Some other -> fallback, $"The theme pack {id} {version} is not installed (this device has {other.Version}). The base theme is in use."
                    | None -> fallback, $"The theme pack {id} is not installed. The base theme is in use."
        | _ -> fallback, "That theme choice was not understood. The base theme is in use."

    let resolve (choice: string) =
        activate packs (installed |> List.choose (function Error e -> Some e | _ -> None)) choice
