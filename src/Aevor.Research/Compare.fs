namespace Aevor.Research

open Aevor.Contracts
open Aevor.Table

/// A rate with the denominator it was taken over; no denominator, no rate
/// (AV-072).
type Rate =
    { Numerator: int
      Denominator: int }

type SessionRecord =
    { Session: string
      Scenario: string
      Package: string
      Experience: string
      GroupSize: int
      Counts: SessionCounts
      Flags: int
      /// Shared debriefs and flag explanations, kept beside the counts.
      Notes: string list }

type Dimension =
    | ByScenario
    | ByPackage
    | ByExperience
    | ByGroupSize

type ComparisonRow =
    { Key: string
      /// The sample size: sessions in this row.
      Sessions: int
      Drawn: int
      Opportunities: int
      Played: int
      PlayedPerOpportunity: Rate
      ResolveSpent: int
      Injuries: int
      Flags: int
      Notes: string list }

/// Compares recorded sessions by scenario, package, experience and group
/// size, always with sample sizes and denominators (AV-072). A session enters
/// only when at least one participant agreed to share in exports.
[<RequireQualifiedAccess>]
module Compare =
    let dimensionName =
        function
        | ByScenario -> "scenario"
        | ByPackage -> "package"
        | ByExperience -> "experience"
        | ByGroupSize -> "group size"

    let recordFor (family: ConsentRecord list option) (salt: string) (events: EventEnvelope list) : SessionRecord option =
        match events with
        | [] -> None
        | first :: _ when Practice.isPractice first.Room -> None
        | first :: _ ->
            // Consent is the family's when the host knows it, and is judged per event.
            let records = family |> Option.defaultWith (fun () -> FamilyConsent.records [ events ])
            let consents = FamilyConsent.current records
            let eligible scope seat at = FamilyConsent.eligible records scope seat at
            let sharing = Consent.seatsFor consents ShareInExport

            if sharing.IsEmpty then
                None
            else
                let state = Decider.fold events

                let experiences =
                    sharing |> Set.toList |> List.choose (fun s -> consents[s].Experience) |> List.distinct

                // Free text enters a comparison only once the reviewer approved its
                // current version (DF-AEVOR-2026-0019 item 3).
                let notes = Review.approved consents (Review.passages events) |> Map.values |> List.ofSeq

                Some
                    { Session = Export.pseudonym salt first.Room (SeatId "room")
                      Scenario =
                        events
                        |> List.tryPick (fun e -> match e.Event with ScenarioLaunched(r, _) -> Some r.Id | _ -> None)
                        |> Option.defaultValue "none"
                      Package = state.Rules |> Option.map (fun r -> let (PackageId p) = r.Package in $"{p} r{r.Revision}") |> Option.defaultValue "none"
                      Experience =
                        match experiences with
                        | [] -> "not stated"
                        | [ one ] -> string one
                        | _ -> "mixed"
                      GroupSize = state.Seats |> Map.values |> Seq.filter (fun s -> s.State <> Removed && s.Roles.Contains Player) |> Seq.length
                      Counts = Counts.buildEligible Counts.defaults sharing (fun seat at -> eligible ShareInExport seat at) events
                      Flags = events |> List.sumBy (fun e -> match e.Event with FrictionFlagged(_, _, s, _, _) when eligible ShareFlags s e.RecordedAt -> 1 | _ -> 0)
                      Notes = notes }

    let private key dim (r: SessionRecord) =
        match dim with
        | ByScenario -> r.Scenario
        | ByPackage -> r.Package
        | ByExperience -> r.Experience
        | ByGroupSize -> string r.GroupSize

    let record (salt: string) (events: EventEnvelope list) = recordFor None salt events

    let by (dim: Dimension) (records: SessionRecord list) : ComparisonRow list =
        records
        |> List.groupBy (key dim)
        |> List.sortBy fst
        |> List.map (fun (k, rs) ->
            let sum f = rs |> List.sumBy f
            let played = sum _.Counts.Played
            let opportunities = sum _.Counts.Opportunities

            { Key = k
              Sessions = rs.Length
              Drawn = sum _.Counts.Drawn
              Opportunities = opportunities
              Played = played
              PlayedPerOpportunity = { Numerator = played; Denominator = opportunities }
              ResolveSpent = sum _.Counts.ResolveSpent
              Injuries = sum _.Counts.Injuries
              Flags = sum _.Flags
              Notes = rs |> List.collect _.Notes })
