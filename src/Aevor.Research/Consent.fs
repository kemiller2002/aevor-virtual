namespace Aevor.Research

open Aevor.Contracts

/// Research consent as the events record it (AV-068). The latest
/// `ConsentRecorded` per seat counts; a seat that never recorded one has
/// agreed to nothing. Gameplay never reads this module.
[<RequireQualifiedAccess>]
module Consent =
    let latest (events: EventEnvelope list) : Map<SeatId, ResearchConsent> =
        events
        |> List.fold
            (fun m e ->
                match e.Event with
                | ConsentRecorded(seat, c) -> m.Add(seat, c)
                | _ -> m)
            Map.empty

    let allows (consents: Map<SeatId, ResearchConsent>) (scope: ConsentScope) (seat: SeatId) =
        consents |> Map.tryFind seat |> Option.exists (fun c -> List.contains scope c.Scopes)

    /// Seats that agreed to `scope`.
    let seatsFor (consents: Map<SeatId, ResearchConsent>) (scope: ConsentScope) =
        consents |> Map.filter (fun _ c -> List.contains scope c.Scopes) |> Map.keys |> Set.ofSeq
