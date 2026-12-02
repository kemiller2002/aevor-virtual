namespace Aevor.Engine

open Aevor.Contracts
open Aevor.Engine.View

/// The model as the page shows it: a flat list of named values the HTML binds
/// to with `data-*` attributes. The page holds no state and decides nothing:
/// every flag below that enables or explains a control is computed here from
/// projections (AV-052, AV-088, AV-095).
[<RequireQualifiedAccess>]
module Project =
    let private text (name: string) (value: string) = name, Value(Text value)
    let private flag (name: string) (value: bool) = name, Value(Flag value)
    let private items (name: string) (rows: (string * Scalar) list list) = name, Items rows

    let private themeAttr =
        function
        | FollowSystem -> "system"
        | Light -> "light"
        | Dark -> "dark"
        | HighContrast -> "high"

    let private standing (model: Model) =
        match model.Standing with
        | Quiet -> "idle", ""
        | Sending label -> "pending", $"{label}: waiting for the table to confirm."
        | Settled label -> "confirmed", $"{label}: confirmed."
        | Declined why -> "rejected", why
        | NoAnswer label -> "unknown", $"{label}: no answer yet. It will be checked again when the connection returns."

    /// A research action's outcome is told in the research section, not twice.
    let private isResearch (model: Model) =
        model.LastCommand |> Option.exists (fun (_, label) -> label.StartsWith Play.researchPrefix)

    let private names (facts: Facts) = Facts.seatName facts

    let private cardRows (model: Model) =
        let eligibility =
            // The reason itself is stated once, beside the hand (blockReason).
            match Play.blocked model with
            | Some _ -> "Not playable now."
            | None -> "Playable now."

        model.Facts.Hand
        |> List.map (fun copy ->
            let def = Package.card model copy.Definition
            let selected = model.Draft.Inspected = Some copy.Id
            let (CardCopyId key) = copy.Id

            [ "key", Text key
              "name", Text(def |> Option.map _.Name |> Option.defaultValue "Unknown card")
              "type", Text(def |> Option.map _.CardType |> Option.defaultValue "")
              "cost", Text(def |> Option.bind _.Cost |> Option.map (fun c -> $"Cost: {c}") |> Option.defaultValue "No cost")
              // The same facts in both hand views (AV-105): timing, cost and
              // eligibility are the engine's words, not either view's.
              "timing", Text(def |> Option.bind _.Timing |> Option.map (fun t -> $"Timing: {t}") |> Option.defaultValue "Timing: any time")
              "effect", Text(def |> Option.map _.Effect |> Option.defaultValue "")
              "eligibility", Text eligibility
              "selected", Flag selected
              "selectedLabel", Text(if selected then "Selected" else "") ])

    let private rollRows (model: Model) =
        let facts = model.Facts
        let me = model.Seat |> Option.defaultValue (SeatId "")
        let blocked = (Play.blocked model).IsSome

        let newestOwn =
            facts.Rolls |> List.tryFind (fun r -> r.Issuer = Some me && not r.Superseded) |> Option.map _.Sequence

        facts.Rolls
        |> List.truncate 12
        |> List.map (fun r ->
            let kind = Catalogue.audienceKind r.Audience
            let who = r.Issuer |> Option.map (names facts) |> Option.defaultValue "The table"
            let faces = r.Result.Faces |> List.map (fun f -> string f.Face) |> String.concat " + "

            [ "key", Text(string r.Sequence)
              "who", Text(if r.Issuer = Some me then "You" else who)
              "total", Text(string r.Result.Total)
              "faces", Text $"Faces: {faces}"
              "hasDegree", Flag(r.Result.Degree.IsSome && r.Result.Preset.IsSome)
              "degree", Text(r.Result.Degree |> Option.filter (fun _ -> r.Result.Preset.IsSome) |> Option.map (fun d -> $"Degree: {d.Label}") |> Option.defaultValue "")
              yield! Comparisons.rowFields model r
              "modifier", Text(if r.Result.Modifier = 0 then "Modifier: none" else sprintf "Modifier: %+d" r.Result.Modifier)
              "audience", Text(Catalogue.audienceName (names facts) me r.Audience)
              "audienceCode", Text(Catalogue.audienceCode kind)
              "audienceMark", Text(Catalogue.audienceMark kind)
              "superseded", Flag r.Superseded
              "supersededLabel", Text(if r.Superseded then "Original roll, replaced by a reroll" else "")
              "isReroll", Flag r.Result.Replaces.IsSome
              "canReroll", Flag(Some r.Sequence = newestOwn)
              "blocked", Flag blocked ])

    let private historyRows (model: Model) =
        let facts = model.Facts
        let me = model.Seat |> Option.defaultValue (SeatId "")

        facts.History
        |> List.truncate 30
        |> List.map (fun line ->
            let kind = line.Audience |> Option.map Catalogue.audienceKind |> Option.defaultValue Catalogue.Public
            let shown = kind <> Catalogue.Public

            [ "key", Text(string line.Sequence)
              "text", Text line.Text
              "hasAudience", Flag shown
              "audienceMark", Text(Catalogue.audienceMark kind)
              "audienceCode", Text(Catalogue.audienceCode kind)
              "audience", Text(line.Audience |> Option.map (Catalogue.audienceName (names facts) me) |> Option.defaultValue "") ])

    let private resourceRows (model: Model) =
        let facts = model.Facts

        facts.Resources
        |> Map.toList
        |> List.map (fun ((EntityId entity, resource), (now, before)) ->
            let owner = Facts.ownerLabel facts (EntityId entity)
            let change = now - before

            [ "key", Text $"{entity}/{resource}"
              "label", Text $"{owner}: {Catalogue.resourceLabel resource}"
              "value", Text(string now)
              "change",
              Text(
                  if change = 0 then "No change."
                  elif change > 0 then $"Up {change} from {before}."
                  else $"Down {abs change} from {before}."
              ) ])

    let private seatRows (model: Model) =
        let facts = model.Facts
        let me = model.Seat
        let blocked = (Play.blocked model).IsSome

        facts.Seats
        |> Map.toList
        |> List.filter (fun (_, s) -> s.State <> Removed)
        |> List.map (fun (id, s) ->
            let (SeatId key) = id
            let count = facts.HandCounts.TryFind id

            [ "key", Text key
              "name", Text(if Some id = me then s.Name + " (you)" else s.Name)
              "role", Text(if Role.isGameMaster s.Roles then "Game master" else "Player")
              "cards", Text(count |> Option.map (fun c -> $"{c} cards in hand") |> Option.defaultValue "")
              "canRemove", Flag(not (Role.isGameMaster s.Roles) && Some id <> me)
              "canOffer", Flag(not (Role.isGameMaster s.Roles) && Some id <> me)
              "blocked", Flag blocked ])

    let private inspection (model: Model) =
        let def =
            model.Draft.Inspected
            |> Option.bind (fun id -> model.Facts.Hand |> List.tryFind (fun c -> c.Id = id))
            |> Option.bind (fun c -> Package.card model c.Definition)

        let field (f: CardDefinition -> string option) = def |> Option.bind f |> Option.defaultValue ""

        [ flag "inspecting" def.IsSome
          text "inspName" (field (fun d -> Some d.Name))
          text "inspType" (field (fun d -> Some d.CardType))
          text "inspEffect" (field (fun d -> Some d.Effect))
          text "inspTiming" (field (fun d -> d.Timing |> Option.map (fun t -> $"Timing: {t}")))
          text "inspCost" (field (fun d -> d.Cost |> Option.map (fun c -> $"Cost: {c}")))
          text "inspFlavor" (field _.Flavor)
          flag "hasInspTiming" (def |> Option.exists (fun d -> d.Timing.IsSome))
          flag "hasInspCost" (def |> Option.exists (fun d -> d.Cost.IsSome))
          flag "hasInspFlavor" (def |> Option.exists (fun d -> d.Flavor.IsSome)) ]

    let private encounter (model: Model) =
        let e = model.Facts.Encounter
        let card = e |> Option.bind _.Card |> Option.bind (fun c -> Package.card model c.Definition)
        let cfield (f: CardDefinition -> string option) = card |> Option.bind f |> Option.defaultValue ""

        [ flag "hasEncounter" e.IsSome
          flag "noEncounter" e.IsNone
          text "encounterName" (e |> Option.map _.Name |> Option.defaultValue "")
          text "exchangeLabel" (e |> Option.map (fun x -> $"Exchange {x.Exchange}") |> Option.defaultValue "")
          flag "hasEncounterCard" card.IsSome
          text "encCardName" (cfield (fun d -> Some d.Name))
          text "encCardType" (cfield (fun d -> Some d.CardType))
          text "encCardEffect" (cfield (fun d -> Some d.Effect))
          text "encCardTiming" (cfield (fun d -> d.Timing |> Option.map (fun t -> $"Timing: {t}")))
          flag "canStartEncounter" e.IsNone
          // A card in play can be replaced by a further reveal (AV-029, DF-AEVOR-2026-0020).
          flag "canRevealCard" ((Package.encounterPile model).IsSome && e |> Option.exists (fun x -> x.Card.IsNone))
          flag "canRevealAnother" ((Package.encounterPile model).IsSome && e |> Option.exists (fun x -> x.Card.IsSome))
          flag "canAdvance" e.IsSome
          flag "canEndEncounter" e.IsSome ]

    let private roomHeader (model: Model) =
        let facts = model.Facts
        let me = model.Seat
        let gm = me |> Option.exists (Facts.isGameMaster facts)

        [ text "roomName" (facts.RoomName |> Option.defaultValue "Table")
          text "packageLabel" (Package.label model)
          text "seatName" (me |> Option.map (names facts) |> Option.defaultValue "")
          text "roleLabel" (if gm then "Game master" else "Player")
          flag "isGm" gm
          flag "isPlayer" (me.IsSome && not gm)
          text
              "roomState"
              (match facts.RoomState with
               | Open -> "Open"
               | Active -> "In session"
               | Paused -> "Paused"
               | Ended -> "Ended")
          flag "isPaused" (facts.RoomState = Paused)
          flag "isActive" (facts.RoomState = Active)
          flag "admissionOpen" facts.AdmissionOpen
          flag "admissionClosed" (not facts.AdmissionOpen)
          flag "confirmingEnd" model.Draft.ConfirmingEnd
          flag "hasLinkNote" (model.LinkNote <> "")
          text "linkNote" model.LinkNote
          flag "showLinkText" (model.LinkNote.StartsWith "Your browser")
          text "linkText" model.LinkText ]

    let private controls (model: Model) =
        let reason = Play.blocked model |> Option.defaultValue ""
        let blocked = reason <> ""
        let d = model.Draft
        let degreePresets = Package.degreePresets model
        let degree = degreePresets |> List.tryFind (fun p -> p.Id = d.Preset)

        let previewLabel =
            match degree with
            | Some p -> p.Label
            | None -> (Catalogue.tryPreset d.Preset |> Option.defaultValue Catalogue.presets.Head).Label

        let kind = Catalogue.audienceKind (match d.AudienceChoice with | "gm" -> GameMasters | "me" -> Seats Set.empty | _ -> Table)
        let me = model.Seat |> Option.defaultValue (SeatId "")

        let audience =
            match d.AudienceChoice with
            | "gm" -> GameMasters
            | "me" -> Seats(Set.singleton me)
            | _ -> Table

        [ flag "rollBlocked" blocked
          flag "drawBlocked" blocked
          flag "playBlocked" blocked
          text "blockReason" reason
          flag "hasBlockReason" blocked
          flag "presetD6" (d.Preset = "2d6")
          flag "presetD20" (d.Preset = "d20")
          flag "hasDegreePresets" (not degreePresets.IsEmpty)
          "degreePresets", Items(degreePresets |> List.map (fun p -> [ "key", Text p.Id; "label", Text p.Label; "checked", Flag(d.Preset = p.Id) ]))
          flag "audPublic" (d.AudienceChoice = "public")
          flag "audMe" (d.AudienceChoice = "me")
          flag "audGm" (d.AudienceChoice = "gm")
          text "rollPreview" $"Roll {previewLabel}. Visible to: {Catalogue.audienceMark kind} {Catalogue.audienceName (names model.Facts) me audience}."
          text "previewCode" (Catalogue.audienceCode kind) ]

    let private chrome (model: Model) =
        let state, standingText = standing model
        let disconnected = model.Server.IsSome && not model.Sync.Connected

        let pack, packNote = Theming.resolve model.Prefs.Pack
        let asset (a: PackAsset option) = a |> Option.map _.Url |> Option.defaultValue ""

        let choices =
            { Theming.basePack with Name = Theming.basePack.Name }
            :: (Theming.packs |> List.filter (fun p -> p.Id <> Theming.baseId))
            |> List.map (fun p ->
                let key = if p.Id = Theming.baseId then "" else Theming.choiceOf p
                [ "key", Text key
                  "label", Text(if p.Id = Theming.baseId then $"{p.Name} (the base theme)" else $"{p.Name} {p.Version}")
                  "checked", Flag(p.Id = pack.Id) ])

        [ flag "booted" true
          text "brandAttr" pack.Id
          text "densityAttr" (match model.Prefs.Density with | Compact -> "compact" | Comfortable -> "comfortable")
          flag "densityCompact" (model.Prefs.Density = Compact)
          flag "densityComfortable" (model.Prefs.Density = Comfortable)
          flag "handIllustrated" (model.Prefs.HandView = Illustrated)
          flag "handText" (model.Prefs.HandView = TextFirst)
          items "packChoices" choices
          flag "hasPackNote" (packNote <> "")
          text "packNote" packNote
          flag "hasPackLogo" pack.Logo.IsSome
          text "packLogo" (asset pack.Logo)
          text "packLogoText" (pack.Logo |> Option.map _.Description |> Option.defaultValue "")
          flag "hasPackFrame" pack.Frame.IsSome
          text "packFrame" (asset pack.Frame)
          flag "noPackFrame" pack.Frame.IsNone
          flag "hasPackArt" pack.Art.IsSome
          text "packArt" (asset pack.Art)
          flag "noPackLogo" pack.Logo.IsNone
          text "themeAttr" (themeAttr model.Prefs.Theme)
          text "motionAttr" (if model.Prefs.ReduceMotion then "reduce" else "system")
          text "announcement" model.Announcement
          flag "themeSystem" (model.Prefs.Theme = FollowSystem)
          flag "themeLight" (model.Prefs.Theme = Light)
          flag "themeDark" (model.Prefs.Theme = Dark)
          flag "themeHigh" (model.Prefs.Theme = HighContrast)
          flag "motionReduce" model.Prefs.ReduceMotion
          flag "mutedAnnounce" model.Prefs.Muted
          flag "hasProblem" (model.Problem <> "")
          text "problem" model.Problem
          flag "hasStanding" (state <> "idle" && not (isResearch model))
          text "standingState" state
          text "standingText" standingText
          flag "disconnected" disconnected
          text "connectionText" (if disconnected then "Disconnected. Your table will catch up when the connection returns." else "")
          flag "holding" model.Rehearsal.Hold
          flag "practice" model.Practice
          flag "remote" (not model.Practice)
          flag "canStartSession" (not model.Practice && model.Facts.RoomState = Open && model.Seat.IsSome)
          flag "canDealOpening" (not model.Practice && model.Facts.RoomState = Active) ]

    let private screens (model: Model) =
        let place = model.Place |> Result.toOption
        let seated = model.Seat.IsSome
        let is f = place |> Option.exists f

        [ flag "screenLanding" (is (function Landing -> true | _ -> false))
          flag "screenCreate" (is (function Create -> true | _ -> false))
          flag "screenJoin" (is (function Join _ -> not seated | _ -> false))
          flag "screenTable" (is (function Room _ -> seated | _ -> false))
          flag "screenPrint" (is (function Print _ -> seated | _ -> false))
          flag "screenProblem" place.IsNone
          text "sessionNameValue" model.Draft.SessionName
          flag "showRevisions" (not model.Practice && (model.Revisions |> Option.exists (fun r -> r.Revisions.Length > 1)))
          "revisionChoices",
          Items(
              model.Revisions
              |> Option.map _.Revisions
              |> Option.defaultValue []
              |> List.map (fun c ->
                  let (PackageId package) = c.Revision.Package
                  let key = $"{package}|{c.Revision.Revision}"
                  [ "key", Text key; "label", Text c.Label; "picked", Flag(key = model.Draft.Revision) ])
          )
          text "gmNameValue" model.Draft.GmName
          text
              "gmNameHint"
              (if model.Practice then "The table sees this name beside your actions."
               else "The table sees this name beside your actions. Left empty, it shows \"Game master\".")
          text "joinNameValue" model.Draft.JoinName
          text "joinCodeValue" model.Draft.JoinCode
          text "ruleText" model.Draft.Ruling
          text "joinRoomName" (model.Facts.RoomName |> Option.defaultValue "this table")
          flag "admissionClosedJoin" (not model.Facts.AdmissionOpen) ]

    /// What a sample player with no cards of their own is sent, by the same
    /// visibility check every player's projection goes through (AV-139). It
    /// needs no real participant, and it adds no seat to the table.
    let private preview (model: Model) =
        let sample = SeatId "sample-player"

        let events =
            match model.Server with
            | Some server when model.Draft.Preview ->
                (Scripted.catchUp server { Seat = sample; Roles = Set.singleton Player } (Cursor.start server.Room)).Events
            | _ -> []

        let facts = Facts.ofEvents sample events

        [ flag "previewOpen" model.Draft.Preview
          text "previewHidden" (if facts.Hidden = 0 then "Nothing is being withheld from this player yet." else $"{facts.Hidden} events are withheld from players and arrive only as a position in the sequence.")
          text "previewRolls" $"{facts.Rolls.Length} dice results visible to this player."
          items
              "previewHistory"
              (facts.History |> List.truncate 8 |> List.map (fun l -> [ "key", Text(string l.Sequence); "text", Text l.Text ])) ]

    /// Points per projected row: Limen items cannot nest, so a section is a row
    /// with numbered point slots, continued in a further row when it is longer.
    [<Literal>]
    let private PointSlots = 8

    /// The host's participant statement (AV-064), shown as sent: in full on
    /// the landing and join pages, in a disclosure at the table.
    let private privacy (model: Model) =
        let place = model.Place |> Result.toOption
        let seated = model.Seat.IsSome
        let before = place |> Option.exists (function | Landing | Join _ -> not seated | _ -> false)
        let atTable = place |> Option.exists (function | Room _ -> seated | _ -> false)

        let rows =
            model.Privacy
            |> Option.map _.Sections
            |> Option.defaultValue []
            |> List.collect (fun section ->
                section.Points
                |> List.chunkBySize PointSlots
                |> List.mapi (fun part points ->
                    [ "key", Text $"{section.Id}-{part}"
                      "title", Text(if part = 0 then section.Title else $"{section.Title}, continued") ]
                    @ [ for slot in 1..PointSlots do
                            let point = points |> List.tryItem (slot - 1)
                            yield $"point{slot}", Text(point |> Option.defaultValue "")
                            yield $"skip{slot}", Flag point.IsNone ]))

        let shown = model.Privacy.IsSome && not model.Practice

        [ text "privacyTitle" (model.Privacy |> Option.map _.Title |> Option.defaultValue "")
          items "privacy" rows
          flag "privacyBeforeJoining" (shown && before)
          flag "privacyAtTable" (shown && atTable)
          flag "privacyFailed" (model.PrivacyFailed && not model.Practice && (before || atTable)) ]

    /// A mock table is never mistaken for a session: the host says so, and the
    /// banner names the scenario its room belongs to (WI-0210).
    let private mock (model: Model) =
        let (RoomId room) = model.Sync.Cursor.Room
        let scenario = if room.StartsWith "mock-" then room.Substring 5 else ""

        [ flag "mock" model.Mock.IsSome
          text "mockText" (if scenario = "" then "Mock table, not a real session" else $"Mock table: scenario {scenario}, not a real session") ]

    let view (model: Model) : ViewState =
        privacy model
        @ mock model
        @ chrome model
        @ screens model
        @ roomHeader model
        @ encounter model
        @ inspection model
        @ controls model
        @ preview model
        @ Turns.view model
        @ Handing.view model
        @ Creatures.view model
        @ Possessions.view model
        @ Comparisons.view model
        @ Dropping.view model
        @ Moving.view model
        @ Research.view model
        @ Summary.view model
        @ Extras.view model
        @ Printing.view model
        @ [ flag "hasHand" (not model.Facts.Hand.IsEmpty)
            flag "emptyHand" model.Facts.Hand.IsEmpty
            items "hand" (cardRows model)
            flag "hasRolls" (not model.Facts.Rolls.IsEmpty)
            flag "noRolls" model.Facts.Rolls.IsEmpty
            items "rolls" (rollRows model)
            flag "hasHistory" (not model.Facts.History.IsEmpty)
            flag "noHistory" model.Facts.History.IsEmpty
            items "history" (historyRows model)
            flag "hasResources" (not model.Facts.Resources.IsEmpty)
            items "resources" (resourceRows model)
            items "seats" (seatRows model) ]

    /// The view when no engine state exists yet (before Initialize).
    let blank: ViewState = [ flag "booted" false ]
