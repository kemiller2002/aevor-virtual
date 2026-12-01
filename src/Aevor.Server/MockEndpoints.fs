namespace Aevor.Server

open System
open System.Text.Json
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Aevor.Contracts
open Aevor.Table
open Aevor.Session

/// What the mock layer shows a spec about a room: the authoritative truth the
/// seats must never be delivered beyond their own part of it.
type MockHand = { Seat: string; Cards: string list }

type MockPile = { Pile: string; Top: string list }

type MockOffer =
    { Id: string
      Recipient: string
      Open: bool
      Cards: string list }

type MockTruth =
    { Scenario: string
      Room: string
      Sequence: int64
      Hands: MockHand list
      Piles: MockPile list
      Offers: MockOffer list
      Windows: string list
      EncounterCard: string option }

type MockScenarioInfo =
    { Key: string
      Title: string
      Description: string
      Viewport: string option
      Room: string
      Seats: string list
      Address: string }

/// The mock-only HTTP surface (DF-AEVOR-2026-0021). Registered only when
/// `Aevor:Mock` is on; on any other host none of it exists, so every address
/// below answers 404 there.
module MockEndpoints =
    let private scenarioKeyOf (RoomId id) = if id.StartsWith "mock-" then id.Substring 5 else id

    let private cardId (CardCopyId c) = c

    let truth (scenario: string) (room: RoomId) (state: TableState) : MockTruth =
        let (SeatId _) = SeatId ""
        let hands =
            state.Seats
            |> Map.toList
            |> List.map (fun (seat, _) ->
                let (SeatId name) = seat

                { Seat = name
                  Cards =
                    state.Cards
                    |> Map.toList
                    |> List.choose (fun (id, (_, zone)) -> if zone = InHand seat then Some(cardId id) else None)
                    |> List.sort })

        let (RoomId roomName) = room

        { Scenario = scenario
          Room = roomName
          Sequence = Sequence.value state.Sequence
          Hands = hands
          Piles =
            state.PileOrder
            |> Map.toList
            |> List.map (fun (PileId pile, order) -> { Pile = pile; Top = order |> List.truncate 12 |> List.map cardId })
          Offers =
            state.Offers
            |> Map.toList
            |> List.map (fun (OfferId id, offer) ->
                let (SeatId recipient) = offer.Recipient

                { Id = id
                  Recipient = recipient
                  Open = offer.Open
                  Cards = offer.Offered |> List.map cardId })
          Windows =
            state.ReactionWindows
            |> Map.toList
            |> List.map (fun (ReactionWindowId id, w) -> $"{id}:{w.Status}:{w.Intentions.Length}")
          EncounterCard =
            state.ActiveEncounter
            |> Option.bind (fun id -> state.Encounters.TryFind id)
            |> Option.bind _.Card
            |> Option.map (fun c -> cardId c.Id) }

    /// The refusal a rejected command is answered with: the contract's own
    /// outcome, at the room's current sequence, with nothing committed.
    let rejection (table: MockTable) (room: string) : Async<string> =
        async {
            let! state = table.Truth(RoomId room)

            return
                Codec.encode (
                    Rejected
                        { Code = "AEVOR.MOCK.REJECTED"
                          Explanation = "Mock table: the table refused this command, on purpose, to show a refusal."
                          Current = state.Sequence }
                )
        }

    let private json (ctx: HttpContext) (status: int) (body: 'T) = Http.respond ctx status body

    let private refuse (ctx: HttpContext) (message: string) = Http.problem ctx 404 "AEVOR.MOCK.UNKNOWN" message

    let private info (room: MockRoom) : MockScenarioInfo =
        let (RoomId id) = room.Room

        { Key = room.Scenario.Key
          Title = room.Scenario.Title
          Description = room.Scenario.Description
          Viewport = room.Scenario.Viewport
          Room = id
          Seats = room.Seats |> List.map _.Key
          Address = $"/?mock={room.Scenario.Key}&seat=gm" }

    /// The page a mock address opens: it keeps this scenario's seat on the
    /// device exactly as a join does (`aevor.seat.<room>`), discards any
    /// older copy of the room, and goes to the table. The client is not
    /// involved: it finds an ordinary, resumable seat.
    let private launcher (room: MockRoom) (seat: MockSeat) =
        let (RoomId id) = room.Room
        let quote (text: string) = JsonSerializer.Serialize text

        $"""<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Opening the mock table</title></head>
<body><p>Opening the mock table.</p>
<script>
const room = {quote id};
try {{
  for (const key of Object.keys(localStorage)) if (key.includes(room)) localStorage.removeItem(key);
  localStorage.setItem("aevor.seat." + room, {quote $"{(let (SeatId s) = seat.Seat in s)}|{seat.Credential}"});
}} catch (error) {{ document.body.textContent = "This browser would not keep the mock seat: " + error; }}
location.replace("src/kernel/index.html#/room/" + encodeURIComponent(room));
</script></body></html>"""

    /// `/?mock=<scenario>&seat=<gm|p1|p2>`: open a mock table directly.
    let launch (table: MockTable) (ctx: HttpContext) : Task<bool> =
        task {
            let scenario = string ctx.Request.Query["mock"]

            if ctx.Request.Path.Value <> "/" || scenario = "" then
                return false
            else
                let reset = string ctx.Request.Query["reset"] = "1"
                let! opened = Async.StartAsTask(if reset then table.Reset scenario else table.Open scenario)

                match opened with
                | Error why ->
                    ctx.Response.StatusCode <- 404
                    do! ctx.Response.WriteAsync why
                | Ok room ->
                    let wanted = match string ctx.Request.Query["seat"] with | "" -> "gm" | s -> s

                    match room.Seats |> List.tryFind (fun s -> s.Key = wanted) with
                    | None ->
                        ctx.Response.StatusCode <- 404
                        do! ctx.Response.WriteAsync $"A mock seat is gm, p1 or p2, not {wanted}."
                    | Some seat ->
                        ctx.Response.ContentType <- "text/html; charset=utf-8"
                        ctx.Response.Headers["Cache-Control"] <- "no-store"
                        do! ctx.Response.WriteAsync(launcher room seat)

                return true
        }

    let private planOf (body: JsonElement) : Result<FaultPlan, string> =
        let one (item: JsonElement) =
            let text (name: string) =
                match item.TryGetProperty name with
                | true, v when v.ValueKind = JsonValueKind.String -> v.GetString()
                | _ -> ""

            let ms =
                match item.TryGetProperty "Milliseconds" with
                | true, v when v.ValueKind = JsonValueKind.Number -> v.GetInt32()
                | _ -> 1000

            match text "Target", text "Fault" with
            | ("commands" | "events" as t), ("delay" | "reject" | "drop-acknowledgement" as f) ->
                let target = if t = "commands" then Commands else Events

                match f with
                | "delay" -> Ok(target, Delay(max 0 (min ms 30000)))
                | "reject" -> Ok(target, Reject)
                | _ -> Ok(target, DropAcknowledgement)
            | _ -> Error "Each fault names a Target (commands or events) and a Fault (delay, reject, drop-acknowledgement)."

        match body.TryGetProperty "Plan" with
        | true, plan when plan.ValueKind = JsonValueKind.Array ->
            plan.EnumerateArray() |> Seq.map one |> Seq.toList |> List.fold (fun acc r -> match acc, r with | Ok xs, Ok x -> Ok(xs @ [ x ]) | Error e, _ | _, Error e -> Error e) (Ok [])
        | _ -> Error "A Plan array is required."

    let map (table: MockTable) (app: WebApplication) =
        app.MapGet(
            "/api/mock/scenarios",
            RequestDelegate(fun ctx ->
                task {
                    let! rooms =
                        MockScenarios.all
                        |> List.map (fun s -> async { let! r = table.Open s.Key in return r |> Result.map info })
                        |> Async.Sequential
                        |> Async.StartAsTask

                    do! json ctx 200 (rooms |> Array.choose Result.toOption |> List.ofArray)
                })
        )
        |> ignore

        app.MapGet(
            "/api/mock/scenarios/{key}/state",
            RequestDelegate(fun ctx ->
                task {
                    let key = Http.route ctx "key"

                    match! Async.StartAsTask(table.Open key) with
                    | Error why -> do! refuse ctx why
                    | Ok room ->
                        let! state = Async.StartAsTask(table.Truth room.Room)
                        do! json ctx 200 (truth key room.Room state)
                })
        )
        |> ignore

        app.MapPost(
            "/api/mock/scenarios/{key}/reset",
            RequestDelegate(fun ctx ->
                task {
                    match! Async.StartAsTask(table.Reset(Http.route ctx "key")) with
                    | Error why -> do! refuse ctx why
                    | Ok room ->
                        let! state = Async.StartAsTask(table.Truth room.Room)
                        do! json ctx 200 (truth room.Scenario.Key room.Room state)
                })
        )
        |> ignore

        app.MapGet(
            "/api/mock/faults",
            RequestDelegate(fun ctx ->
                json
                    ctx
                    200
                    {| Waiting = MockFaults.waiting () |> Map.toList |> List.map (fun (room, plan) -> room, plan.Length)
                       Applied = MockFaults.history () |})
        )
        |> ignore

        app.MapPost(
            "/api/mock/faults",
            RequestDelegate(fun ctx ->
                task {
                    use reader = new IO.StreamReader(ctx.Request.Body)
                    let! text = reader.ReadToEndAsync()

                    try
                        use doc = JsonDocument.Parse text
                        let room = match doc.RootElement.TryGetProperty "Room" with | true, r -> string (r.GetString()) | _ -> ""

                        match planOf doc.RootElement with
                        | Ok plan when room <> "" ->
                            MockFaults.arm room plan
                            ctx.Response.StatusCode <- 204
                        | Ok _ -> do! Http.invalid ctx "A Room is required."
                        | Error why -> do! Http.invalid ctx why
                    with :? JsonException -> do! Http.invalid ctx "The body is not JSON."
                })
        )
        |> ignore

        app.MapDelete(
            "/api/mock/faults",
            RequestDelegate(fun ctx ->
                MockFaults.clear ()
                ctx.Response.StatusCode <- 204
                Task.CompletedTask)
        )
        |> ignore
