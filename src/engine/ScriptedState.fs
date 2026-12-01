namespace Aevor.Engine

open System
open Aevor.Contracts

/// The rehearsal table: a scripted stand-in for the shared session server,
/// speaking the `Aevor.Contracts` command, outcome and projection types, so the
/// client is built against the real wire shapes before Package B's server
/// lands. It is a transport double, not a rules engine (the rules live in
/// Aevor.Rules and Aevor.Table): it decides just enough to give the client
/// accepted, rejected, pending and recovered outcomes. Replacing it with an
/// Http transport changes `Submit` and `CatchUp` only.
type Scripted =
    { Room: RoomId
      Log: EventEnvelope list
      Rolls: int
      Copies: int
      Seats: int
      RefuseNext: bool
      /// The browser's clock when the latest command was sent: the scripted
      /// table's stand-in for server time, for turn deadlines only.
      Clock: DateTimeOffset }

module ScriptedState =
    let internal pile (SeatId seat) = PileId $"deck-{seat}"
    let internal epoch = DateTimeOffset(2026, 10, 1, 18, 0, 0, TimeSpan.Zero)

    let internal sequenceOf (log: EventEnvelope list) =
        log |> List.tryLast |> Option.map (fun e -> Sequence.value e.Sequence) |> Option.defaultValue 0L

    let internal append (s: Scripted) (command: CommandId) (issuer: SeatId) (events: (Audience * RoomEvent) list) =
        let start = sequenceOf s.Log

        let added =
            events
            |> List.mapi (fun i (audience, event) ->
                let n = start + int64 i + 1L

                { Room = s.Room
                  Sequence = Sequence n
                  EventId = EventId(Guid(int n, 0s, 0s, Array.zeroCreate 8))
                  CausedBy = command
                  Issuer = issuer
                  RecordedAt = epoch.AddMinutes(float n)
                  Audience = audience
                  Event = event })

        { s with Log = s.Log @ added }, added

    let internal events (s: Scripted) = s.Log |> List.map _.Event

    let internal rolesOf (s: Scripted) (seat: SeatId) =
        let granted =
            events s |> List.fold (fun roles e -> match e with | RoleGranted(x, r) when x = seat -> Set.add r roles | _ -> roles) Set.empty

        if granted.IsEmpty then Set.singleton Player else granted

    let internal seatPresent (s: Scripted) (seat: SeatId) =
        events s |> List.exists (function | SeatClaimed(x, _) -> x = seat | _ -> false)

    let internal roomState (s: Scripted) =
        events s
        |> List.fold
            (fun state e ->
                match e with
                | SessionStarted
                | SessionResumed -> Active
                | SessionPaused _ -> Paused
                | SessionEnded -> Ended
                | _ -> state)
            Open

    let internal admissionOpen (s: Scripted) =
        events s |> List.fold (fun open' e -> match e with | AdmissionClosed -> false | AdmissionReopened -> true | _ -> open') true

    let internal handOf (s: Scripted) (seat: SeatId) =
        events s
        |> List.fold
            (fun hand e ->
                match e with
                | CardMoved(copy, _, InHand x) when x = seat -> hand @ [ copy ]
                | CardMoved(copy, InHand x, _) when x = seat -> hand |> List.filter (fun c -> c.Id <> copy.Id)
                | _ -> hand)
            []

    let internal drawn (s: Scripted) (seat: SeatId) =
        events s |> List.filter (function | CardMoved(_, InPile p, InHand x) -> x = seat && p = pile seat | _ -> false) |> List.length

    let internal balance (s: Scripted) (entity: EntityId) (resource: string) =
        // A group's pool starts at the package's starting value, as on the host.
        let start = if events s |> List.exists (function | GroupFormed(g, _, _, pooled) -> g = entity && List.contains resource pooled | _ -> false) then 3 else 0
        events s
        |> List.fold (fun v e -> match e with | ResourceAdjusted(x, r, _, after) when x = entity && r = resource -> after | _ -> v) start

    let internal refusal (s: Scripted) code text =
        Rejected { Code = code; Explanation = text; Current = Sequence(sequenceOf s.Log) }

    let internal accepted (command: CommandId) (added: EventEnvelope list) =
        Accepted
            { CommandId = command
              First = (List.head added).Sequence
              Last = (List.last added).Sequence }

    let internal publicLog (s: Scripted) (command: CommandId) =
        match s.Log |> List.filter (fun e -> e.CausedBy = command) with
        | [] -> None
        | found -> Some(accepted command found)
