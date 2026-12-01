namespace Aevor.Server

open System
open System.IO
open Aevor.Session

/// The configuration a deployment must supply, checked before anything is
/// composed (AV-079, WI-0062). A problem names the setting and what is wrong
/// with it, never its value: a connection string holds a password and an
/// export salt is a secret, and a refusal is read in logs and terminals.
module Settings =
    let private truthy (value: string) =
        match value.Trim().ToLowerInvariant() with
        | "1"
        | "true"
        | "on"
        | "yes" -> true
        | _ -> false

    let private limits =
        [ "DisplayName"; "RoomName"; "SeatsPerRoom"; "RequestBytes"; "RecoveryFileBytes"; "PageSize" ]

    /// `ExportSalt` set, or `Aevor:Research:Export` switched on, means the
    /// operator intends research export; either way the salt must then be
    /// usable, rather than export being switched off without a word.
    let researchExportOn (setting: string -> string) =
        truthy (setting "Aevor:Research:Export") || not (String.IsNullOrWhiteSpace(setting "Aevor:Research:ExportSalt"))

    [<Literal>]
    let private DatabaseKey = "Aevor:Database"

    [<Literal>]
    let private SaltKey = "Aevor:Research:ExportSalt"

    [<Literal>]
    let private SiteKey = "Aevor:Site:Root"

    let mockOn (setting: string -> string) = truthy (setting "Aevor:Mock")

    [<Literal>]
    let private MetricsTokenKey = "Aevor:Operations:MetricsToken"

    [<Literal>]
    let private CorrelationKeyKey = "Aevor:Operations:CorrelationKey"

    [<Literal>]
    let private ReviewerKey = "Aevor:Research:Reviewer"

    [<Literal>]
    let private ReviewerTokenKey = "Aevor:Research:ReviewerToken"

    let private env (key: string) = key.Replace(":", "__").ToUpperInvariant()

    let private named (key: string) = $"{key} ({env key})"

    let private positive (value: string) =
        match Int64.TryParse value with
        | true, n -> n > 0L
        | _ -> false

    /// Every reason the host must not start, each naming one setting.
    let problems (setting: string -> string) : string list =
        let database =
            match setting "Aevor:Store", setting "Aevor:Database" with
            | "memory", _ -> []
            | _, connection when not (String.IsNullOrWhiteSpace connection) -> []
            | _ -> [ $"{named DatabaseKey} is missing: it is the PostgreSQL connection string" ]

        let salt =
            if researchExportOn setting && (Composition.researchSaltFrom (setting "Aevor:Research:ExportSalt")).IsNone then
                [ $"{named SaltKey} is missing or shorter than 16 characters, and research export is on" ]
            else
                []

        // A host with no reviewer is valid: exports are then structured data
        // only. A half-set reviewer is refused rather than silently ignored, so a
        // deployment that meant to designate one does not lose it.
        let reviewer =
            let name, token = setting ReviewerKey, setting ReviewerTokenKey

            if String.IsNullOrWhiteSpace name && String.IsNullOrWhiteSpace token then
                []
            elif String.IsNullOrWhiteSpace name then
                [ $"{named ReviewerKey} is missing, but a reviewer token is set: the name is what the participant statement gives" ]
            elif (Composition.metricsTokenFrom token).IsNone then
                [ $"{named ReviewerTokenKey} is missing or shorter than {Composition.MinimumMetricsTokenLength} characters" ]
            else
                []

        let numbers =
            limits
            |> List.map (fun name -> $"Aevor:Limits:{name}")
            |> List.filter (fun key ->
                let value = setting key
                not (String.IsNullOrWhiteSpace value) && not (positive value))
            |> List.map (fun key -> $"{named key} must be a positive whole number")

        let site =
            match setting "Aevor:Site:Root" with
            | root when String.IsNullOrWhiteSpace root || Directory.Exists root -> []
            | _ -> [ $"{named SiteKey} does not name an existing directory" ]

        // The mock table keeps everything in memory and answers with fixed
        // credentials; beside a real store it could write mock rooms to it or
        // serve a real room to a known token (WI-0210, DF-AEVOR-2026-0021).
        let mockName = named "Aevor:Mock"

        let mock =
            if mockOn setting && (setting "Aevor:Store" <> "memory" || not (String.IsNullOrWhiteSpace(setting "Aevor:Database"))) then
                [ $"{mockName} needs Aevor:Store=memory and no Aevor:Database: mock mode never touches PostgreSQL" ]
            else
                []

        // Set but too short is refused rather than treated as off: a deployment
        // that meant to protect /api/metrics must not silently lose it.
        let metrics =
            match setting MetricsTokenKey with
            | token when String.IsNullOrWhiteSpace token || (Composition.metricsTokenFrom token).IsSome -> []
            | _ ->
                [ $"{named MetricsTokenKey} is shorter than {Composition.MinimumMetricsTokenLength} characters; leave it unset to turn /api/metrics off" ]

        // The default starter revision is release configuration in
        // packages/manifest.json (DF-AEVOR-2026-0014): it must name a shipped
        // package whose content still matches its published digest, or the
        // host would accept rooms it cannot play.
        let packages =
            match PackageConfiguration.defaultStarter () with
            | Ok _ -> []
            | Error problem -> [ $"packages/manifest.json: {problem}" ]


        // The operational correlation key: unset means no room correlation is
        // recorded; set but too short is refused rather than silently weak.
        let correlation =
            match setting CorrelationKeyKey with
            | key when String.IsNullOrWhiteSpace key || (OperationalCorrelation.keyFrom key).IsSome -> []
            | _ ->
                [ $"{named CorrelationKeyKey} is shorter than {OperationalCorrelation.MinimumKeyLength} characters; leave it unset to record no room correlation" ]

        database @ mock @ salt @ reviewer @ numbers @ site @ metrics @ packages @ correlation
