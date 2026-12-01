namespace Aevor.Persistence

open Npgsql
open Aevor.Contracts
open Aevor.Table
open Aevor.Session

/// Checkpoints in aevor.room_checkpoint (AV-121). A row of another state
/// version, or one that no longer decodes, is skipped: the session then
/// replays the log, which is always authoritative.
[<RequireQualifiedAccess>]
module PostgresCheckpoints =
    let create (source: NpgsqlDataSource) (now: unit -> System.DateTimeOffset) : CheckpointStore =
        { Latest =
            fun (RoomId room) ->
                async {
                    let! rows =
                        Database.single
                            source
                            (fun c ->
                                Database.command
                                    c
                                    None
                                    "SELECT sequence, state::text FROM aevor.room_checkpoint
                                      WHERE room_id = @room AND schema_version = @version
                                      ORDER BY sequence DESC LIMIT 1"
                                |> Database.parameter "room" room
                                |> Database.parameter "version" Checkpoints.StateVersion)
                            (Database.query (fun r -> r.GetInt64 0, r.GetString 1))

                    return
                        rows
                        |> List.tryHead
                        |> Option.bind (fun (sequence, json) ->
                            Codec.decode<TableState> json
                            |> Result.toOption
                            |> Option.filter (fun state -> state.Sequence = Sequence sequence)
                            |> Option.map (fun state -> Sequence sequence, state))
                }
          Save =
            fun (RoomId room) sequence state ->
                Database.single
                    source
                    (fun c ->
                        Database.command
                            c
                            None
                            "INSERT INTO aevor.room_checkpoint (room_id, sequence, schema_version, state, created_at)
                             VALUES (@room, @sequence, @version, @state, @at) ON CONFLICT DO NOTHING"
                        |> Database.parameter "room" room
                        |> Database.parameter "sequence" (Sequence.value sequence)
                        |> Database.parameter "version" Checkpoints.StateVersion
                        |> Database.jsonb "state" (Codec.encode state)
                        |> Database.parameter "at" (now ()))
                    Database.execute
                |> Async.Ignore }
