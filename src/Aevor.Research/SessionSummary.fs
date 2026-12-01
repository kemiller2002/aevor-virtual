namespace Aevor.Research

open System
open Aevor.Contracts
open Aevor.Table

type FlagLine =
    { Flag: FlagId
      Seat: SeatId
      Name: string
      Kind: FrictionKind
      /// The encounter's name and the exchange's position in it, if the flag
      /// was raised during one (AV-066).
      Encounter: string option
      Exchange: int option
      Rules: PackageRevision
      Explanation: string option }

type EncounterLine =
    { Encounter: EncounterId
      Name: string
      Exchanges: int
      Outcome: string option }

type CorrectionLine =
    { Event: EventId
      Explanation: string
      AlreadyDisclosed: bool }

type RulingLine =
    { Ruling: RulingId
      Event: EventId
      Text: string
      Corrections: CorrectionLine list }

type DebriefLine =
    { Seat: SeatId
      Name: string
      Text: string }

/// What a game master sees when the session ends: exchanges, outcomes, flags,
/// rulings and any debriefs (AV-067). Built only from events the viewer is
/// allowed to see.
type SessionSummary =
    { Room: RoomId
      Name: string
      Started: DateTimeOffset option
      Ended: DateTimeOffset option
      /// The pinned revision and any later transitions, in order.
      Rules: PackageRevision list
      Exchanges: int
      Encounters: EncounterLine list
      Flags: FlagLine list
      Rulings: RulingLine list
      Corrections: CorrectionLine list
      Debriefs: DebriefLine list }

[<RequireQualifiedAccess>]
module SessionSummary =
    let practiceRoom =
        { Code = "AEVOR.RESEARCH.PRACTICE_ROOM"
          Explanation = "A practice room is not recorded, so it has no session summary." }

    let private seatName (names: Map<SeatId, string>) (SeatId raw as seat) =
        names |> Map.tryFind seat |> Option.defaultValue raw

    /// The summary of `events` for `viewer`. Only a game master may ask, a
    /// practice room has none, and events outside the viewer's audience never
    /// contribute (AV-060). Pure: the same events give the same summary.
    let build (viewer: Viewer) (events: EventEnvelope list) : Result<SessionSummary, Refusal> =
        match events with
        | first :: _ when Practice.isPractice first.Room -> Error practiceRoom
        | _ when not (Role.isGameMaster viewer.Roles) ->
            Error
                { Code = RejectionCode.notAuthorized
                  Explanation = "Only a game master can see the session summary." }
        | _ ->
            let seen = events |> List.filter (fun e -> Audience.admits viewer e.Audience)

            let names =
                seen
                |> List.choose (fun e ->
                    match e.Event with
                    | SeatClaimed(seat, name) -> Some(seat, name)
                    | _ -> None)
                |> Map.ofList

            let encounterNames =
                seen
                |> List.choose (fun e ->
                    match e.Event with
                    | EncounterStarted(id, name) -> Some(id, name)
                    | _ -> None)
                |> Map.ofList

            // The position of each exchange within its encounter.
            let ordinals =
                seen
                |> List.fold
                    (fun (counts: Map<EncounterId, int>, found: Map<ExchangeId, int>) e ->
                        match e.Event with
                        | ExchangeAdvanced(encounter, exchange) ->
                            let n = (counts |> Map.tryFind encounter |> Option.defaultValue 0) + 1
                            counts.Add(encounter, n), found.Add(exchange, n)
                        | _ -> counts, found)
                    (Map.empty, Map.empty)

            let counts, exchangeOrdinal = ordinals

            let corrections =
                seen
                |> List.choose (fun e ->
                    match e.Event with
                    | EventCorrected(target, explanation, disclosed) ->
                        Some
                            { Event = target
                              Explanation = explanation
                              AlreadyDisclosed = disclosed }
                    | _ -> None)

            let outcomes =
                seen
                |> List.choose (fun e ->
                    match e.Event with
                    | EncounterEnded(id, outcome) -> Some(id, outcome)
                    | _ -> None)
                |> Map.ofList

            let explanations =
                seen
                |> List.choose (fun e ->
                    match e.Event with
                    | FlagExplained(id, _, text) -> Some(id, text)
                    | _ -> None)
                |> Map.ofList

            Ok
                { Room = (List.head events).Room
                  Name =
                    seen
                    |> List.tryPick (fun e ->
                        match e.Event with
                        | RoomCreated(name, _, _) -> Some name
                        | _ -> None)
                    |> Option.defaultValue ""
                  Started =
                    seen
                    |> List.tryPick (fun e -> if e.Event = SessionStarted then Some e.RecordedAt else None)
                  Ended =
                    seen
                    |> List.tryPick (fun e -> if e.Event = SessionEnded then Some e.RecordedAt else None)
                  Rules =
                    seen
                    |> List.choose (fun e ->
                        match e.Event with
                        | RoomCreated(_, rules, _) -> Some rules
                        | RulesTransitioned(_, after) -> Some after
                        | _ -> None)
                  Exchanges = counts |> Map.fold (fun total _ n -> total + n) 0
                  Encounters =
                    seen
                    |> List.choose (fun e ->
                        match e.Event with
                        | EncounterStarted(id, name) ->
                            Some
                                { Encounter = id
                                  Name = name
                                  Exchanges = counts |> Map.tryFind id |> Option.defaultValue 0
                                  Outcome = outcomes |> Map.tryFind id }
                        | _ -> None)
                  Flags =
                    seen
                    |> List.choose (fun e ->
                        match e.Event with
                        | FrictionFlagged(id, kind, seat, place, rules) ->
                            Some
                                { Flag = id
                                  Seat = seat
                                  Name = seatName names seat
                                  Kind = kind
                                  Encounter = place.Encounter |> Option.bind (fun x -> encounterNames |> Map.tryFind x)
                                  Exchange = place.Exchange |> Option.bind (fun x -> exchangeOrdinal |> Map.tryFind x)
                                  Rules = rules
                                  Explanation = explanations |> Map.tryFind id }
                        | _ -> None)
                  Rulings =
                    seen
                    |> List.choose (fun e ->
                        match e.Event with
                        | RulingRecorded(id, text) ->
                            Some
                                { Ruling = id
                                  Event = e.EventId
                                  Text = text
                                  Corrections = corrections |> List.filter (fun c -> c.Event = e.EventId) }
                        | _ -> None)
                  Corrections = corrections
                  Debriefs =
                    seen
                    |> List.choose (fun e ->
                        match e.Event with
                        | DebriefSubmitted(seat, text) ->
                            Some
                                { Seat = seat
                                  Name = seatName names seat
                                  Text = text }
                        | _ -> None) }
