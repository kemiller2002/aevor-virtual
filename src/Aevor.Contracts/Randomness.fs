namespace Aevor.Contracts

/// The randomness seam (AV-077, AV-019, AV-026). Dice faces and deck order are
/// sampled only on the server, once, and stored as results; the source itself
/// (and any seed) never leaves the session host and never appears in an event,
/// snapshot, diagnostic or export.
///
/// The production source is composed by the session host
/// (Aevor.Session.HostRandom.cryptographic); contracts carry no implementation
/// a client could use to predict anything.
type RandomSource =
    { /// A uniformly distributed integer in [0, bound). `bound` must be > 0.
      NextBelow: int -> int }

[<RequireQualifiedAccess>]
module RandomSource =
    /// A deterministic source for tests and fixtures only (SplitMix64). The
    /// host configuration refuses it outside test composition.
    let deterministic (seed: uint64) : RandomSource =
        let state = ref seed

        let next () =
            state.Value <- state.Value + 0x9E3779B97F4A7C15UL
            let mutable z = state.Value
            z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
            z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
            z ^^^ (z >>> 31)

        { NextBelow = fun bound -> int (next () % uint64 bound) }

    /// A die face in [1, sides].
    let face (source: RandomSource) (sides: int) = source.NextBelow sides + 1

    /// Fisher-Yates over an immutable list; returns a new order.
    let shuffle (source: RandomSource) (items: 'T list) : 'T list =
        let array = List.toArray items

        for i in array.Length - 1 .. -1 .. 1 do
            let j = source.NextBelow(i + 1)
            let held = array[i]
            array[i] <- array[j]
            array[j] <- held

        List.ofArray array
