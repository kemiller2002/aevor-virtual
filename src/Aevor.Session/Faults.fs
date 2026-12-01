namespace Aevor.Session

open Aegis

/// The Aegis boundary at unexpected .NET operational faults (AV-157):
/// persistence, synchronization and external providers. Expected game
/// decisions never reach here; they are typed Refusals. A fault records its
/// code, category and operation, and of the exception only its type: the
/// message could hold private gameplay content (AV-061, AV-078).
[<RequireQualifiedAccess>]
module Faults =
    [<Literal>]
    let PersistenceUnavailable = "AEVOR.PERSISTENCE.UNAVAILABLE"

    [<Literal>]
    let CommitOutcomeUnknown = "AEVOR.PERSISTENCE.OUTCOME_UNKNOWN"

    [<Literal>]
    let Unexpected = "AEVOR.SESSION.UNEXPECTED"

    let configure (sinks: Sinks.Sink list) =
        match Bootstrap.validate None (Aegis.configure "Aevor" None sinks) with
        | Ok valid -> valid
        | Error problems -> invalidOp $"Invalid Aevor Aegis configuration: {problems}"

    /// The exception with its message withheld.
    let withheld (ex: exn) : exn =
        System.InvalidOperationException($"{ex.GetType().FullName}; its message is withheld: it may hold private gameplay content.")
        :> exn

    let private classify (aegis: AegisConfig) (scope: Scope) (ex: exn) =
        let code =
            match ex with
            | :? System.TimeoutException -> CommitOutcomeUnknown
            | :? System.IO.IOException -> PersistenceUnavailable
            | _ -> Unexpected

        Aegis.faultOf
            aegis
            scope
            (FaultCode code)
            IntegrationFailure
            FaultSeverity.Error
            OperationOnly
            Transient
            Continue
            "Aevor could not confirm that operation. Check its outcome before retrying."
            (withheld ex)

    /// Runs one operational step at the boundary. Programming defects keep
    /// Aegis's fail-loud semantics and are re-raised, not returned.
    let capture (aegis: AegisConfig) (operation: string) (step: unit -> 'result) : Result<'result, Fault> =
        let scope = Aegis.scope aegis operation Map.empty
        let result = Aegis.capture aegis scope (classify aegis) step

        match result with
        | Error _ -> FaultLog.expect ()
        | Ok _ -> ()

        result

    /// `capture` for asynchronous work: store, notifier and catch-up calls.
    let captureAsync (aegis: AegisConfig) (operation: string) (work: Async<'result>) : Async<Result<'result, Fault>> =
        async {
            match! Async.Catch work with
            | Choice1Of2 value -> return Ok value
            | Choice2Of2 ex ->
                return
                    capture aegis operation (fun () ->
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw ex
                        Unchecked.defaultof<'result>)
        }

    let code (fault: Fault) =
        let (FaultCode code) = fault.Code
        code
