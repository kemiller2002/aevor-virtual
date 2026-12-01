namespace Aevor.Persistence

open System.Text.Json.Nodes
open Npgsql
open Aevor.Contracts

/// Room backup and restore (AV-079). A backup is every row of one room in
/// every durable table, exported by PostgreSQL itself as JSON so that restore
/// reproduces the rows exactly (payloads, sequences, receipts, credential
/// hashes). Restoring into a database where the room does not exist yields a
/// room whose participants return with their existing credentials (AV-122).
/// Whole-database backup is PostgreSQL's own (`pg_dump`); this is the
/// per-room unit the restore test resumes.
[<RequireQualifiedAccess>]
module Backup =
    [<Literal>]
    let Format = "aevor-room-backup"

    [<Literal>]
    let Version = 1

    /// Parents before children, so foreign keys hold during restore.
    let tables =
        [ "room"; "room_event"; "command_receipt"; "room_checkpoint"; "seat_credential"; "room_invite"; "seat_recovery" ]

    /// The rows of one room in the given tables, as `{table: [row, ...]}`,
    /// read in one repeatable-read snapshot.
    let rowsOf (source: NpgsqlDataSource) (RoomId room) (wanted: string list) : Async<JsonObject> =
        Database.beforeCommit (
            async {
                use! connection = Database.open' source
                use! tx = Database.awaitValue (connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead))
                let rows = JsonObject()

                for table in wanted do
                    let! json =
                        Database.command
                            connection
                            (Some tx)
                            $"SELECT coalesce(json_agg(t), '[]'::json)::text FROM aevor.{table} t WHERE room_id = @room"
                        |> Database.parameter "room" room
                        |> Database.query (fun r -> r.GetString 0)

                    rows[table] <- JsonNode.Parse(List.head json)

                return rows
            }
        )

    let export (source: NpgsqlDataSource) (RoomId room) : Async<string> =
        Database.beforeCommit (
            async {
                use! connection = Database.open' source
                use! tx = Database.awaitValue (connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead))
                let document = JsonObject()
                document["format"] <- JsonValue.Create Format
                document["version"] <- JsonValue.Create Version
                document["room"] <- JsonValue.Create room
                let rows = JsonObject()

                for table in tables do
                    let! json =
                        Database.command
                            connection
                            (Some tx)
                            $"SELECT coalesce(json_agg(t), '[]'::json)::text FROM aevor.{table} t WHERE room_id = @room"
                        |> Database.parameter "room" room
                        |> Database.query (fun r -> r.GetString 0)

                    rows[table] <- JsonNode.Parse(List.head json)

                document["tables"] <- rows
                return document.ToJsonString()
            }
        )

    let private parse (backup: string) =
        match (try JsonNode.Parse backup with :? System.Text.Json.JsonException -> null) with
        | :? JsonObject as document when
            (document["format"] |> Option.ofObj |> Option.map string) = Some Format
            && (document["version"] |> Option.ofObj |> Option.map string) = Some(string Version)
            ->
            match document["room"], document["tables"] with
            | null, _
            | _, null -> Error "The backup names no room or tables."
            | room, (:? JsonObject as rows) -> Ok(string room, rows)
            | _ -> Error "The backup's tables are not an object."
        | _ -> Error "This is not an Aevor room backup of a supported version."

    /// Inserts a room's rows, in foreign-key order, into a database that does
    /// not have that room.
    let insert (source: NpgsqlDataSource) (room: string) (rows: JsonObject) : Async<Result<RoomId, string>> =
            async {
                use! connection = Database.beforeCommit (Database.open' source)
                use! tx = Database.beforeCommit (Database.awaitValue (connection.BeginTransactionAsync()))

                let! existing =
                    Database.beforeCommit (
                        Database.command connection (Some tx) "SELECT 1 FROM aevor.room WHERE room_id = @room"
                        |> Database.parameter "room" room
                        |> Database.query ignore
                    )

                if not existing.IsEmpty then
                    return Error "That room already exists here; restore into a database without it."
                else
                    let! inserted =
                      Async.Catch(
                       async {
                        for table in tables do
                          let json =
                              match rows[table] with
                              | null -> "[]"
                              | node -> node.ToJsonString()

                          do!
                              Database.beforeCommit (
                                  Database.command
                                      connection
                                      (Some tx)
                                      $"INSERT INTO aevor.{table} SELECT * FROM json_populate_recordset(NULL::aevor.{table}, @rows::json)"
                                  |> Database.parameter "rows" json
                                  |> Database.execute
                                  |> Async.Ignore
                              )
                       })

                    match inserted with
                    | Choice2Of2(:? PostgresException as p) when p.SqlState = "23505" ->
                        return Error "Events or commands of this record already exist in this database."
                    | Choice2Of2 ex -> return raise ex
                    | Choice1Of2() ->
                        do! Database.commit tx
                        return Ok(RoomId room)
            }

    /// Restores a room into a database that does not have it.
    let restore (source: NpgsqlDataSource) (backup: string) : Async<Result<RoomId, string>> =
        match parse backup with
        | Error problem -> async { return Error problem }
        | Ok(room, rows) -> insert source room rows
