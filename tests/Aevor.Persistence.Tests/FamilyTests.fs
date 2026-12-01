/// Forked rooms and deletion (AV-065, AV-149, AV-150; DF-AEVOR-2026-0011,
/// DF-AEVOR-2026-0012). PostgreSQL only: both live in the durable schema.
module Aevor.Persistence.Tests.FamilyTests

open System.Net.Http
open Xunit
open Npgsql
open Aevor.Contracts
open Aevor.Session
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private run a = Async.RunSynchronously a

let private postgres (test: unit -> unit) =
    match Postgres.connection with
    | None -> Assert.False(Postgres.required, "AEVOR_REQUIRE_POSTGRES is set but AEVOR_TEST_DATABASE is not")
    | Some _ -> test ()

let private forkAt (gm: Device) (at: Sequence) =
    gm.Send(HttpMethod.Post, gm.RoomPath "/forks", Codec.encode ({ At = at; Change = "Try the encounter with one fewer card"; Rules = None }: Wire.Fork))

let private state (s: Stores) room = Checkpoints.load Checkpoints.none s.Events room |> run

[<Fact>]
let ``a fork resumes the parent's exact state at its boundary, with its own access and history (AV-149, AV-150)`` () =
    postgres (fun () ->
        use s = stores Postgres
        use server = new Server(s)
        let gm, players, created = table server [ "Ada" ]
        let ada = players[0]
        ada.Command TestRules.personalDraw |> accepted |> ignore
        let boundary = (gm.Command(roll GameMasters) |> accepted).Last
        Assert.Equal(403, (forkAt ada boundary).Status)
        let forked = decode<Wire.RoomForked> (forkAt gm boundary)
        // The parent plays on; the fork does not see it.
        ada.Command TestRules.personalDraw |> accepted |> ignore
        let parentAtBoundary =
            s.Events.ReadAfter created.Room Sequence.zero
            |> run
            |> List.filter (fun e -> Sequence.value e.Sequence <= Sequence.value boundary)
            |> Aevor.Table.Decider.fold
        Assert.Equal({ parentAtBoundary with Room = Some forked.Room }, state s forked.Room)
        Assert.Equal({ parentAtBoundary with Room = Some forked.Room }, Checkpoints.load s.Checkpoints s.Events forked.Room |> run)
        // The fork's GM acts with a fresh credential; the parent's credentials do not reach it.
        use forkGm = new Device(server)
        forkGm.Room <- forked.Room
        forkGm.Credential <- forked.Credential
        let next = forkGm.Command(roll Table) |> accepted
        Assert.Equal(Sequence(Sequence.value boundary + 1L), next.First)
        use adaInFork = new Device(server)
        adaInFork.Room <- forked.Room
        adaInFork.Credential <- ada.Credential
        Assert.Equal(401, (adaInFork.Events Sequence.zero).Status)
        use late = new Device(server)
        join late forked.Room forked.Invite "Late"
        Assert.Equal(200, (late.Events Sequence.zero).Status)
        // Shared history is stored once: the fork stores only its own events.
        let lineage = decode<Wire.LineageView> (forkGm.Send(HttpMethod.Get, forkGm.RoomPath "/lineage"))
        Assert.Equal(Some created.Room, lineage.Parent)
        Assert.Equal(Some boundary, lineage.Boundary)
        Assert.Equal(2L, lineage.OwnEvents) // the roll and Late's seat
        // The fork's history is gap-free: the parent prefix, then its own events.
        let seen = (decode<CatchUpResponse> (forkGm.Events Sequence.zero)).Events |> List.map (fun e -> Sequence.value e.Sequence)
        Assert.Equal<int64 list>([ 1L .. Sequence.value next.Last + 1L ], seen)
        // A fork of a fork reads both prefixes.
        let grandchild = decode<Wire.RoomForked> (forkAt forkGm next.Last)
        let inherited = state s grandchild.Room
        Assert.Equal(next.Last, inherited.Sequence)
        Assert.Equal<int>(parentAtBoundary.Seats.Count, inherited.Seats.Count))

[<Fact>]
let ``a fork under a later rules revision migrates in its own events and leaves the parent's history exact (AV-149)`` () =
    postgres (fun () ->
        use s = stores Postgres
        use server = new Server(s)
        let gm, players, created = table server [ "Ada" ]
        let ada = players[0]
        ada.Command TestRules.personalDraw |> accepted |> ignore
        let hero = character ada
        // Resolve 3 -> 5: legal under revision 1, outside revision 2's range.
        let raised = ada.Command(AdjustResource(hero, "resolve", 2)) |> accepted
        let at = raised.Last
        let forkWith rules =
            gm.Send(HttpMethod.Post, gm.RoomPath "/forks", Codec.encode ({ At = at; Change = "Tighter Resolve"; Rules = rules }: Wire.Fork))
        // A revision this host does not have, or whose migration cannot apply, creates nothing.
        Assert.Equal(422, (forkWith (Some { TestRules.revision with Revision = 99 })).Status)
        Assert.Equal(422, (forkWith (Some TestRules.cardlessRevision)).Status)
        let before = s.Events.ReadAfter created.Room Sequence.zero |> run
        let forked = decode<Wire.RoomForked> (forkWith (Some TestRules.laterRevision))
        Assert.Equal<EventEnvelope list>(before, s.Events.ReadAfter created.Room Sequence.zero |> run)
        let inFork = state s forked.Room
        Assert.Equal(Some TestRules.laterRevision, inFork.Rules)
        Assert.Equal(Active, inFork.State)
        Assert.Equal(4, Aevor.Table.TableState.balance TestRules.laterPackage inFork.Characters[hero] "resolve")
        // The migration is the fork's own history: pause, transition, clamp, resume.
        use forkGm = new Device(server)
        forkGm.Room <- forked.Room
        forkGm.Credential <- forked.Credential
        let own =
            (decode<CatchUpResponse> (forkGm.Events at)).Events |> List.choose _.Event
        Assert.Contains(own, fun e -> e = RulesTransitioned(TestRules.revision, TestRules.laterRevision))
        Assert.Contains(own, fun e -> e = ResourceAdjusted(hero, "resolve", 5, 4))
        // The original values stay in the shared history, read through the fork.
        let shared = (decode<CatchUpResponse> (forkGm.Events Sequence.zero)).Events |> List.choose _.Event
        Assert.Contains(shared, fun e -> e = ResourceAdjusted(hero, "resolve", 3, 5))
        // The parent still plays under its own revision.
        Assert.Equal(Some TestRules.revision, (state s created.Room).Rules)
        // A fork without a change keeps the parent's revision, as before.
        let plain = decode<Wire.RoomForked> (forkWith None)
        Assert.Equal(Some TestRules.revision, (state s plain.Room).Rules)
        Assert.Equal(Some TestRules.revision, (state s (decode<Wire.RoomForked> (forkWith (Some TestRules.revision))).Room).Rules))

