namespace Aevor.Research

open Aevor.Contracts

/// Research consent as the events record it (AV-068). The latest
/// `ConsentRecorded` per seat counts; a seat that never recorded one has
/// agreed to nothing. Gameplay never reads this module.
[<RequireQualifiedAccess>]
module Consent =
    /// The consent that stands for one room's events: the latest record per
    /// purpose, in the order the host recorded them. For a room that belongs to
    /// a family, the host passes `FamilyConsent.current` over the whole family
    /// instead (DF-AEVOR-2026-0019 item 5).
    let latest (events: EventEnvelope list) : Map<SeatId, ResearchConsent> =
        FamilyConsent.current (FamilyConsent.records [ events ])

    let allows (consents: Map<SeatId, ResearchConsent>) (scope: ConsentScope) (seat: SeatId) =
        consents |> Map.tryFind seat |> Option.exists (fun c -> List.contains scope c.Scopes)

    /// Seats that agreed to `scope`.
    let seatsFor (consents: Map<SeatId, ResearchConsent>) (scope: ConsentScope) =
        consents |> Map.filter (fun _ c -> List.contains scope c.Scopes) |> Map.keys |> Set.ofSeq
