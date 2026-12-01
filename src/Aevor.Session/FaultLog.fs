namespace Aevor.Session

open System
open System.Collections.Concurrent
open System.Text.Json
open System.Text.RegularExpressions
open System.Threading
open Aegis

/// One row of the fault log (OWNER-2026-12-01-01). It has no field that can
/// hold an exception message, a stack trace, a request body, a credential or
/// gameplay content, and none may be added without a decision that overrides
/// AV-061 and AV-078.
type FaultRecord =
    { OccurredAt: DateTimeOffset
      /// The .NET type name of the exception, never its message.
      FaultType: string
      /// A stable `AEVOR.*` or `AEGIS.*` code.
      ErrorCode: string
      /// The route template (`/api/rooms/{room}/events`), never the raw path.
      Route: string option
      Status: int option
      CorrelationId: string
      /// The operational correlation id of the room the request addressed (see
      /// OperationalCorrelation): opaque, and None when the host has no key.
      RoomCorrelation: string option }

/// Stores one record. An implementation must not throw: the fault log never
/// fails a request.
type FaultWriter = FaultRecord -> Async<unit>

/// What Aegis knows of a fault before the request that caused it has ended.
type FaultDraft =
    { OccurredAt: DateTimeOffset
      FaultType: string
      ErrorCode: string
      CorrelationId: string }

/// The faults recorded during one request, held until its route and final
/// status are known. Aegis delivers to its sinks after `capture` has returned,
/// so the request counts the faults it expects and `flush` waits for them.
type RequestFaults() =
    let pending = ConcurrentQueue<FaultDraft>()
    let expected = ref 0
    let delivered = ref 0

    /// A capture on this request produced a fault that Aegis will report.
    member _.Expect() = Interlocked.Increment(&expected.contents) |> ignore

    member _.Add(draft: FaultDraft) =
        pending.Enqueue draft
        Interlocked.Increment(&delivered.contents) |> ignore

    member _.Outstanding = expected.Value > delivered.Value

    member _.Drain() : FaultDraft list =
        let rec take acc =
            match pending.TryDequeue() with
            | true, item -> take (item :: acc)
            | _ -> List.rev acc

        take []

/// The Aegis sink that feeds the fault log. Of an Aegis event it reads only
/// the code, the correlation id, the time and the exception's type name; the
/// rest of the event (user message, technical details, context) is not kept.
[<RequireQualifiedAccess>]
module FaultLog =
    let private current = AsyncLocal<RequestFaults option>()

    /// Faults reported on this request's flow are held for `flush`.
    let enter () : RequestFaults =
        let scope = RequestFaults()
        current.Value <- Some scope
        scope

    /// Called where a fault is captured: if the flow belongs to a request, the
    /// request will wait for Aegis to report it.
    let expect () =
        match current.Value with
        | Some faults -> faults.Expect()
        | None -> ()

    let private typePattern = Regex(@"^[A-Za-z_][A-Za-z0-9_.`+]{0,198}$", RegexOptions.CultureInvariant)
    let private codePattern = Regex(@"^[A-Za-z0-9_.]{1,100}$", RegexOptions.CultureInvariant)
    let private idPattern = Regex(@"^[A-Za-z0-9_-]{1,100}$", RegexOptions.CultureInvariant)
    let private withheldPattern = Regex(@"^([A-Za-z_][A-Za-z0-9_.`+]{0,198}); its message is withheld", RegexOptions.CultureInvariant)

    /// A type name that is safe to store: an identifier-shaped string or "unknown".
    let safeTypeName (name: string | null) =
        match name with
        | null -> "unknown"
        | name when typePattern.IsMatch name -> name
        | _ -> "unknown"

    let private roomPattern = Regex(@"^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)

    /// A room id as a route value, only when it has the shape of one: the value
    /// comes from the URL, and nothing else is stored from it.
    let safeRoom (value: string | null) : string option =
        match value with
        | null -> None
        | value when roomPattern.IsMatch value -> Some value
        | _ -> None

    let typeNameOf (ex: exn) = safeTypeName (ex.GetType().FullName)

    /// The draft of one serialized Aegis event, or None for an event that is
    /// not a fault report. Pure.
    let draftOf (json: string) : FaultDraft option =
        try
            use document = JsonDocument.Parse json
            let root = document.RootElement

            let text (name: string) =
                match root.TryGetProperty name with
                | true, value when value.ValueKind = JsonValueKind.String -> Option.ofObj (value.GetString())
                | _ -> None

            let faultType =
                match text "technicalDetails" |> Option.map withheldPattern.Match with
                | Some m when m.Success -> safeTypeName m.Groups[1].Value
                | _ -> "unknown"

            match text "eventType", text "code", text "correlationId", text "timestamp" with
            | Some("FaultRecorded" | "FaultRepeated"), Some code, Some correlation, Some stamp when
                codePattern.IsMatch code && idPattern.IsMatch correlation
                ->
                match DateTimeOffset.TryParse(stamp, null, Globalization.DateTimeStyles.RoundtripKind) with
                | true, at ->
                    Some
                        { OccurredAt = at
                          FaultType = faultType
                          ErrorCode = code
                          CorrelationId = correlation }
                | _ -> None
            | _ -> None
        with _ ->
            None

    let record (route: string option) (roomCorrelation: string option) (status: int option) (draft: FaultDraft) : FaultRecord =
        { OccurredAt = draft.OccurredAt
          FaultType = draft.FaultType
          ErrorCode = draft.ErrorCode
          Route = route
          Status = status
          CorrelationId = draft.CorrelationId
          RoomCorrelation = roomCorrelation }

    /// The Aegis sink. On a request's flow a fault waits for `flush`, which
    /// knows the route and status; elsewhere it is written at once.
    let sink (write: FaultWriter) : Sinks.Sink =
        { Sinks.noOp with
            Write =
                fun json ->
                    let scope = current.Value

                    async {
                        match draftOf json, scope with
                        | None, _ -> ()
                        | Some draft, Some faults -> faults.Add draft
                        | Some draft, None -> do! write (record None None None draft) } }

    /// Writes the faults a request recorded, with its route template, the room's
    /// operational correlation id and the final status.
    let flush (write: FaultWriter) (faults: RequestFaults) (route: string option) (roomCorrelation: string option) (status: int) : Async<unit> =
        async {
            // Bounded: a report that never arrives must not hold the request open.
            let deadline = DateTime.UtcNow.AddSeconds 2.0

            while faults.Outstanding && DateTime.UtcNow < deadline do
                do! Async.Sleep 10

            for draft in faults.Drain() do
                do! write (record route roomCorrelation (Some status) draft)
        }
