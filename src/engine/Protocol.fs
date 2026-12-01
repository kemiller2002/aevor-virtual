/// Limen's browser/engine protocol (version 1) as Aevor reads and writes it:
/// the kernel's messages in, the engine's view, effects and handshake answer
/// out. Mechanics only; no Aevor decision is made here (AV-154).
///
/// Aevor requests Navigation (routes and the join link), Clipboard (copying the
/// join link) and Storage (this participant's own presentation preferences).
/// The shared-table transport is a later seam: until the server lands the room is
/// scripted in-process (Scripted.fs), so no Http effect is requested yet.
module Aevor.Engine.Protocol

open System.Text.Json
open System.Text.Json.Nodes
open Aevor.Engine.View
open Aevor.Engine.Json

/// A generated contract unit the engine was written against. The kernel
/// offers its own identity in the handshake; the engine accepts only this.
type Contract =
    { Id: string
      Version: int
      Fingerprint: string }

/// Limen Core's contract identity (`limen.core` v1, @echelon-foundry/limen 0.9.1).
let core =
    { Id = "limen.core"
      Version = 1
      Fingerprint = "sha256:2d5e16b7111fc78a319706b9927e4523cfcc519b7a2c9352ca8283ba32d6b71c" }

/// The newest protocol revision this engine speaks (1.4).
[<Literal>]
let ProtocolMinor = 4

/// The kernel offered an effect the engine cannot run without, or answered a
/// request the engine never made.
exception CapabilityFailed of capability: string * problem: string

type PageAddress =
    { Origin: string
      Path: string
      Query: string
      Hash: string }

type NavigationOutcome =
    | Moved of hash: string
    | Dispatched
    | NavigationFailed of reason: string

/// What came back for an Http request (Limen's EffectOutcome). The body is
/// read as text; the engine, not the kernel, decides what a status means.
type HttpOutcome =
    | HttpSucceeded of status: int * body: string
    | HttpFailed of reason: string
    | HttpCancelled
    /// The request may or may not have reached the server.
    | HttpUnknown of reason: string

type StorageOutcome =
    | StorageValue of value: string option
    | StorageFailed of reason: string

[<NoComparison; NoEquality>]
type Inbound =
    | Initialize of protocolVersion: int * effects: string list * page: PageAddress * handshake: JsonNode option
    /// `isChecked` is the radio or checkbox state (protocol 1.2), when sent.
    | Event of name: string * key: string option * value: string option * isChecked: bool option
    | LocationChanged of hash: string
    | NavigationResult of correlationId: string * NavigationOutcome
    | ClipboardResult of correlationId: string * succeeded: bool
    | StorageResult of correlationId: string * StorageOutcome
    | HttpResult of correlationId: string * HttpOutcome
    /// A scheduled wake-up fired (`limen.schedule`).
    | Woke of correlationId: string
    /// A focus request was answered (`limen.focus`); the engine never retries it.
    | Focused of correlationId: string

/// What the engine asks of the browser.
type Request =
    | Push of correlationId: string * url: string
    | Replace of correlationId: string * url: string
    | Copy of correlationId: string * text: string
    | StorageGet of correlationId: string * key: string
    | StorageSet of correlationId: string * key: string * value: string
    | Http of correlationId: string * method: string * url: string * headers: (string * string) list * body: string option
    /// Ask to be woken in `delayMs` (`limen.schedule`).
    | Wake of correlationId: string * delayMs: int
    /// Move focus to the element named `target` (and the row `key`, when given) (`limen.focus`).
    | FocusOn of correlationId: string * target: string * key: string option

/// An optional capability pack the engine selects when the kernel offers it,
/// at exactly this version and fingerprint.
type CapabilityOffer =
    { Id: string
      Version: int
      Fingerprint: string }

/// `limen.schedule` v1 (from @echelon-foundry/limen 0.9.1's generated contract).
let schedule =
    { Id = "limen.schedule"
      Version = 1
      Fingerprint = "sha256:627657798f0fa735ac6f955eb4f413e7c397f0aef6942b340a87683a30db54d0" }

