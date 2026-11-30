namespace Aevor.Session

open System.Security.Cryptography
open Aevor.Contracts

/// The production randomness source, composed only in the session host
/// (AV-019, AV-077). Tests compose RandomSource.deterministic instead.
[<RequireQualifiedAccess>]
module HostRandom =
    let cryptographic: RandomSource =
        { NextBelow = fun bound -> RandomNumberGenerator.GetInt32 bound }
