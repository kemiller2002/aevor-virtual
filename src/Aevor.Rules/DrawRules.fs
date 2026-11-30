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