/// `limen.focus` v1 (from @echelon-foundry/limen 0.9.1's generated contract).
let focus =
    { Id = "limen.focus"
      Version = 1
      Fingerprint = "sha256:6180bce797be6bf993594d62570550a2dc72507edc136263c52e262c5f7c66ec" }

let private location (path: string) (node: JsonNode) =
    required "path" path asString node, (optional "hash" path asString node |> Option.defaultValue "")

let private navigation (path: string) (node: JsonNode) =
    match required "kind" path asString node with
    | "Success" -> Moved(snd (location $"{path}.location" (required "location" path asObject node)))
    | "Dispatched" -> Dispatched
    | "Failure" -> NavigationFailed(required "reason" path asString node)
    | _ -> raise (MalformedInput($"{path}.kind", "a known navigation outcome"))

let private effectResult (node: JsonNode) =
    let path = "$.result"
    let correlation = required "correlationId" path asString node

    match required "kind" path asString node with
    | "NavigationResult" -> NavigationResult(correlation, navigation $"{path}.outcome" (required "outcome" path asObject node))
    | "ClipboardResult" ->
        let outcome = required "outcome" path asObject node

        match required "kind" $"{path}.outcome" asString outcome with
        | "Success" -> ClipboardResult(correlation, true)
        | "Failure" -> ClipboardResult(correlation, false)
        | _ -> raise (MalformedInput($"{path}.outcome.kind", "a known clipboard outcome"))
    | "StorageResult" ->
        let outcome = required "outcome" path asObject node
        let at = $"{path}.outcome"

        match required "kind" at asString outcome with
        | "Success" -> StorageResult(correlation, StorageValue(optional "value" at asString outcome))
        | "Failure" -> StorageResult(correlation, StorageFailed(required "reason" at asString outcome))
        | _ -> raise (MalformedInput($"{at}.kind", "a known Storage outcome"))
    | "HttpResult" ->
        let outcome = required "outcome" path asObject node
        let at = $"{path}.outcome"

        match required "kind" at asString outcome with
        | "Success" -> HttpResult(correlation, HttpSucceeded(required "status" at asInt outcome, optional "body" at asString outcome |> Option.defaultValue ""))
        | "Failure" -> HttpResult(correlation, HttpFailed(required "reason" at asString outcome))
        | "Cancelled" -> HttpResult(correlation, HttpCancelled)
        | "OutcomeUnknown" -> HttpResult(correlation, HttpUnknown(required "reason" at asString outcome))
        | _ -> raise (MalformedInput($"{at}.kind", "a known Http outcome"))
    | "CapabilityResult" ->
        let outcome = required "outcome" path asObject node

        match required "capability" path asString node, required "kind" $"{path}.outcome" asString outcome with
        | "limen.schedule", "Completed" -> Woke correlation
        | "limen.schedule", _ -> Woke correlation
        | "limen.focus", _ -> Focused correlation
        | other, _ -> raise (CapabilityFailed(other, $"Unexpected {other} ({correlation}): the application selected no such pack"))
    | other -> raise (CapabilityFailed(other, $"Unexpected {other} ({correlation}): the application requests no such effect"))

/// Reads one message from the kernel.
let decode (messageJson: string) =
    let message = parse messageJson |> asObject "$"

    match required "kind" "$" asString message with
    | "Initialize" ->
        let where = required "location" "$" asObject message
        let path, hash = location "$.location" where

        Initialize(
            required "protocolVersion" "$" asInt message,
            required "capabilities" "$" asArray message |> List.mapi (fun index item -> asString $"$.capabilities[{index}]" item),
            { Origin = required "origin" "$.location" asString where
              Path = path
              Query = optional "query" "$.location" asString where |> Option.defaultValue ""
              Hash = hash },
            tryField "handshake" message
        )
    | "Event" ->
        let event = required "event" "$" asObject message

        Event(
            required "name" "$.event" asString event,
            optional "key" "$.event" asString event,
            optional "value" "$.event" asString event,
            optional "checked" "$.event" asBool event
        )
    | "LocationChanged" -> LocationChanged(snd (location "$.location" (required "location" "$" asObject message)))
    | "EffectResult" -> effectResult (required "result" "$" asObject message)
    | "CapabilityFact" ->
        let capability = required "capability" "$" asString message
        raise (CapabilityFailed(capability, $"Unexpected CapabilityFact from {capability}: no capability pack is negotiated"))
    | _ -> raise (MalformedInput("$.kind", "a known message kind"))

