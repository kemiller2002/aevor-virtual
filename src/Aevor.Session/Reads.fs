namespace Aevor.Session

open System
open Aevor.Contracts
open Aevor.Table

/// Why a read is refused. A removed seat, or a credential for a seat the room
/// does not have, reads nothing (AV-004, AV-060).
type ReadRefusal =
    | NotSeated
    | UnknownCommand

/// A room's public status for its participants and the GM's resumable list
/// (AV-120, AV-122). It carries no hidden state.
type RoomStatus =
    { Room: RoomId
      Name: string
      State: RoomState
      Rules: PackageRevision option
      Sequence: Sequence
      LastSaved: DateTimeOffset option }

/// Every authorized read path (AV-060, AV-061, DF-AEVOR-2026-0004): live
/// catch-up, reconnect snapshot, history and command outcomes. Each resolves
/// the viewer from authoritative state and filters through
/// `Projection.project` only; nothing else decides what a seat may see.
[<RequireQualifiedAccess>]
module Reads =
    /// The version of `Snapshot<ProjectedEvent list>` documents.
    [<Literal>]
    let SnapshotVersion = 1

    let viewerOf = Pipeline.viewerOf

    let private withViewer checkpoints (store: EventStore) (access: SeatAccess) =
        async {
            let! state = Checkpoints.load checkpoints store access.Room

            return
                match viewerOf state access.Seat with
                | Some viewer -> Ok(state, viewer)
                | None -> Error NotSeated
        }

    /// Catch-up after a cursor (AV-045, AV-048, AV-076). A cursor ahead of
    /// the room (a device that saw events a restore no longer has) asks for a
    /// fresh snapshot instead of replaying (AV-127).
    let catchUp checkpoints (store: EventStore) (access: SeatAccess) (after: Sequence) (limit: int) =
        async {
            match! withViewer checkpoints store access with
            | Error refusal -> return Error refusal
            | Ok(state, viewer) ->
                let cursor = { Room = access.Room; After = after }

                if Sequence.value after > Sequence.value state.Sequence then
                    return
                        Ok
                            { Events = []
                              Next = cursor
                              SnapshotRequired = true }
                else
                    let! events = store.ReadAfter access.Room after
                    return Ok(Projection.catchUp viewer cursor (min (max limit 1) 1000) events)
        }

    /// The seat's whole projected history and the cursor it is consistent
    /// with: the reconnect snapshot and the offline record (AV-124, AV-127).
    let snapshot checkpoints (store: EventStore) (access: SeatAccess) =
        async {
            match! withViewer checkpoints store access with
            | Error refusal -> return Error refusal
            | Ok(_, viewer) ->
                let! events = store.ReadAfter access.Room Sequence.zero

                let last =
                    events |> List.tryLast |> Option.map _.Sequence |> Option.defaultValue Sequence.zero

                return
                    Ok
                        { SchemaVersion = SnapshotVersion
                          Cursor = { Room = access.Room; After = last }
                          View = events |> List.map (Projection.project viewer) }
        }

    /// Audience-specific replay (AV-051): the seat's projection of the room
    /// as it stood at a sequence. Replay folds the stored outcomes (faces,
    /// draws, rulings), so it never samples again and does not depend on the
    /// rules release that is current now.
    let replay checkpoints (store: EventStore) (access: SeatAccess) (upTo: Sequence) =
        async {
            match! snapshot checkpoints store access with
            | Error refusal -> return Error refusal
            | Ok full ->
                let view =
                    full.View |> List.filter (fun e -> Sequence.value e.Sequence <= Sequence.value upTo)

                let last =
                    view |> List.tryLast |> Option.map _.Sequence |> Option.defaultValue Sequence.zero

                return
                    Ok
                        { full with
                            Cursor = { full.Cursor with After = last }
                            View = view }
        }

    /// The outcome of the seat's own command (AV-046): another seat's command
    /// id reads as unknown.
    let outcome (store: EventStore) (access: SeatAccess) (id: CommandId) =
        async {
            match! store.ReceiptOf id with
            | Some receipt when receipt.Room = access.Room && receipt.Issuer = access.Seat -> return Ok receipt.Outcome
            | _ -> return Error UnknownCommand
        }

    let status checkpoints (store: EventStore) (access: SeatAccess) =
        async {
            match! withViewer checkpoints store access with
            | Error refusal -> return Error refusal
            | Ok(state, _) ->
                let! last =
                    if Sequence.value state.Sequence > 0L then
                        store.ReadAfter access.Room (Sequence(Sequence.value state.Sequence - 1L))
                    else
                        async { return [] }

                return
                    Ok
                        { Room = access.Room
                          Name = state.Name
                          State = state.State
                          Rules = state.Rules
                          Sequence = state.Sequence
                          LastSaved = last |> List.tryLast |> Option.map _.RecordedAt }
        }
