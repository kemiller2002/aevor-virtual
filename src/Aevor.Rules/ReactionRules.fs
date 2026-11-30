namespace Aevor.Rules

open Aevor.Contracts

/// Ordering of competing reaction intentions (AV-131, AV-132). Network
/// arrival order never decides a conflict: either the pinned package
/// declares an unambiguous priority, or a recorded game master ruling does.
[<RequireQualifiedAccess>]
module ReactionRules =
    /// Who a package may allow to react (`ReactionPolicy.WhoMayReact`).
    let knownWhoMayReact = set [ "all-seats"; "involved-seats"; "game-masters" ]

    /// The class an intention belongs to, as named in a package's priority
    /// list: "play-card", "spend:<resource>" (or "spend" for any resource),
    /// "pass".
    let classOf (intent: ReactionIntent) =
        match intent with
        | PlayCardReaction _ -> "play-card"
        | SpendResource(_, resource, _) -> $"spend:{resource}"
        | Pass -> "pass"

    let isEffectful (intent: ReactionIntent) =
        match intent with
        | Pass -> false
        | _ -> true

    let private rank (priority: string list) (intent: ReactionIntent) =
        let cls = classOf intent

        priority
        |> List.tryFindIndex (fun entry -> entry = cls || (entry = "spend" && cls.StartsWith "spend:"))

    type Ordering =
        /// The order the package's rules apply the intentions in.
        | Ordered of (SeatId * ReactionIntent) list
        /// A game master ruling must decide: the priority is unspecified or
        /// leaves two seats tied (AV-132).
        | NeedsRuling of reason: string

    /// Orders effectful intentions. Passes are preserved by the caller but
    /// never apply. One effectful intention needs no priority.
    let order (policy: ReactionPolicy) (intentions: (SeatId * ReactionIntent) list) : Ordering =
        let effectful = intentions |> List.filter (snd >> isEffectful)

        match effectful with
        | []
        | [ _ ] -> Ordered effectful
        | _ ->
            match policy.Priority with
            | None -> NeedsRuling "The package declares no priority for competing reactions."
            | Some priority ->
                let ranked = effectful |> List.map (fun (seat, intent) -> rank priority intent, seat, intent)

                if ranked |> List.exists (fun (r, _, _) -> r.IsNone) then
                    NeedsRuling "A reaction is not covered by the package's priority."
                else
                    let ties =
                        ranked
                        |> List.groupBy (fun (r, _, _) -> r)
                        |> List.exists (fun (_, group) -> (group |> List.map (fun (_, s, _) -> s) |> List.distinct).Length > 1)

                    if ties then
                        NeedsRuling "Two seats react at the same priority."
                    else
                        // Stable: equal ranks (same seat) keep submission order.
                        Ordered(ranked |> List.sortBy (fun (r, _, _) -> r) |> List.map (fun (_, s, i) -> s, i))
