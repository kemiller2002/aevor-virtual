namespace Aevor.Research

open System
open System.Security.Cryptography
open System.Text
open System.Text.Json
open Aevor.Contracts
open Aevor.Table

type DictionaryEntry =
    { Name: string
      Unit: string
      Definition: string
      /// What the value is divided by or counted against, or "none" for a plain count.
      Denominator: string
      /// What a missing value looks like.
      Missing: string }

type ExportedEvent =
    { Sequence: int64
      At: string
      Kind: string
      Participant: string
      /// The opaque origin of the event: the same in every room of the family
      /// that carries it (DF-AEVOR-2026-0019 item 9).
      Origin: string
      /// True when the event is inherited from the parent room.
      Inherited: bool
      Detail: string | null }

type ResearchExport =
    { SchemaVersion: int
      Json: string
      ParticipantsCsv: string
      SessionCsv: string
      Dictionary: DictionaryEntry list
      /// The register id the host gave this export; empty until it is registered.
      ExportId: string
      /// When this copy and every copy derived from it must be deleted.
      ExpiresAt: string }

/// Versioned JSON event data and CSV summaries with pseudonymous participant
/// identifiers (AV-069). Only seats that agreed to `ShareInExport` appear; a
/// display name never does; free text appears only once reviewed (item 3).
[<RequireQualifiedAccess>]
module Export =
    let schemaVersion = 2

    let missingConvention =
        "An empty CSV cell or a null JSON value means not recorded or not shared. A zero is a recorded none."

    let dictionary: DictionaryEntry list =
        let e name unit definition missing =
            { Name = name
              Unit = unit
              Definition = definition
              Denominator = "none: a plain count"
              Missing = missing }

        let d name unit denominator definition missing =
            { e name unit definition missing with Denominator = denominator }

        [ e "participant" "id" "Pseudonym P-xxxxxxxx: a hash of the export salt, the room and the seat. Stable within one export; it cannot be reversed to a name." "never empty"
          e "role" "label" "game-master or player at export time." "never empty"
          e "experience" "label" "Newcomer, Familiar or Veteran as the participant described themselves when consenting." "empty when not stated"
          e "consent_scopes" "list" "Scopes the participant's latest consent covers, joined by a semicolon." "empty when declined"
          d "cards_drawn" "cards" "all cards drawn by this seat" "Cards moved from a player deck into this seat's hand. One row per contributing participant." "never empty"
          d "opportunities" "windows" "reaction windows opened while the table was playing" "Reaction windows opened while the seat held at least one card. Not a judgement that playing was useful." "never empty"
          d "cards_played" "cards" "cards this seat drew" "Cards moved from this seat's hand into play." "never empty"
          e "flags" "flags" "Confusion, friction, rule-lookup, automation and paper-step flags the seat raised and shared." "empty when flags are not shared"
          e "debrief_submitted" "boolean" "true when the seat submitted a debrief it shared." "empty when debriefs are not shared"
          e "at" "ISO 8601 UTC" "When the host recorded the event." "never empty"
          e "sequence" "integer" "The event's position in the room's history." "never empty"
          e "kind" "label" "The event's case name." "never empty"
          e "detail" "text" "Event-specific content, only for scopes the participant shared. Free text appears only when the designated reviewer approved that exact version and the author's consent still stands; otherwise it is absent. Approved text is the participant's own words, unedited, and may still be sensitive, so store the export as private research data." "null when not shared or not approved"
          d "cards_never_drawn" "cards" "cards_observed" "Player-deck cards never moved out of their pile, among the cards observed." "empty when no card could be observed (cards_observed is 0); never zero for unobserved cards"
          d "cards_held_unused" "cards" "cards_observed" "Player-deck cards drawn, never played, and not removed, among the cards observed." "empty when no card could be observed (cards_observed is 0); never zero for unobserved cards"
          e "table_size" "seats" "Seats of players still at the table when the export was made. It counts everyone who played, whether or not they contribute, so with contributing_participants it can reveal that someone declined." "never empty"
          e "contributing_participants" "seats" "Seats whose observations are in this export: those whose consent for the research export stands." "never empty"
          d "cards_observed" "cards" "all player-deck cards of the room" "Player-deck cards whose status could be computed from contributing seats alone." "never empty"
          d "cards_missing_coverage" "cards" "all player-deck cards of the room" "Player-deck cards left out because their status depends on a seat that did not contribute. They are omitted from the card counts, not counted as zero." "never empty"
          e "family" "opaque id" "Salted hash naming the family of rooms (a root and its forks) the export belongs to. Not a room id." "unknown when lineage cannot be read"
          e "branch" "opaque id" "Salted hash naming the exported room within its family." "unknown when lineage cannot be read"
          e "parent" "opaque id" "Salted hash naming the room this one was forked from; null for a root room." "null for a root room; unknown when lineage cannot be read"
          e "boundary" "integer" "The sequence this room shares with its parent. Events at or before it are inherited." "null for a root room"
          e "ancestry" "list" "The opaque branch codes and boundaries from the root down to the parent, for nested forks." "empty for a root room"
          e "origin" "opaque id" "Salted hash of the event's identity within the family. An inherited event has the same origin in every room that carries it, so pooled analysis counts it once; an independent event after a fork has its own origin and counts separately." "never empty"
          e "inherited" "boolean" "true when the event lies at or before this room's boundary." "never empty"
          d "resolve_spent" "points" "none: a table-wide total" "Total decrease of the Resolve resource across characters." "never empty"
          d "injuries" "conditions" "none: a table-wide total" "Injury conditions applied; markers are package data." "never empty"
          d "rulings" "rulings" "none: a table-wide total" "Rulings recorded." "never empty"
          d "corrections" "corrections" "none: a table-wide total" "Event corrections recorded." "never empty"
          e "assisted" "boolean" "true when the author helped a blind playtest." "empty when the room is not a blind playtest" ]

    let pseudonym (salt: string) (RoomId room) (SeatId seat) =
        let hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}|{room}|{seat}"))
        "P-" + Convert.ToHexString(hash).Substring(0, 8).ToLowerInvariant()

    let private csvCell (value: string) =
        if value.IndexOfAny [| ','; '"'; '\n'; '\r' |] >= 0 then "\"" + value.Replace("\"", "\"\"") + "\"" else value

    let private csv (header: string list) (rows: string list list) =
        (header :: rows) |> List.map (List.map csvCell >> String.concat ",") |> String.concat "\n" |> fun s -> s + "\n"

    let private scopeName =
        function
        | ShareFlags -> "flags"
        | ShareDebrief -> "debrief"
        | ShareTiming -> "timing"
        | ShareInExport -> "export"

    let private kindOf (event: RoomEvent) = (Reflection.FSharpValue.GetUnionFields(event, typeof<RoomEvent>) |> fst).Name

    /// The default export is structured data. A passage of free text appears
    /// only when `approved` holds exactly the text this event carries, that is,
    /// the reviewer approved this version and it has not been revised since
    /// (DF-AEVOR-2026-0019 item 3). An unapproved passage leaves no text and no
    /// placeholder that could hint at its content.
    let private detailOf (eligible: ConsentScope -> SeatId -> DateTimeOffset -> bool) (approved: Map<TextRef, string>) (e: EventEnvelope) : string option =
        let allows scope seat = eligible scope seat e.RecordedAt
        let reviewed r (text: string) = approved |> Map.tryFind r |> Option.filter ((=) text)

        match e.Event with
        | FrictionFlagged(_, kind, seat, _, _) when allows ShareFlags seat -> Some(string kind)
        | FlagExplained(id, _, text) -> reviewed (FlagExplanationText id) text
        | TextRevised(r, _, text) -> reviewed r text
        | DebriefSubmitted(seat, text) -> reviewed (DebriefText seat) text
        | ConsentRecorded(_, c) -> Some(c.Scopes |> List.map scopeName |> String.concat ";")
        | DecisionObserved(seat, subject, seconds) when allows ShareTiming seat ->
            let measured = seconds |> Option.map (fun s -> $"{s}s") |> Option.defaultValue "not observed"

            match reviewed (ObservationText e.EventId) subject with
            | Some text -> Some($"{text}: {measured}")
            | None -> Some measured
        | _ -> None

    /// Who consented across the family and where the exported room sits in it.
    type FamilyContext =
        { Consent: ConsentRecord list
          /// None marks the export's lineage as unknown.
          Lineage: RoomLineage option }

    /// The export of `events` for `viewer`: a game master, in a recorded room.
    /// Consent comes from the whole family and is judged when the export is
    /// produced (DF-AEVOR-2026-0019 item 5); lineage names the family with
    /// opaque codes only (item 9); table size, contributors and coverage are
    /// reported, never the decliner (item 7).
    let buildFamily (freeText: bool) (family: FamilyContext) (salt: string) (viewer: Viewer) (events: EventEnvelope list) : Result<ResearchExport, Refusal> =
        match events with
        | first :: _ when Practice.isPractice first.Room -> Error SessionSummary.practiceRoom
        | _ when not (Role.isGameMaster viewer.Roles) ->
            Error
                { Code = RejectionCode.notAuthorized
                  Explanation = "Only a game master can export research data." }
        | [] -> Error { Code = RejectionCode.invalidInput; Explanation = "There is nothing to export." }
        | first :: _ ->
            let room = first.Room
            let consents = FamilyConsent.current family.Consent
            let eligible scope seat at = FamilyConsent.eligible family.Consent scope seat at
            let approved = if freeText then Review.approved consents (Review.passages events) else Map.empty
            let included = Consent.seatsFor consents ShareInExport
            let state = Decider.fold events
            let pid = pseudonym salt room
            let counts = Counts.buildEligible Counts.defaults included (fun seat at -> eligible ShareInExport seat at) events
            let coverage = Counts.coverageEligible (fun seat at -> eligible ShareInExport seat at) events

            let tableSize =
                state.Seats |> Map.values |> Seq.filter (fun s -> s.State <> Removed && s.Roles.Contains Player) |> Seq.length

            let originOf (e: EventEnvelope) =
                match family.Lineage with
                | Some l -> ExportLineage.origin salt l e.EventId
                | None -> "unknown"

            let exported =
                events
                // A private break request names no seat (AV-136, DF-AEVOR-2026-0004): its
                // envelope issuer must not reach an export. An event is exported only while
                // consent for it stands: given before it, never withdrawn after it.
                |> List.filter (fun e -> e.Event <> BreakRequested && eligible ShareInExport e.Issuer e.RecordedAt)
                |> List.map (fun e ->
                    { Sequence = Sequence.value e.Sequence
                      At = e.RecordedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
                      Kind = kindOf e.Event
                      Participant = pid e.Issuer
                      Origin = originOf e
                      Inherited = (match family.Lineage with Some l -> ExportLineage.inherited l e.Sequence | None -> false)
                      Detail = (match detailOf eligible approved e with Some d -> d | None -> null) })

            let options = JsonSerializerOptions(WriteIndented = false)

            let json =
                JsonSerializer.Serialize(
                    {| schemaVersion = schemaVersion
                       missing = missingConvention
                       freeText = (if freeText then "reviewed-only" else "excluded: no reviewer is designated on this host")
                       lineage = ExportLineage.describe salt family.Lineage
                       tableSize = tableSize
                       contributingParticipants = included.Count
                       coverage = {| cardsObserved = coverage.Observed; cardsMissing = coverage.Missing |}
                       events = exported |},
                    options
                )

            let flagsBy seat = events |> List.sumBy (fun e -> match e.Event with FrictionFlagged(_, _, s, _, _) when s = seat -> 1 | _ -> 0)
            let debriefed seat = events |> List.exists (fun e -> match e.Event with DebriefSubmitted(s, _) when s = seat -> true | _ -> false)

            let participants =
                included
                |> Set.toList
                |> List.map (fun seat ->
                    let c = consents[seat]
                    let seatCounts = counts.Seats |> List.tryFind (fun s -> s.Seat = seat)
                    let n f = seatCounts |> Option.map f |> Option.defaultValue 0 |> string
                    let roles = state.Seats |> Map.tryFind seat |> Option.map _.Roles |> Option.defaultValue Set.empty

                    [ pid seat
                      (if Role.isGameMaster roles then "game-master" else "player")
                      c.Experience |> Option.map string |> Option.defaultValue ""
                      c.Scopes |> List.map scopeName |> String.concat ";"
                      n _.Drawn
                      n _.Opportunities
                      n _.Played
                      (if List.contains ShareFlags c.Scopes then string (flagsBy seat) else "")
                      (if List.contains ShareDebrief c.Scopes then string (debriefed seat) else "") ])

            let blind =
                events |> List.tryPick (fun e -> match e.Event with BlindPlaytestDeclared p -> Some p | _ -> None)

            let assisted = events |> List.exists (fun e -> match e.Event with AuthorAssisted _ -> true | _ -> false)
            // A card count with nothing observed is missing, not zero.
            let cards (n: int) = if coverage.Observed = 0 then "" else string n

            let session =
                [ [ pid (SeatId "room")
                    string tableSize
                    string included.Count
                    string coverage.Observed
                    string coverage.Missing
                    cards counts.NeverDrawn
                    cards counts.HeldUnused
                    string counts.ResolveSpent
                    string counts.Injuries
                    string counts.Rulings
                    string counts.Corrections
                    (match blind with
                     | Some _ -> string assisted
                     | None -> "") ] ]

            Ok
                { SchemaVersion = schemaVersion
                  Json = json
                  ParticipantsCsv =
                    csv
                        [ "participant"; "role"; "experience"; "consent_scopes"; "cards_drawn"; "opportunities"; "cards_played"; "flags"; "debrief_submitted" ]
                        participants
                  SessionCsv =
                    csv
                        [ "session"; "table_size"; "contributing_participants"; "cards_observed"; "cards_missing_coverage"; "cards_never_drawn"; "cards_held_unused"; "resolve_spent"; "injuries"; "rulings"; "corrections"; "assisted" ]
                        session
                  Dictionary = dictionary
                  ExportId = ""
                  ExpiresAt = "" }

    /// The export of a room that is its own family, from its own events alone.
    let buildWith (freeText: bool) (salt: string) (viewer: Viewer) (events: EventEnvelope list) =
        let family =
            { Consent = FamilyConsent.records [ events ]
              Lineage = events |> List.tryHead |> Option.map (fun e -> ExportLineage.standalone e.Room) }

        buildFamily freeText family salt viewer events

    /// The export with reviewed free text (a host with a designated reviewer).
    let build (salt: string) (viewer: Viewer) (events: EventEnvelope list) = buildWith true salt viewer events

    /// A recorded intent to export a room, produced later. It carries no consent:
    /// whatever the family has agreed to is read when the export is produced
    /// (DF-AEVOR-2026-0019 item 5).
    type ExportRequest =
        { Room: RoomId
          Requester: SeatId
          RequestedAt: DateTimeOffset }

    /// Produces a requested export now, from the consent that stands now.
    let produce (_: ExportRequest) (freeText: bool) (family: FamilyContext) (salt: string) (viewer: Viewer) (events: EventEnvelope list) =
        buildFamily freeText family salt viewer events

    /// The lineage a stored export declares: its family code, or "unknown" for a
    /// version 1 export or one that says it could not read its lineage.
    let lineageOfJson (json: string) : string =
        use doc = JsonDocument.Parse json

        match doc.RootElement.TryGetProperty "lineage" with
        | true, l when l.ValueKind = JsonValueKind.Object ->
            match l.TryGetProperty "family" with
            | true, f when f.ValueKind = JsonValueKind.String -> f.GetString() |> Option.ofObj |> Option.defaultValue "unknown"
            | _ -> "unknown"
        | _ -> "unknown"