[<Fact>]
let ``deletion shows its scope, needs that exact confirmation, refuses shared history and leaves a tombstone (AV-065)`` () =
    postgres (fun () ->
        use s = stores Postgres
        use server = new Server(s)
        let gm, players, created = table server [ "Ada" ]
        let ada = players[0]
        ada.Command TestRules.personalDraw |> accepted |> ignore
        Assert.Equal(403, ada.Send(HttpMethod.Get, ada.RoomPath "/deletion-scope").Status)
        let scope = decode<Wire.DeletionScope> (gm.Send(HttpMethod.Get, gm.RoomPath "/deletion-scope"))
        Assert.True(scope.Counts["events"] > 0L)
        Assert.NotEmpty(scope.Notes)
        let confirm (d: Device) (counts: Map<string, int64>) = d.Send(HttpMethod.Post, d.RoomPath "/deletion", Codec.encode ({ Counts = counts }: Wire.ConfirmDeletion))
        Assert.Equal(409, (confirm gm (scope.Counts.Add("events", 0L))).Status)
        // A fork shares the history: the parent cannot go first.
        let forked = decode<Wire.RoomForked> (forkAt gm (gm.Command(roll Table) |> accepted).Last)
        let withFork = decode<Wire.DeletionScope> (gm.Send(HttpMethod.Get, gm.RoomPath "/deletion-scope"))
        Assert.Equal(1L, withFork.Counts["forks"])
        Assert.Equal(409, (confirm gm withFork.Counts).Status)
        use forkGm = new Device(server)
        forkGm.Room <- forked.Room
        forkGm.Credential <- forked.Credential
        let forkScope = decode<Wire.DeletionScope> (forkGm.Send(HttpMethod.Get, forkGm.RoomPath "/deletion-scope"))
        Assert.Equal(200, (confirm forkGm forkScope.Counts).Status)
        let final = decode<Wire.DeletionScope> (gm.Send(HttpMethod.Get, gm.RoomPath "/deletion-scope"))
        Assert.Equal(200, (confirm gm final.Counts).Status)
        // Gone everywhere, credentials included; a content-free tombstone stays.
        Assert.Equal(401, (gm.Events Sequence.zero).Status)
        Assert.Empty(s.Events.ReadAfter created.Room Sequence.zero |> run)
        use connection = (Option.get s.Database).Source.OpenConnection()
        use tombstones = new NpgsqlCommand("SELECT count(*), bool_and(scope::text NOT LIKE '%universal-%') FROM aevor.room_purge", connection)
        use reader = tombstones.ExecuteReader()
        reader.Read() |> ignore
        Assert.Equal(2L, reader.GetInt64 0)
        Assert.True(reader.GetBoolean 1))

[<Fact>]
let ``the application role can neither delete events nor run the purge (DF-AEVOR-2026-0012)`` () =
    postgres (fun () ->
        use s = stores Postgres
        use server = new Server(s)
        let _, _, created = table server [ "Ada" ]
        let (RoomId room) = created.Room
        let database = Option.get s.Database

        let fails (connectionString: string) (sql: string) =
            use connection = new NpgsqlConnection(connectionString)
            connection.Open()
            use cmd = new NpgsqlCommand(sql, connection)
            Assert.Throws<PostgresException>(fun () -> cmd.ExecuteNonQuery() |> ignore)

        // The application role has no DELETE, and is not a purger.
        let app = database.AppConnectionString
        Assert.Equal("42501", (fails app $"DELETE FROM aevor.room_event WHERE room_id = '{room}'").SqlState)
        Assert.Equal("42501", (fails app $"SELECT aevor.purge_room('{room}', 'gm')").SqlState)
        // Even the schema owner meets the trigger; the setting does not open UPDATE.
        let owner = database.ConnectionString
        Assert.Contains("append-only", (fails owner $"DELETE FROM aevor.room_event WHERE room_id = '{room}'").MessageText)
        Assert.Contains("append-only", (fails owner $"SELECT set_config('aevor.purge_room', '{room}', false); UPDATE aevor.room_event SET issuer_seat = 'x' WHERE room_id = '{room}'").MessageText)
        Assert.NotEmpty(s.Events.ReadAfter created.Room Sequence.zero |> run))
