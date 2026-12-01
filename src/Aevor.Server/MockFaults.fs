namespace Aevor.Server

open System
open System.IO
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Session

/// What the mock transport does to one request (WI-0210, DF-AEVOR-2026-0021).
/// All three act at the HTTP boundary, around the real pipeline: nothing in
/// the decider, the projection or the stores is faked.
type MockFault =
    /// Holds the request, then serves it normally.
    | Delay of milliseconds: int
    /// Answers 422 with a rejection and commits nothing.
    | Reject
    /// Serves the request (a command commits), then cuts the connection
    /// before the acknowledgement reaches the device (AV-019, AV-126).
    | DropAcknowledgement

/// Which of a room's requests a fault applies to.
type MockTarget =
    | Commands
    | Events

/// Faults waiting for the next matching request of a room, in order.
type FaultPlan = (MockTarget * MockFault) list

/// What the transport boundary did, for a spec to assert on.
type MockFaultRecord =
    { Room: string
      Target: string
      Fault: string
      Path: string }

[<RequireQualifiedAccess>]
module MockFaults =
    let private gate = obj ()
    let mutable private pending: Map<string, FaultPlan> = Map.empty
    let mutable private applied: MockFaultRecord list = []

    let private name (fault: MockFault) =
        match fault with
        | Delay ms -> $"delay {ms}"
        | Reject -> "reject"
        | DropAcknowledgement -> "drop-acknowledgement"

    let private targetName =
        function
        | Commands -> "commands"
        | Events -> "events"

    /// Replaces a room's waiting faults.
    let arm (room: string) (plan: FaultPlan) = lock gate (fun () -> pending <- pending.Add(room, plan))

    let clear () =
        lock gate (fun () ->
            pending <- Map.empty
            applied <- [])

    let waiting () = lock gate (fun () -> pending)
    let history () = lock gate (fun () -> List.rev applied)

    /// The first waiting fault for this target, removed from the plan.
    let private take (room: string) (target: MockTarget) (path: string) : MockFault option =
        lock gate (fun () ->
            match pending.TryFind room with
            | None -> None
            | Some plan ->
                match plan |> List.tryFindIndex (fun (t, _) -> t = target) with
                | None -> None
                | Some index ->
                    let _, fault = plan[index]
                    pending <- pending.Add(room, plan |> List.indexed |> List.filter (fun (i, _) -> i <> index) |> List.map snd)

                    applied <-
                        { Room = room
                          Target = targetName target
                          Fault = name fault
                          Path = path }
                        :: applied

                    Some fault)

    /// The target a request is, or None for every other request.
    let classify (ctx: HttpContext) : (string * MockTarget) option =
        let parts = (string ctx.Request.Path.Value).Split('/', StringSplitOptions.RemoveEmptyEntries)

        match ctx.Request.Method, parts with
        | "POST", [| "api"; "rooms"; room; "commands" |] -> Some(Uri.UnescapeDataString room, Commands)
        | "GET", [| "api"; "rooms"; room; "events" |] -> Some(Uri.UnescapeDataString room, Events)
        | _ -> None

    /// Runs a request through its room's next fault. `rejection` builds the
    /// body of a refusal for a room, from the real wire contract.
    let around (rejection: string -> Async<string>) (ctx: HttpContext) (next: unit -> Task) : Task =
        task {
            match classify ctx with
            | None -> do! next ()
            | Some(room, target) ->
                match take room target (string ctx.Request.Path.Value) with
                | None -> do! next ()
                | Some(Delay ms) ->
                    do! Task.Delay ms
                    do! next ()
                | Some Reject ->
                    let! body = Async.StartAsTask(rejection room)
                    ctx.Response.StatusCode <- 422
                    ctx.Response.ContentType <- "application/json; charset=utf-8"
                    do! ctx.Response.WriteAsync body
                | Some DropAcknowledgement ->
                    // The command runs to its commit; its answer is thrown
                    // away and the connection is cut, as a lost network does.
                    let real = ctx.Response.Body
                    use discarded = new MemoryStream()
                    ctx.Response.Body <- discarded

                    try
                        do! next ()
                    finally
                        ctx.Response.Body <- real

                    ctx.Abort()
        }