// ---------------------------------------------------------------------------
// The handshake answer: accept the Core contract, selecting no capability pack.
// ---------------------------------------------------------------------------

[<NoComparison; NoEquality>]
type Handshake =
    | Accepted of minor: int * contract: JsonNode * capabilities: CapabilityOffer list
    | Rejected of reason: (Utf8JsonWriter -> unit)

/// A pre-1.1 kernel sends no offer; the engine refuses to run as a legacy engine.
let missing = Rejected(fun writer -> writer.WriteString("kind", "HandshakeMissing"))

let answer (offer: JsonNode option) =
    match offer with
    | None -> missing
    | Some offer ->
        let path = "$.handshake"
        let protocol = required "protocol" path asObject offer
        let major = required "major" $"{path}.protocol" asInt protocol
        let minor = required "minor" $"{path}.protocol" asInt protocol
        let contract = required "contract" path asObject offer

        let sameCore =
            required "unit" $"{path}.contract" asString contract = core.Id
            && required "version" $"{path}.contract" asInt contract = core.Version
            && required "fingerprint" $"{path}.contract" asString contract = core.Fingerprint

        if major <> 1 then
            Rejected(fun writer ->
                writer.WriteString("kind", "ProtocolUnsupported")
                writer.WritePropertyName "offered"
                writeNode writer protocol)
        elif not sameCore then
            Rejected(fun writer ->
                writer.WriteString("kind", "ContractMismatch")
                writer.WritePropertyName "expected"
                writer.WriteStartObject()
                writer.WriteString("unit", core.Id)
                writer.WriteNumber("version", core.Version)
                writer.WriteString("fingerprint", core.Fingerprint)
                writer.WriteEndObject()
                writer.WritePropertyName "offered"
                writeNode writer contract)
        else
            let offered =
                match tryField "capabilities" offer with
                | Some list ->
                    asArray "$.handshake.capabilities" list
                    |> List.mapi (fun index item ->
                        let at = $"$.handshake.capabilities[{index}]"
                        { Id = required "id" at asString item; Version = required "version" at asInt item; Fingerprint = required "fingerprint" at asString item })
                | None -> []

            Accepted(min minor ProtocolMinor, contract, [ schedule; focus ] |> List.filter (fun w -> List.contains w offered))

// ---------------------------------------------------------------------------
// The engine's reply: view, effects, and (to Initialize only) the handshake.
// ---------------------------------------------------------------------------

let private writeScalar (writer: Utf8JsonWriter) =
    function
    | Text text -> writer.WriteStringValue text
    | Flag flag -> writer.WriteBooleanValue flag
    | Number number -> writer.WriteNumberValue number

let private writeView (writer: Utf8JsonWriter) (view: ViewState) =
    writer.WriteStartObject()

    for name, value in view do
        writer.WritePropertyName name

        match value with
        | Value scalar -> writeScalar writer scalar
        | Items items ->
            writer.WriteStartArray()

            for item in items do
                writer.WriteStartObject()

                for field, scalar in item do
                    writer.WritePropertyName field
                    writeScalar writer scalar

                writer.WriteEndObject()

            writer.WriteEndArray()

    writer.WriteEndObject()

