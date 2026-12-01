/// The declared fault-log schema (OWNER decision 18, DF-AEVOR-2026-0030): the
/// age and row limits, the room-correlation column and the grants, exercised in
/// SQL as the application and purger roles, before the host uses them.
module Aevor.Persistence.Tests.FaultLogSchemaTests

open Npgsql
open Xunit
open Aevor.Persistence.Tests

let private postgres (test: unit -> unit) =
    match Postgres.connection with
    | None -> Assert.False(Postgres.required, "AEVOR_REQUIRE_POSTGRES is set but AEVOR_TEST_DATABASE is not")
    | Some _ -> test ()

let private scalar (source: NpgsqlDataSource) (sql: string) =
    use connection = source.OpenConnection()
    use cmd = new NpgsqlCommand(sql, connection)
    cmd.ExecuteScalar()

let private insert (source: NpgsqlDataSource) (age: string) (n: int) (tag: string) (corr: string) =
    scalar source $"INSERT INTO aevor.fault_log (occurred_at, fault_type, error_code, correlation_id, room_correlation) SELECT now() - interval '{age}', 'T', 'AEVOR.X', '{tag}' || n, {corr} FROM generate_series(1, {n}) n"
    |> ignore

[<Fact>]
let ``a row goes at 14 days or beyond the newest 10000, whichever removes it first, and the application role can run the expiry`` () =
    postgres (fun () ->
        use db = new Postgres.Database()
        use app = NpgsqlDataSource.Create db.AppConnectionString
        let count (where: string) = scalar db.Source $"SELECT count(*) FROM aevor.fault_log WHERE {where}" :?> int64

        insert db.Source "15 days" 3 "old" "NULL"
        insert db.Source "13 days" 2 "recent" "NULL"
        Assert.Equal(0L, count "correlation_id LIKE 'old%'") // the insert trigger expired them
        Assert.Equal(2L, count "correlation_id LIKE 'recent%'")

        // Expiry on its own, as the hourly call does: stale rows with the trigger off.
        scalar db.Source "ALTER TABLE aevor.fault_log DISABLE TRIGGER fault_log_cap" |> ignore
        insert db.Source "20 days" 4 "stale" "NULL"
        scalar db.Source "ALTER TABLE aevor.fault_log ENABLE TRIGGER fault_log_cap" |> ignore
        Assert.Equal(4L, scalar app "SELECT aevor.fault_log_expire()" :?> int64)
        Assert.Equal(0L, count "correlation_id LIKE 'stale%'")

        // Both limits at once: 10000 fresh rows, two recent ones and one ancient row keep the newest 10000 fresh.
        scalar db.Source "ALTER TABLE aevor.fault_log DISABLE TRIGGER fault_log_cap" |> ignore
        insert db.Source "1 hour" 10000 "fresh" "NULL"
        insert db.Source "16 days" 1 "ancient" "NULL"
        scalar db.Source "ALTER TABLE aevor.fault_log ENABLE TRIGGER fault_log_cap" |> ignore
        scalar app "SELECT aevor.fault_log_expire()" |> ignore
        Assert.Equal(0L, count "correlation_id LIKE 'ancient%'")
        Assert.Equal(0L, count "correlation_id LIKE 'recent%'")
        Assert.Equal(10000L, count "true"))

[<Fact>]
let ``the correlation column takes only 32 hex characters, and purge_fault_log is the purger's alone`` () =
    postgres (fun () ->
        use db = new Postgres.Database()
        use app = NpgsqlDataSource.Create db.AppConnectionString
        let corr = "0123456789abcdef0123456789abcdef"
        let other = "fedcba9876543210fedcba9876543210"
        insert db.Source "1 hour" 3 "a" $"'{corr}'"
        insert db.Source "1 hour" 2 "b" $"'{other}'"

        let bad = Assert.Throws<PostgresException>(fun () -> insert db.Source "1 hour" 1 "x" "'not-hex'")
        Assert.Equal("23514", bad.SqlState)

        // The application may count a room's rows, not delete them.
        Assert.Equal(3L, scalar app $"SELECT aevor.fault_log_scope('{corr}')" :?> int64)
        let denied = Assert.Throws<PostgresException>(fun () -> scalar app $"SELECT aevor.purge_fault_log('{corr}')" |> ignore)
        Assert.Equal("42501", denied.SqlState)

        // The purger removes exactly that room's rows.
        Assert.Equal(3L, scalar db.Purger $"SELECT aevor.purge_fault_log('{corr}')" :?> int64)
        Assert.Equal(2L, scalar db.Source $"SELECT count(*) FROM aevor.fault_log WHERE room_correlation = '{other}'" :?> int64)
        Assert.Equal(0L, scalar db.Source $"SELECT count(*) FROM aevor.fault_log WHERE room_correlation = '{corr}'" :?> int64))
