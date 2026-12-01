namespace Aevor.Persistence

open System
open System.Threading
open Npgsql
open Aevor.Session

/// The fault log's writer over PostgreSQL (OWNER-2026-12-01-01): one INSERT
/// into aevor.fault_log, which the migration bounds to its newest rows. It
/// is the only thing the application role may do to that table.
[<RequireQualifiedAccess>]
module PostgresFaultLog =
    /// A write that has not finished by then is abandoned: a fault must never
    /// hold a request.
    let private budget = TimeSpan.FromSeconds 3.0

    let private add (command: NpgsqlCommand) (name: string) (value: obj) =
        command.Parameters.AddWithValue(name, value) |> ignore

    let private addOptional (command: NpgsqlCommand) (name: string) (value: string option) =
        match value with
        | Some text -> add command name text
        | None -> add command name DBNull.Value

    let private insert (source: NpgsqlDataSource) (record: FaultRecord) (token: CancellationToken) =
        task {
            use! connection = source.OpenConnectionAsync token

            use command =
                new NpgsqlCommand(
                    "INSERT INTO aevor.fault_log (occurred_at, fault_type, error_code, route, http_status, correlation_id, room_correlation)
                     VALUES (@at, @type, @code, @route, @status, @correlation, @room_correlation)",
                    connection
                )

            command.Parameters.AddWithValue("at", NpgsqlTypes.NpgsqlDbType.TimestampTz, record.OccurredAt.UtcDateTime)
            |> ignore

            add command "type" record.FaultType
            add command "code" record.ErrorCode
            addOptional command "route" record.Route

            match record.Status with
            | Some status -> add command "status" status
            | None -> add command "status" DBNull.Value

            add command "correlation" record.CorrelationId
            addOptional command "room_correlation" record.RoomCorrelation
            let! _ = command.ExecuteNonQueryAsync token
            return ()
        }

    /// Applies the age and row limits now (aevor.fault_log_expire): the host
    /// calls it hourly, since the insert trigger only runs when a fault arrives.
    /// Returns the rows removed; a failure is swallowed (the next insert or hour retries).
    let expire (source: NpgsqlDataSource) : Async<int64> =
        async {
            try
                use cancel = new CancellationTokenSource(budget)

                let! removed =
                    task {
                        use! connection = source.OpenConnectionAsync cancel.Token
                        use command = new NpgsqlCommand("SELECT aevor.fault_log_expire()", connection)
                        let! value = command.ExecuteScalarAsync cancel.Token
                        return Convert.ToInt64 value
                    }
                    |> Async.AwaitTask

                return removed
            with _ ->
                return 0L
        }

    /// The writer. A failure of any kind is swallowed and reported to
    /// `onFailure` (the host counts it); the request that caused the fault
    /// never sees it.
    let writer (source: NpgsqlDataSource) (onFailure: unit -> unit) : FaultWriter =
        fun record ->
            async {
                try
                    use cancel = new CancellationTokenSource(budget)
                    do! insert source record cancel.Token |> Async.AwaitTask
                with _ ->
                    try
                        onFailure ()
                    with _ ->
                        ()
            }