let private writeRequest (writer: Utf8JsonWriter) (request: Request) =
    writer.WriteStartObject()

    match request with
    | Push(id, url) ->
        writer.WriteString("kind", "Navigation")
        writer.WriteString("operation", "push")
        writer.WriteString("correlationId", id)
        writer.WriteString("url", url)
    | Replace(id, url) ->
        writer.WriteString("kind", "Navigation")
        writer.WriteString("operation", "replace")
        writer.WriteString("correlationId", id)
        writer.WriteString("url", url)
    | Copy(id, text) ->
        writer.WriteString("kind", "Clipboard")
        writer.WriteString("correlationId", id)
        writer.WriteString("operation", "writeText")
        writer.WriteString("text", text)
    | StorageGet(id, key) ->
        writer.WriteString("kind", "Storage")
        writer.WriteString("correlationId", id)
        writer.WriteString("operation", "get")
        writer.WriteString("key", key)
    | StorageSet(id, key, value) ->
        writer.WriteString("kind", "Storage")
        writer.WriteString("correlationId", id)
        writer.WriteString("operation", "set")
        writer.WriteString("key", key)
        writer.WriteString("value", value)
    | Http(id, method, url, headers, body) ->
        writer.WriteString("kind", "Http")
        writer.WriteString("correlationId", id)
        writer.WriteString("method", method)
        writer.WriteString("url", url)

        if not headers.IsEmpty then
            writer.WritePropertyName "headers"
            writer.WriteStartObject()
            headers |> List.iter (fun (name, value) -> writer.WriteString(name, value))
            writer.WriteEndObject()

        body |> Option.iter (fun text -> writer.WriteString("body", text))
        writer.WriteNumber("timeoutMs", 10000)
        writer.WriteString("response", "text")
        writer.WriteString("credentials", "omit")
    | Wake(id, delayMs) ->
        writer.WriteString("kind", "Capability")
        writer.WriteString("correlationId", id)
        writer.WriteString("capability", schedule.Id)
        writer.WriteNumber("version", schedule.Version)
        writer.WritePropertyName "request"
        writer.WriteStartObject()
        writer.WriteString("operation", "timeout")
        writer.WriteNumber("delayMs", delayMs)
        writer.WriteEndObject()
    | FocusOn(id, target, key) ->
        writer.WriteString("kind", "Capability")
        writer.WriteString("correlationId", id)
        writer.WriteString("capability", focus.Id)
        writer.WriteNumber("version", focus.Version)
        writer.WritePropertyName "request"
        writer.WriteStartObject()
        writer.WriteString("operation", "focus")
        writer.WritePropertyName "target"
        writer.WriteStartObject()
        writer.WriteString("name", target)
        key |> Option.iter (fun k -> writer.WriteString("key", k))
        writer.WriteEndObject()
        writer.WriteBoolean("preventScroll", false)
        writer.WriteEndObject()

    writer.WriteEndObject()

/// The engine's complete reply to one kernel message.
let encode (view: ViewState) (requests: Request list) (handshake: Handshake option) =
    write (fun writer ->
        writer.WriteStartObject()
        writer.WritePropertyName "view"
        writeView writer view
        writer.WritePropertyName "effects"
        writer.WriteStartArray()
        requests |> List.iter (writeRequest writer)
        writer.WriteEndArray()
        writer.WritePropertyName "cancellations"
        writer.WriteStartArray()
        writer.WriteEndArray()

        match handshake with
        | None -> ()
        | Some(Accepted(minor, contract, capabilities)) ->
            writer.WritePropertyName "handshake"
            writer.WriteStartObject()
            writer.WriteString("kind", "Accepted")
            writer.WritePropertyName "protocol"
            writer.WriteStartObject()
            writer.WriteNumber("major", 1)
            writer.WriteNumber("minor", minor)
            writer.WriteEndObject()
            writer.WritePropertyName "contract"
            writeNode writer contract
            writer.WritePropertyName "capabilities"
            writer.WriteStartArray()

            for c in capabilities do
                writer.WriteStartObject()
                writer.WriteString("id", c.Id)
                writer.WriteNumber("version", c.Version)
                writer.WriteString("fingerprint", c.Fingerprint)
                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteEndObject()
        | Some(Rejected reason) ->
            writer.WritePropertyName "handshake"
            writer.WriteStartObject()
            writer.WriteString("kind", "Rejected")
            writer.WritePropertyName "reason"
            writer.WriteStartObject()
            reason writer
            writer.WriteEndObject()
            writer.WriteEndObject()

        writer.WriteEndObject())
