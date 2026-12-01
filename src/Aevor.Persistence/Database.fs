namespace Aevor.Persistence

open System
open System.IO
open System.Threading.Tasks
open Npgsql

/// Npgsql plumbing and the translation of database failures into the two
/// exceptions the session's Aegis boundary classifies (DF-AEVOR-2026-0006):
/// an IOException means nothing was committed (AEVOR.PERSISTENCE.UNAVAILABLE);
/// a TimeoutException means a COMMIT was sent and its result never arrived
/// (AEVOR.PERSISTENCE.OUTCOME_UNKNOWN). Messages are fixed text: a driver
/// message can echo a parameter, and parameters hold gameplay content.
[<RequireQualifiedAccess>]
module Database =
    /// Async.AwaitTask reports a faulted task as an AggregateException; the
    /// driver's own exception is unwrapped so the classification below and
    /// the callers' SqlState checks see it.
    let private unwrapped (work: Async<'T>) : Async<'T> =
        async {
            try
                return! work
            with :? AggregateException as ae when ae.InnerExceptions.Count = 1 ->
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw ae.InnerExceptions[0]
                return Unchecked.defaultof<'T>
        }

    let await (task: Task<'T>) = unwrapped (Async.AwaitTask task)
    let awaitUnit (task: Task) = unwrapped (Async.AwaitTask task)
    let awaitValue (task: ValueTask<'T>) = unwrapped (Async.AwaitTask(task.AsTask()))

    /// A failure of the connection or the server's availability, as opposed
    /// to a defect (a bad statement, a violated constraint).
    let isOperational (ex: exn) =
        match ex with
        | :? PostgresException as p ->
            [ "08"; "40"; "53"; "57"; "58" ] |> List.exists (fun c -> p.SqlState.StartsWith c)
        | :? NpgsqlException
        | :? System.Net.Sockets.SocketException
        | :? IOException
        | :? TimeoutException -> true
        | _ -> false

    let private unavailable () =
        IOException "The event store is unavailable; nothing was committed."

    /// Work that commits nothing unless it completes.
    let beforeCommit (work: Async<'T>) : Async<'T> =
        async {
            try
                return! work
            with ex when isOperational ex ->
                return raise (unavailable ())
        }

    /// COMMIT. A server error reply means the transaction was rolled back; a
    /// lost connection or timeout leaves the outcome unknown.
    let commit (transaction: NpgsqlTransaction) : Async<unit> =
        async {
            try
                do! awaitUnit (transaction.CommitAsync())
            with
            | :? PostgresException -> return raise (unavailable ())
            | ex when isOperational ex ->
                return raise (TimeoutException "The commit was sent but its outcome is unknown.")
        }

    let command (connection: NpgsqlConnection) (transaction: NpgsqlTransaction option) (sql: string) =
        let cmd = new NpgsqlCommand(sql, connection)

        match transaction with
        | Some tx -> cmd.Transaction <- tx
        | None -> ()

        cmd

    let parameter (name: string) (value: obj) (cmd: NpgsqlCommand) =
        cmd.Parameters.AddWithValue(name, value) |> ignore
        cmd

    let jsonb (name: string) (json: string) (cmd: NpgsqlCommand) =
        cmd.Parameters.AddWithValue(name, NpgsqlTypes.NpgsqlDbType.Jsonb, json) |> ignore
        cmd

    let nullable (name: string) (value: 'T option) (cmd: NpgsqlCommand) =
        match value with
        | Some v ->
            match box v with
            | null -> cmd.Parameters.AddWithValue(name, DBNull.Value) |> ignore
            | value -> cmd.Parameters.AddWithValue(name, value) |> ignore
        | None -> cmd.Parameters.AddWithValue(name, DBNull.Value) |> ignore

        cmd

    let execute (cmd: NpgsqlCommand) =
        async {
            use cmd = cmd
            return! await (cmd.ExecuteNonQueryAsync())
        }

    /// Reads every row with `map`.
    let query (map: NpgsqlDataReader -> 'T) (cmd: NpgsqlCommand) : Async<'T list> =
        async {
            use cmd = cmd
            let! opened = await (cmd.ExecuteReaderAsync(System.Threading.CancellationToken.None))
            use reader = opened

            let rec loop acc =
                async {
                    match! await (reader.ReadAsync()) with
                    | true -> return! loop (map reader :: acc)
                    | false -> return List.rev acc
                }

            return! loop []
        }

    let open' (source: NpgsqlDataSource) = awaitValue (source.OpenConnectionAsync())

    /// One statement on its own connection, outside any explicit transaction.
    let single (source: NpgsqlDataSource) (build: NpgsqlConnection -> NpgsqlCommand) (run: NpgsqlCommand -> Async<'T>) =
        beforeCommit (
            async {
                use! connection = open' source
                return! run (build connection)
            }
        )

    let timestamp (reader: NpgsqlDataReader) (ordinal: int) =
        reader.GetFieldValue<DateTimeOffset> ordinal
