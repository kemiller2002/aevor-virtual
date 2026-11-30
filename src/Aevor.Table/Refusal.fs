namespace Aevor.Table

open Aevor.Contracts

/// An expected refusal (AV-157: a typed domain outcome, never an exception).
type Refusal = { Code: string; Explanation: string }

[<RequireQualifiedAccess>]
module Refusal =
    let illegal (what: string) (state: string) =
        { Code = RejectionCode.illegalTransition
          Explanation = $"{what} is not possible while {state}." }

    let toRejection (current: Sequence) (refusal: Refusal) : Rejection =
        { Code = refusal.Code
          Explanation = refusal.Explanation
          Current = current }
