/// The composition root the WebAssembly shim calls into: the one place that
/// holds the page's mutable state, behind one string-in/string-out function,
/// under the Aegis boundary. The shim cannot thread state between calls.
module Aevor.Engine.Runtime

open Aegis
open Aevor.Engine.Protocol
open Aevor.Engine.Json

let private aegis =
    lazy
        (match Bootstrap.validate None (Aegis.configure "Aevor" None [ Sinks.standardError ]) with
         | Ok valid -> valid
         | Result.Error problems -> invalidOp $"Invalid Aevor Aegis configuration: {problems}")

type Shown =
    { Title: string
      Message: string
      Reference: string }

type Session =
    { Model: Model option
      Fault: Shown option }

let private faultView (fault: Shown option) : View.ViewState =
    let v name value = name, View.Value(View.Text value)

    [ "hasOperationalFault", View.Value(View.Flag fault.IsSome)
      v "operationalFaultTitle" (fault |> Option.map _.Title |> Option.defaultValue "")
      v "operationalFaultMessage" (fault |> Option.map _.Message |> Option.defaultValue "")
      v "operationalFaultReference" (fault |> Option.map _.Reference |> Option.defaultValue "") ]

let private classify (aegis: AegisConfig) (scope: Scope) (ex: exn) =
    let code, message =
        match ex with
        | :? System.Text.Json.JsonException
        | MalformedInput _ -> "AEVOR.BOUNDARY.MESSAGE_INVALID", "Aevor could not read a message from the page. Nothing on this page was changed by it."
        | CapabilityFailed _ -> "AEVOR.BOUNDARY.CAPABILITY_UNAVAILABLE", "This browser could not provide something Aevor needs. Nothing on this page was changed by it."
        | _ -> "AEVOR.BOUNDARY.UNEXPECTED", "Aevor encountered an unexpected problem. Nothing on this page was changed by it."

    // The exception's own text can hold what the page sent, so only its type is recorded.
    let withheld = System.InvalidOperationException($"{ex.GetType().FullName}; its message is withheld.") :> exn
    Aegis.faultOf aegis scope (FaultCode code) DataFailure FaultSeverity.Error OperationOnly Transient Continue message withheld

let private capture (config: AegisConfig) (step: unit -> 'a) : Result<'a, Shown> =
    let scope = Aegis.scope config "Aevor.dispatch" Map.empty

    Aegis.capture config scope (classify config) step
    |> Result.mapError (fun fault ->
        let p = Presentation.present "Aevor could not complete that operation" fault
        { Title = p.Title; Message = p.Message; Reference = p.Reference })

let private reply (session: Session) (requests: Request list) (handshake: Handshake option) =
    let view =
        match session.Model with
        | Some model -> Project.view model
        | None -> Project.blank

    encode (view @ faultView session.Fault) requests handshake

/// Pure apart from Aegis' ids: (session, message) -> (session, reply).
let handle (config: AegisConfig) (session: Session) (messageJson: string) =
    let attempt () =
        let inbound = decode messageJson

        match inbound with
        | Initialize(version, effects, _, offer) ->
            if version <> 1 then raise (MalformedInput("$.protocolVersion", $"Unsupported protocol version {version}"))
            elif not (List.contains "Navigation" effects && List.contains "Storage" effects && List.contains "Clipboard" effects && List.contains "Http" effects) then
                raise (CapabilityFailed("Navigation", "The kernel does not offer the Navigation, Storage, Clipboard and Http effects Aevor needs"))

            match answer offer with
            | Rejected _ as rejected -> session, [], Some rejected
            | Accepted _ as accepted ->
                let model, requests = Update.step None inbound
                { session with Model = Some model }, requests, Some accepted
        | _ ->
            let model, requests = Update.step session.Model inbound
            { session with Model = Some model }, requests, None

    match capture config attempt with
    | Ok(next, requests, handshake) -> { next with Fault = None }, reply { next with Fault = None } requests handshake
    | Result.Error fault ->
        let faulted = { session with Fault = Some fault }
        faulted, reply faulted [] None

let mutable private session = { Model = None; Fault = None }

/// One kernel message for the Aevor page (src/kernel/index.html).
let dispatch (messageJson: string) =
    let next, text = handle aegis.Value session messageJson
    session <- next
    text
