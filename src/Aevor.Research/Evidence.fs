namespace Aevor.Research

open Aevor.Contracts

/// How many things research evidence holds across rooms. Practice rooms are
/// skipped by id, so trying the practice table changes no count (AV-138).
type EvidenceCounts =
    { Rooms: int
      Flags: int
      Debriefs: int }

[<RequireQualifiedAccess>]
module Evidence =
    /// Whether a room's events count as research evidence at all.
    let counted (room: RoomId) = not (Practice.isPractice room)

    let private flagsAndDebriefs (events: EventEnvelope list) =
        events
        |> List.fold
            (fun (f, d) e ->
                match e.Event with
                | FrictionFlagged _ -> f + 1, d
                | DebriefSubmitted _ -> f, d + 1
                | _ -> f, d)
            (0, 0)

    let countsOf (rooms: (RoomId * EventEnvelope list) list) : EvidenceCounts =
        rooms
        |> List.filter (fst >> counted)
        |> List.fold
            (fun c (_, events) ->
                let f, d = flagsAndDebriefs events

                { Rooms = c.Rooms + 1
                  Flags = c.Flags + f
                  Debriefs = c.Debriefs + d })
            { Rooms = 0; Flags = 0; Debriefs = 0 }
