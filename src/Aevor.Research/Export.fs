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
      /// What a missing value looks like.
      Missing: string }

type ExportedEvent =
    { Sequence: int64
      At: string
      Kind: string
      Participant: string
      Detail: string | null }

type ResearchExport =
    { SchemaVersion: int
      Json: string
      ParticipantsCsv: string
      SessionCsv: string
      Dictionary: DictionaryEntry list }

/// Versioned JSON event data and CSV summaries with pseudonymous participant
/// identifiers (AV-069). Only seats that agreed to `ShareInExport` appear; a
/// display name never does; free text appears only once reviewed (item 3).
[<RequireQualifiedAccess>]
module Export =
    let schemaVersion = 1

    let missingConvention =
        "An empty CSV cell or a null JSON value means not recorded or not shared. A zero is a recorded none."

    let dictionary: DictionaryEntry list =
        let e name unit definition missing =
            { Name = name
              Unit = unit
              Definition = definition
              Missing = missing }

        [ e "participant" "id" "Pseudonym P-xxxxxxxx: a hash of the export salt, the room and the seat. Stable within one export; it cannot be reversed to a name." "never empty"
          e "role" "label" "game-master or player at export time." "never empty"
          e "experience" "label" "Newcomer, Familiar or Veteran as the participant described themselves when consenting." "empty when not stated"
          e "consent_scopes" "list" "Scopes the participant's latest consent covers, joined by a semicolon." "empty when declined"
          e "cards_drawn" "cards" "Cards moved from a player deck into this seat's hand." "never empty"
          e "opportunities" "windows" "Reaction windows opened while the seat held at least one card. Not a judgement that playing was useful." "never empty"
          e "cards_played" "cards" "Cards moved from this seat's hand into play." "never empty"
          e "flags" "flags" "Confusion, friction, rule-lookup, automation and paper-step flags the seat raised and shared." "empty when flags are not shared"
          e "debrief_submitted" "boolean" "true when the seat submitted a debrief it shared." "empty when debriefs are not shared"
          e "at" "ISO 8601 UTC" "When the host recorded the event." "never empty"
          e "sequence" "integer" "The event's position in the room's history." "never empty"
          e "kind" "label" "The event's case name." "never empty"
          e "detail" "text" "Event-specific content, only for scopes the participant shared. Free text appears only when the designated reviewer approved that exact version and the author's consent still stands; otherwise it is absent. Approved text is the participant's own words, unedited, and may still be sensitive, so store the export as private research data." "null when not shared or not approved"
          e "cards_never_drawn" "cards" "Player-deck cards never moved out of their pile." "never empty"
          e "cards_held_unused" "cards" "Player-deck cards drawn, never played, and not removed." "never empty"
          e "resolve_spent" "points" "Total decrease of the Resolve resource across characters." "never empty"
          e "injuries" "conditions" "Injury conditions applied; markers are package data." "never empty"
          e "rulings" "rulings" "Rulings recorded." "never empty"
          e "corrections" "corrections" "Event corrections recorded." "never empty"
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
    let private detailOf (consents: Map<SeatId, ResearchConsent>) (approved: Map<TextRef, string>) (e: EventEnvelope) : string option =
        let allows scope seat = Consent.allows consents scope seat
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

    /// The export of `events` for `viewer`: a game master, in a recorded room.
    let buildWith (freeText: bool) (salt: string) (viewer: Viewer) (events: EventEnvelope list) : Result<ResearchExport, Refusal> =
        match events with
        | first :: _ when Practice.isPractice first.Room -> Error SessionSummary.practiceRoom
        | _ when not (Role.isGameMaster viewer.Roles) ->
            Error
                { Code = RejectionCode.notAuthorized
                  Explanation = "Only a game master can export research data." }
        | [] -> Error { Code = RejectionCode.invalidInput; Explanation = "There is nothing to export." }
        | first :: _ ->
            let room = first.Room
            let consents = Consent.latest events
            let approved = if freeText then Review.approved consents (Review.passages events) else Map.empty
            let included = Consent.seatsFor consents ShareInExport
            let state = Decider.fold events
            let pid = pseudonym salt room
            let counts = Counts.buildFor Counts.defaults included events

            let exported =
                events
                // A private break request names no seat (AV-136, DF-AEVOR-2026-0004): its
                // envelope issuer must not reach an export.
                |> List.filter (fun e -> included.Contains e.Issuer && e.Event <> BreakRequested)
                |> List.map (fun e ->
                    { Sequence = Sequence.value e.Sequence
                      At = e.RecordedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
                      Kind = kindOf e.Event
                      Participant = pid e.Issuer
                      Detail = (match detailOf consents approved e with Some d -> d | None -> null) })

            let options = JsonSerializerOptions(WriteIndented = false)

            let json =
                JsonSerializer.Serialize(
                    {| schemaVersion = schemaVersion
                       missing = missingConvention
                       freeText = (if freeText then "reviewed-only" else "excluded: no reviewer is designated on this host")
                       participants = included.Count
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

            let session =
                [ [ pid (SeatId "room")
                    string included.Count
                    string counts.NeverDrawn
                    string counts.HeldUnused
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
                        [ "session"; "participants"; "cards_never_drawn"; "cards_held_unused"; "resolve_spent"; "injuries"; "rulings"; "corrections"; "assisted" ]
                        session
                  Dictionary = dictionary }

    /// The export with reviewed free text (a host with a designated reviewer).
    let build (salt: string) (viewer: Viewer) (events: EventEnvelope list) = buildWith true salt viewer events
