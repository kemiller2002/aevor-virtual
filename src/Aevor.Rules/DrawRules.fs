namespace Aevor.Rules

open Aevor.Contracts

/// Configurable draw arithmetic (AV-107..AV-113). Only the parts the shared
/// fixtures in docs/requirements.md pin exactly are here; the rest is
/// EQ-086's (docs/OWNERSHIP.md).
[<RequireQualifiedAccess>]
module DrawRules =
    /// How many cards a rule asks for, given the configured hand's current
    /// size. Refill counts only the configured hand and draws zero when the
    /// target is met or exceeded (AV-108).
    let requested (quantity: DrawQuantity) (handSize: int) =
        match quantity with
        | Fixed n -> max 0 n
        | RefillTo target -> max 0 (target - handSize)

    /// The number granted under a hand limit (AV-111) before supply is
    /// considered. `DrawThenDiscard` grants the full request; the discard
    /// choice follows.
    let withinHandLimit (policy: HandLimitPolicy) (limit: int option) (handSize: int) (request: int) =
        match limit, policy with
        | None, _ -> request
        | Some _, DrawThenDiscard -> request
        | Some cap, DrawToCapacity -> max 0 (min request (cap - handSize))
        | Some cap, DeclineWholeDraw -> if handSize + request > cap then 0 else request

    /// The number granted from the supply available (AV-112), before any
    /// recycling.
    let fromSupply (policy: ShortagePolicy) (available: int) (request: int) =
        match policy with
        | AllOrNothing -> if available >= request then request else 0
        | PartialFulfilment
        | RecycleDiscards -> min request available

    /// One recipient of a deal and the size of the configured hand (AV-108).
    type Recipient = { Seat: SeatId; Hand: int }

    /// What one recipient was given and why it fell short, if it did (AV-114).
    type Allocation =
        { Seat: SeatId
          Requested: int
          Cards: CardCopyId list
          Reason: string option }

    type DealPlan =
        { /// In recipient order (ascending seat id, AV-113).
          Allocations: Allocation list
          /// Every dealt card in dealing order.
          Dealt: (SeatId * CardCopyId) list
          /// Discards turned into supply, in their new order; empty when no
          /// recycling happened (AV-112).
          Recycled: CardCopyId list
          /// The draw pile after the deal, top first.
          Supply: CardCopyId list }

    /// Round-robin counts: one per recipient per round while supply lasts.
    let private roundRobin (wants: int list) (available: int) =
        let grants = Array.zeroCreate wants.Length
        let wants = List.toArray wants
        let mutable left = available
        let mutable progressed = true

        while left > 0 && progressed do
            progressed <- false

            for i in 0 .. wants.Length - 1 do
                if left > 0 && grants[i] < wants[i] then
                    grants[i] <- grants[i] + 1
                    left <- left - 1
                    progressed <- true

        List.ofArray grants

    /// Counts per recipient under the shortage policy (AV-112, AV-113).
    let private grants (rule: DrawRule) (wants: int list) (available: int) =
        match rule.Shortage with
        | AllOrNothing ->
            wants
            |> List.mapFold (fun left w -> if left >= w then w, left - w else 0, left) available
            |> fst
        | PartialFulfilment
        | RecycleDiscards ->
            match rule.DealOrder with
            | OneCardPerRound -> roundRobin wants available
            | CompleteEachHand ->
                wants
                |> List.mapFold (fun left w -> let g = min w left in g, left - g) available
                |> fst

    /// The dealing order of recipient indexes for the granted counts.
    let private dealingOrder (rule: DrawRule) (granted: int list) =
        match rule.DealOrder with
        | CompleteEachHand -> granted |> List.mapi (fun i g -> List.replicate g i) |> List.concat
        | OneCardPerRound ->
            let most = if granted.IsEmpty then 0 else List.max granted

            [ for round in 1..most do
                  for i in 0 .. granted.Length - 1 do
                      if granted[i] >= round then
                          yield i ]

    /// Plans one award of a rule to its recipients from a pile (AV-107..
    /// AV-114). Pure apart from the injected source, which is used only to
    /// shuffle recycled discards. Recipients are dealt in ascending seat-id
    /// order so a tie is always broken by the stable id (AV-113).
    let plan
        (random: RandomSource)
        (rule: DrawRule)
        (handLimit: int option)
        (supply: CardCopyId list)
        (discards: CardCopyId list)
        (recipients: Recipient list)
        : DealPlan =
        let recipients = recipients |> List.sortBy _.Seat
        let asked = recipients |> List.map (fun r -> requested rule.Quantity r.Hand)

        let limited =
            List.map2 (fun (r: Recipient) ask -> withinHandLimit rule.HandLimit handLimit r.Hand ask) recipients asked

        let needed = List.sum limited

        let recycled, pool =
            if rule.Shortage = RecycleDiscards && needed > supply.Length && not discards.IsEmpty then
                let shuffled = RandomSource.shuffle random discards
                shuffled, supply @ shuffled
            else
                [], supply

        let granted = grants rule limited pool.Length
        let order = dealingOrder rule granted |> List.map (fun i -> recipients[i].Seat)

        let dealt = List.zip order (List.truncate order.Length pool)
        let left = List.skip order.Length pool

        let allocations =
            List.zip3 recipients (List.zip asked limited) granted
            |> List.map (fun (r, (ask, limit), got) ->
                let cards = dealt |> List.filter (fun (s, _) -> s = r.Seat) |> List.map snd

                let reason =
                    if got >= ask then None
                    elif limit < ask && got = limit then
                        Some(
                            match rule.HandLimit with
                            | DeclineWholeDraw -> $"The draw would exceed the hand limit, so none were drawn."
                            | _ -> $"The hand limit left room for {limit}."
                        )
                    elif rule.Shortage = AllOrNothing then
                        Some $"Only {pool.Length} cards were available and the rule needs all {limit} or none."
                    else
                        Some $"Only {got} cards were available."

                { Seat = r.Seat
                  Requested = ask
                  Cards = cards
                  Reason = reason })

        { Allocations = allocations
          Dealt = dealt
          Recycled = recycled
          Supply = left }

    /// Previews rules in order against sample hands and supply without
    /// touching anything live (AV-118): a fixed source, synthetic cards and
    /// pure inputs, so the real deck order and random outcomes cannot be
    /// disturbed. Each rule sees the hands the earlier ones left.
    let preview
        (handLimit: int option)
        (supply: int)
        (discards: int)
        (hands: (SeatId * int) list)
        (rules: DrawRule list)
        : (string * DealPlan) list =
        let random = RandomSource.deterministic 0UL
        let cards prefix n = [ for i in 1..n -> CardCopyId $"{prefix}{i}" ]

        rules
        |> List.fold
            (fun (state: int * int * (SeatId * int) list, out) rule ->
                let (s, d, hs) = state

                let p =
                    plan random rule handLimit (cards "s" s) (cards "d" d) [ for (seat, h) in hs -> { Seat = seat; Hand = h } ]

                let granted = p.Allocations |> List.map (fun a -> a.Seat, a.Cards.Length) |> Map.ofList
                let hs' = hs |> List.map (fun (seat, h) -> seat, h + (granted |> Map.tryFind seat |> Option.defaultValue 0))
                let d' = if p.Recycled.IsEmpty then d else 0
                (p.Supply.Length, d', hs'), out @ [ rule.Id, p ])
            ((supply, discards, hands), [])
        |> snd
