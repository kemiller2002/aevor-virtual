namespace Aevor.Research

open Aevor.Contracts

/// The isolated practice room (AV-138). A practice room is an ordinary room
/// under a reserved id prefix, held in its own event list: it is never written
/// to a live room's store, and research evidence skips it by id. Resetting
/// returns the room to the state it started in, so a player can try again.
[<RequireQualifiedAccess>]
module Practice =
    let prefix = "practice-"

    /// The id of the practice room with this token.
    let roomOf (token: string) = RoomId(prefix + token)

    let isPractice (RoomId id) = id.StartsWith(prefix, System.StringComparison.Ordinal)

    /// A practice room: the events it began with, and where it is now.
    type Table =
        { Start: EventEnvelope list
          Events: EventEnvelope list }

    /// Begins a practice room from the events that created and started it.
    /// Refuses events of any other room, so a live room cannot be adopted
    /// as practice.
    let begin' (start: EventEnvelope list) : Result<Table, string> =
        if start |> List.forall (fun e -> isPractice e.Room) then
            Ok { Start = start; Events = start }
        else
            Error "A practice room holds only practice-room events."

    /// Adds events decided in the practice room; any other room's events are
    /// refused, so practice never reaches a live table.
    let record (events: EventEnvelope list) (table: Table) : Result<Table, string> =
        if events |> List.forall (fun e -> isPractice e.Room) then
            Ok { table with Events = table.Events @ events }
        else
            Error "That event belongs to a live room, not to practice."

    /// Back to the start: everything done since is forgotten (AV-138).
    let reset (table: Table) : Table = { table with Events = table.Start }
