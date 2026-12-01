namespace Aevor.Persistence

open System
open Npgsql
open Aevor.Contracts
open Aevor.Session

/// A fork's place in its family (DF-AEVOR-2026-0011): the parent room, the
/// boundary sequence it shares, and the experimental change.
type Lineage =
    { Room: RoomId
      Parent: RoomId
      Boundary: Sequence
      Rules: PackageRevision
      Change: string
      CreatedBy: SeatId
      CreatedAt: DateTimeOffset }

/// Forked rooms (AV-149, AV-150): a fork stores only its own events; its
/// history is the parent's up to the boundary, read through `store`, so the
/// shared part is stored and counted once.
[<RequireQualifiedAccess>]
module Lineage =
    let ofRoom (source: NpgsqlDataSource) (RoomId room) : Async<Lineage option> =
        async {
            let! rows =
                Database.single
                    source
                    (fun c ->
                        Database.command
                            c
                            None
                            "SELECT parent_room_id, parent_sequence, rules_package, rules_revision, change, created_by, created_at
                               FROM aevor.room_lineage WHERE room_id = @room"
                        |> Database.parameter "room" room)
                    (Database.query (fun r ->
                        { Room = RoomId room
                          Parent = RoomId(r.GetString 0)
                          Boundary = Sequence(r.GetInt64 1)
                          Rules =
                            { Package = PackageId(r.GetString 2)
                              Revision = r.GetInt32 3 }
                          Change = r.GetString 4
                          CreatedBy = SeatId(r.GetString 5)
                          CreatedAt = Database.timestamp r 6 }))

            return List.tryHead rows
        }

    /// The event store seen through lineage: a fork's history is its
    /// parent's events up to the boundary (relabelled to the fork, recursively
    /// for a fork of a fork) followed by its own. Appends are the fork's own.
    let store (source: NpgsqlDataSource) (inner: EventStore) : EventStore =
        let rec readAfter (room: RoomId) (after: Sequence) : Async<EventEnvelope list> =
            async {
                match! ofRoom source room with
                | None -> return! inner.ReadAfter room after
                | Some lineage ->
                    let! inherited =
                        if Sequence.value after >= Sequence.value lineage.Boundary then
                            async { return [] }
                        else
                            readAfter lineage.Parent after

                    let prefix =
                        inherited
                        |> List.filter (fun e -> Sequence.value e.Sequence <= Sequence.value lineage.Boundary)
                        |> List.map (fun e -> { e with Room = room })

                    let! own = inner.ReadAfter room after
                    return prefix @ own
            }

        { inner with ReadAfter = readAfter }

    /// Creates the fork: its room row continuing at the boundary, the lineage
    /// record, and a checkpoint of the state at the boundary, in one
    /// transaction.
    let create (source: NpgsqlDataSource) (lineage: Lineage) (name: string) (state: Aevor.Table.TableState) : Async<unit> =
        let (RoomId room) = lineage.Room
        let (RoomId parent) = lineage.Parent
        let (PackageId package) = lineage.Rules.Package
        let (SeatId creator) = lineage.CreatedBy

        async {
            use! connection = Database.beforeCommit (Database.open' source)
            use! tx = Database.beforeCommit (Database.awaitValue (connection.BeginTransactionAsync()))

            let statement sql (bind: NpgsqlCommand -> NpgsqlCommand) =
                Database.command connection (Some tx) sql |> bind |> Database.execute |> Async.Ignore |> Database.beforeCommit

            do!
                statement
                    "INSERT INTO aevor.room (room_id, name, rules_package, rules_revision, created_at, last_sequence)
                     VALUES (@room, @name, @package, @revision, @at, @boundary)"
                    (Database.parameter "room" room
                     >> Database.parameter "name" name
                     >> Database.parameter "package" package
                     >> Database.parameter "revision" lineage.Rules.Revision
                     >> Database.parameter "at" lineage.CreatedAt
                     >> Database.parameter "boundary" (Sequence.value lineage.Boundary))

            do!
                statement
                    "INSERT INTO aevor.room_lineage (room_id, parent_room_id, parent_sequence, rules_package, rules_revision, change, created_by, created_at)
                     VALUES (@room, @parent, @boundary, @package, @revision, @change, @creator, @at)"
                    (Database.parameter "room" room
                     >> Database.parameter "parent" parent
                     >> Database.parameter "boundary" (Sequence.value lineage.Boundary)
                     >> Database.parameter "package" package
                     >> Database.parameter "revision" lineage.Rules.Revision
                     >> Database.parameter "change" lineage.Change
                     >> Database.parameter "creator" creator
                     >> Database.parameter "at" lineage.CreatedAt)

            do!
                statement
                    "INSERT INTO aevor.room_checkpoint (room_id, sequence, schema_version, state, created_at)
                     VALUES (@room, @boundary, @version, @state, @at)"
                    (Database.parameter "room" room
                     >> Database.parameter "boundary" (Sequence.value lineage.Boundary)
                     >> Database.parameter "version" Checkpoints.StateVersion
                     >> Database.jsonb "state" (Codec.encode { state with Room = Some lineage.Room })
                     >> Database.parameter "at" lineage.CreatedAt)

            do! Database.commit tx
        }

/// The privileged purge path (AV-065, DF-AEVOR-2026-0012).
[<RequireQualifiedAccess>]
module Purge =
    /// What a purge of the room would remove, per table, plus dependent forks,
    /// and the fault-log rows carrying the room's operational correlation id
    /// (None: the host has no key, so none are linked to the room).
    let scope (source: NpgsqlDataSource) (correlate: RoomId -> string option) (RoomId room) : Async<Map<string, int64>> =
        async {
            let! rows =
                Database.single
                    source
                    (fun c ->
                        Database.command c None "SELECT aevor.room_scope(@room)::text, aevor.fault_log_scope(@corr)"
                        |> Database.parameter "room" room
                        |> Database.nullable "corr" (correlate (RoomId room)))
                    (Database.query (fun r -> r.GetString 0, r.GetInt64 1))

            let json, faults = List.head rows

            return
                match Codec.decode<Map<string, int64>> json with
                | Ok counts -> counts.Add("fault_log", faults)
                | Error problem -> raise (IO.InvalidDataException problem)
        }

    /// Runs the purge on a connection whose login is in aevor_purger. The room
    /// and its fault-log rows go in one statement, so both or neither.
    let run (purger: NpgsqlDataSource) (correlate: RoomId -> string option) (RoomId room) (SeatId requestedBy) : Async<Result<Map<string, int64>, string>> =
        async {
            try
                let! rows =
                    Database.single
                        purger
                        (fun c ->
                            Database.command c None "SELECT aevor.purge_room(@room, @by)::text, aevor.purge_fault_log(@corr)"
                            |> Database.parameter "room" room
                            |> Database.parameter "by" requestedBy
                            |> Database.nullable "corr" (correlate (RoomId room)))
                        (Database.query (fun r -> r.GetString 0, r.GetInt64 1))

                let json, faults = List.head rows
                return Codec.decode<Map<string, int64>> json |> Result.map (fun counts -> counts.Add("fault_log", faults))
            with
            | :? PostgresException as p when p.SqlState = "42501" -> return Error "This host is not authorized to purge rooms."
            | :? PostgresException as p when p.SqlState = "2BP01" -> return Error "Forks of this room still share its history; delete them first."
            | :? PostgresException as p when p.SqlState = "P0002" -> return Error "There is no such room."
        }
