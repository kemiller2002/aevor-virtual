module Aevor.Session.Tests.FaultTests

open System
open Xunit
open Aevor.Session

let private aegis = Faults.configure [ Aegis.Sinks.noOp ]

[<Fact>]
let ``an unknown commit outcome is an Aegis fault with its message withheld (AV-157)`` () =
    let secret = "Ada holds the Ace of Knives"

    let result: Result<unit, Aegis.Fault> =
        Faults.capture aegis "append" (fun () -> raise (TimeoutException secret))

    match result with
    | Error fault ->
        Assert.Equal(Faults.CommitOutcomeUnknown, Faults.code fault)
        Assert.DoesNotContain(secret, sprintf "%A" fault)
    | Ok() -> failwith "no fault"

[<Fact>]
let ``an expected outcome passes through untouched`` () =
    let result = Faults.capture aegis "read" (fun () -> 42)
    Assert.True((result = Ok 42))
