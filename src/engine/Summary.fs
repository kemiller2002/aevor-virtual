namespace Aevor.Engine

open System
open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.View

/// The game master's end-of-session summary screen (AV-067): exchanges,
/// encounter outcomes, flags with their explanations, rulings with their
/// corrections, rules revisions, debriefs, uncertainties and the blind
/// declaration, exactly as the host's `GET /api/rooms/{room}/summary` provides
/// them. The host builds it only for a game master from events that
/// viewer's audience admits; the client holds it only on request, and a player
/// is offered no control and is refused if one is sent anyway. A practice
/// table has none (AV-138). Nothing here decides anything.
[<RequireQualifiedAccess>]
module Summary =
    let handles = set [ "openSummary"; "closeSummary" ]

    let private isGm (model: Model) = model.Seat |> Option.exists (Facts.isGameMaster model.Facts)

    /// The control exists for a game master at a real table only.
    let shown (model: Model) = not model.Practice && model.Seat.IsSome && isGm model

    let private refuse (model: Model) (why: string) = { model with Summary = Unavailable why }, []

    let update (model: Model) (name: string) : Model * Request list =
        match name with
        | "openSummary" ->
            if model.Practice then refuse model "A practice table is not recorded, so it has no session summary."
            elif not (shown model) then refuse model "Only a game master can see the session summary."
            else Remote.fetchSummary model, []
        | "closeSummary" -> { model with Summary = NotAsked }, []
        | _ -> model, []

    let private kindName (kind: FrictionKind) =
        match kind with
        | Confusion -> "Confusion"
        | Friction -> "Friction"
        | RuleLookup -> "Rule lookup"
        | AutomatedOperation -> "Automated step"
        | CumbersomeOnPaper -> "Cumbersome on paper"

    let private passageName (kind: PassageKind) =
        match kind with
        | RulePassage -> "rule"
        | CardPassage -> "card"
        | ScenarioPassage -> "scenario"

    let private revision (r: PackageRevision) =
        let (PackageId id) = r.Package
        $"{id} revision {r.Revision}"

    let private place (encounter: string option) (exchange: int option) =
        match encounter, exchange with
        | Some e, Some n -> $"During {e}, exchange {n}."
        | Some e, None -> $"During {e}."
        | None, _ -> "Not during an encounter."

    let private count n (one: string) (many: string) = if n = 1 then "1 " + one else string n + " " + many
    let private exchanges n = count n "exchange" "exchanges"

    let private when' (label: string) (none: string) (at: DateTimeOffset option) =
        match at with
        | Some t -> label + " " + t.UtcDateTime.ToString("yyyy-MM-dd HH:mm", Globalization.CultureInfo.InvariantCulture) + " UTC."
        | None -> none

    let private rows (items: 'a list) (row: int -> 'a -> (string * Scalar) list) =
        Items [ for i, x in List.indexed items -> ("key", Text(string i)) :: row i x ]

    let private correction (c: SummaryWire.CorrectionLine) =
        let disclosed = if c.AlreadyDisclosed then "already disclosed to the table" else "not yet disclosed"
        $"{c.Explanation} ({disclosed})"

    let private encounterText (e: SummaryWire.EncounterLine) =
        let outcome = e.Outcome |> Option.map (fun o -> "Outcome: " + o + ".") |> Option.defaultValue "No outcome recorded."
        e.Name + ": " + exchanges e.Exchanges + ". " + outcome

    let private empty: SummaryWire.Body =
        { Name = ""; Started = None; Ended = None; Rules = []; Exchanges = 0; Encounters = []; Flags = []
          Uncertainties = []; Blind = None; Rulings = []; Corrections = []; Debriefs = [] }

    let view (model: Model) : ViewState =
        let on = shown model
        let loaded, body = (match model.Summary with | Loaded b when on -> true, b | _ -> false, empty)
        let note =
            match model.Summary with
            | _ when not on -> ""
            | Loading -> "Reading the summary from the table."
            | Unavailable why -> why
            | _ -> ""

        let blind =
            match body.Blind with
            | None -> "This room was not declared a blind playtest."
            | Some b -> $"Blind playtest of packet {b.Packet}. " + (if b.Assisted then "The author helped: this was an assisted run." else "No author assistance was recorded.")

        [ "showSummary", Value(Flag on)
          "summaryOpen", Value(Flag(on && model.Summary <> NotAsked))
          "summaryLoaded", Value(Flag loaded)
          "summaryNote", Value(Text note)
          "summaryTitle", Value(Text(if loaded then $"Summary of {body.Name}" else ""))
          "summaryTimes", Value(Text(if loaded then (when' "Started" "Not started." body.Started) + " " + (when' "Ended" "Not ended yet: this is the summary so far." body.Ended) else ""))
          "summaryExchanges", Value(Text(if loaded then exchanges body.Exchanges + " in " + count body.Encounters.Length "encounter" "encounters" + "." else ""))
          "summaryRules", rows body.Rules (fun _ r -> [ "text", Text(revision r) ])
          "summaryEncounters",
          rows body.Encounters (fun _ e ->
              [ "text", Text(encounterText e) ])
          "summaryFlags",
          rows body.Flags (fun _ f ->
              [ "text", Text $"{f.Name}: {kindName f.Kind}. {place f.Encounter f.Exchange} Rules in force: {revision f.Rules}."
                "note", Text(f.Explanation |> Option.map (fun x -> $"Explained: {x}") |> Option.defaultValue "No explanation given.") ])
          "summaryUncertainties",
          rows body.Uncertainties (fun _ u ->
              [ "text", Text $"{u.Passage.Reference} ({passageName u.Passage.Kind}, {revision u.Passage.Revision}): {u.Passage.Text}"
                "note", Text $"Read as: {u.Interpretation} {place u.Encounter u.Exchange}" ])
          "summaryBlind", Value(Text(if loaded then blind else ""))
          "summaryAssistance", rows (body.Blind |> Option.map _.Assistance |> Option.defaultValue []) (fun _ a -> [ "text", Text a ])
          "summaryRulings",
          rows body.Rulings (fun _ r ->
              [ "text", Text r.Text
                "note", Text(if r.Corrections.IsEmpty then "Not corrected." else "Corrected: " + (r.Corrections |> List.map correction |> String.concat " ")) ])
          "summaryCorrections", rows body.Corrections (fun _ c -> [ "text", Text(correction c) ])
          "summaryDebriefs", rows body.Debriefs (fun _ d -> [ "text", Text $"{d.Name}: {d.Text}" ])
          "summaryNoEncounters", Value(Flag(loaded && body.Encounters.IsEmpty))
          "summaryNoFlags", Value(Flag(loaded && body.Flags.IsEmpty))
          "summaryNoUncertainties", Value(Flag(loaded && body.Uncertainties.IsEmpty))
          "summaryNoRulings", Value(Flag(loaded && body.Rulings.IsEmpty))
          "summaryNoDebriefs", Value(Flag(loaded && body.Debriefs.IsEmpty)) ]
