namespace Aevor.Table

open Aevor.Contracts
open Aevor.Rules

/// What a joining or reclaimed seat is dealt (AV-109), by the package's
/// explicit policies. Reclaiming defaults to retaining the existing hand.
[<RequireQualifiedAccess>]
module SeatPolicyDecisions =
    /// The occurrence of the opening deal already made, if any, recovered
    /// from its award ids ("{occurrence}/{rule}/{seat}").
    let private openingOccurrence (package: RulesPackage) (state: TableState) =
        let rules = package.DrawRules |> List.filter (fun r -> r.Occasion = OpeningDeal) |> List.map _.Id

        state.DrawLog
        |> List.tryFind (fun e -> List.contains e.Rule rules && e.Award.EndsWith $"/{e.Rule}/{e.Seat}")
        |> Option.map (fun e ->
            let suffix = $"/{e.Rule}/{e.Seat}"
            e.Award.Substring(0, e.Award.Length - suffix.Length))

    /// Events dealt to a seat that has just joined, given the state with its
    /// claim already applied.
    let afterClaim (catalog: DrawDecisions.Catalog) (context: DecisionContext) (joined: TableState) (seat: SeatId) : Decided list =
        match Guards.package catalog joined with
        | Ok package when joined.State = Active && package.Settings.Seats.LateJoin = DealOpeningOnJoin ->
            match openingOccurrence package joined with
            | Some occurrence -> DrawDecisions.award context package joined seat OpeningDeal occurrence (Some [ seat ])
            | None -> []
        | _ -> []

    /// Returns the seat's hand to the discard piles and deals the opening
    /// hand again, under an occurrence that makes its awards unique (AV-109).
    /// Does nothing unless the package's policy asks for a redeal.
    let private redeal
        (catalog: DrawDecisions.Catalog)
        (context: DecisionContext)
        (state: TableState)
        (seat: SeatId)
        (tag: string)
        (policyOf: RulesPackage -> ReclaimPolicy)
        : Decided list =
        match Guards.package catalog state with
        | Ok package when policyOf package = RedealOpening && state.State = Active ->
            match openingOccurrence package state with
            | None -> []
            | Some occurrence ->
                let returned =
                    [ for card in TableState.hand seat state do
                          let (copy, zone) = state.Cards[card]

                          match state.Homes |> Map.tryFind card with
                          | Some home ->
                              yield
                                  Guards.decided
                                      (SeatsAndGameMasters(set [ seat ]))
                                      (CardMoved(copy, zone, InPile(TableState.discardOf home)))
                          | None -> () ]

                let working = Evolve.speculate seat state returned
                returned @ DrawDecisions.award context package working seat OpeningDeal $"{occurrence}#{tag}" (Some [ seat ])
        | _ -> []

    /// A reclaimed seat keeps its hand unless the package says to redeal.
    let afterRecover (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (seat: SeatId) (generation: int) : Decided list =
        redeal catalog context state seat $"reclaim-{generation}" (fun p -> p.Settings.Seats.Reclaim)

    /// A seat that takes over a character keeps its hand unless the package
    /// says to redeal. The sequence number keeps each change's awards unique.
    let afterControllerChange (catalog: DrawDecisions.Catalog) (context: DecisionContext) (state: TableState) (seat: SeatId) : Decided list =
        redeal catalog context state seat $"controller-{Sequence.value state.Sequence}" (fun p -> p.Settings.Seats.ControllerChange)
