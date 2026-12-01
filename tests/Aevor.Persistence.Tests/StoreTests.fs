/// The EventStore, AccessStore and CheckpointStore contracts, held by the
/// in-memory store and the PostgreSQL adapter alike (AV-043, AV-045, AV-047,
/// AV-115, AV-121, AV-158).
module Aevor.Persistence.Tests.StoreTests

open System
open Xunit
open Npgsql
open Aevor.Contracts
open Aevor.Table
open Aevor.Session
open Aevor.Persistence
open Aevor.Persistence.Tests.Harness

let private run a = Async.RunSynchronously a
let private room = RoomId "room-s"
let private gm = SeatId "gm"

let private command issuer cmd =
    { CommandId = CommandId(Guid.NewGuid())
      Room = room
      Issuer = issuer
      CredentialGeneration = 1
      BasedOn = Sequence.zero
      Command = cmd }

let private created =
    [ Table, RoomCreated("Store", rules, gm) ]

let private committed result =
    match result with
    | Committed events -> events
    | other -> failwith $"{other}"

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``appends are gap-free, ordered and guarded by the expected sequence`` (backend: Backend) =
    use s = stores backend
    let first = s.Events.Append room Sequence.zero (command gm (CreateRoom("Store", rules, None))) created |> run |> committed
    Assert.Equal<int64 list>([ 1L ], first |> List.map (fun e -> Sequence.value e.Sequence))

    let two =
        s.Events.Append room (Sequence 1L) (command gm StartSession) [ Table, SessionStarted; GameMasters, BreakRequested ]
        |> run
        |> committed

    Assert.Equal<int64 list>([ 2L; 3L ], two |> List.map (fun e -> Sequence.value e.Sequence))

    match s.Events.Append room (Sequence 1L) (command gm PauseSession) [ Table, SessionPaused(now ()) ] |> run with
    | Conflict current -> Assert.Equal(Sequence 3L, current)
    | other -> failwith $"{other}"

    let all = s.Events.ReadAfter room Sequence.zero |> run
    Assert.Equal<int64 list>([ 1L; 2L; 3L ], all |> List.map (fun e -> Sequence.value e.Sequence))
    Assert.Equal<RoomEvent list>([ SessionStarted; BreakRequested ], s.Events.ReadAfter room (Sequence 1L) |> run |> List.map _.Event)
    Assert.Equal(GameMasters, all[2].Audience)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a command id commits once and its receipt names its issuer (AV-019, AV-115)`` (backend: Backend) =
    use s = stores backend
    let create = command gm (CreateRoom("Store", rules, None))
    s.Events.Append room Sequence.zero create created |> run |> committed |> ignore
    let start = command gm StartSession
    s.Events.Append room (Sequence 1L) start [ Table, SessionStarted ] |> run |> committed |> ignore

    match s.Events.Append room (Sequence 2L) start [ Table, SessionStarted ] |> run with
    | Duplicate(Accepted ack) -> Assert.Equal(Sequence 2L, ack.Last)
    | other -> failwith $"{other}"

    match s.Events.ReceiptOf start.CommandId |> run with
    | Some receipt ->
        Assert.Equal(gm, receipt.Issuer)
        Assert.Equal(room, receipt.Room)
    | None -> failwith "no receipt"

    Assert.Equal<int>(2, (s.Events.ReadAfter room Sequence.zero |> run).Length)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a refusal is recorded once, for an existing room only (AV-046)`` (backend: Backend) =
    use s = stores backend
    let refusal = { Code = RejectionCode.roomPaused; Explanation = "Paused."; Current = Sequence 1L }
    let orphan = command gm StartSession
    Assert.Equal(Rejected refusal, s.Events.RecordRejection orphan refusal |> run)
    Assert.Equal(None, s.Events.OutcomeOf orphan.CommandId |> run)
    s.Events.Append room Sequence.zero (command gm (CreateRoom("Store", rules, None))) created |> run |> ignore
    let refused = command (SeatId "ada") StartSession
    Assert.Equal(Rejected refusal, s.Events.RecordRejection refused refusal |> run)
    let other = { refusal with Code = "OTHER" }
    Assert.Equal(Rejected refusal, s.Events.RecordRejection refused other |> run)
    Assert.Equal(Some(Rejected refusal), s.Events.OutcomeOf refused.CommandId |> run)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``credentials, invites and recovery codes persist hashed (AV-003, AV-005)`` (backend: Backend) =
    use s = stores backend
    s.Events.Append room Sequence.zero (command gm (CreateRoom("Store", rules, None))) created |> run |> ignore
    let token = Access.issue s.Access room gm 1 |> run
    Assert.Equal(Some { Room = room; Seat = gm; Generation = 1 }, Access.authenticate s.Access token |> run)
    let id, invite = Access.createInvite s.Access room |> run
    Assert.True(Access.inviteValid s.Access room invite |> run)
    Assert.True(s.Access.RevokeInvite room id |> run)
    Assert.False(Access.inviteValid s.Access room invite |> run)
    let code = Access.authorizeRecovery s.Access room gm 2 |> run
    Assert.Equal(None, Access.authenticate s.Access token |> run)
    Assert.True((Access.redeemRecovery s.Access room code |> run).IsSome)
    Assert.True((Access.redeemRecovery s.Access room code |> run).IsNone)
    s.Access.RevokeSeat room gm |> run
    Assert.False(Access.check s.Access room gm 2 |> run)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a stored checkpoint decodes to the state it saved (AV-121)`` (backend: Backend) =
    use s = stores backend
    let events = s.Events.Append room Sequence.zero (command gm (CreateRoom("Store", rules, None))) created |> run |> committed
    let state = Decider.fold events
    s.Checkpoints.Save room state.Sequence state |> run
    s.Checkpoints.Save room state.Sequence state |> run
    Assert.Equal(Some(state.Sequence, state), s.Checkpoints.Latest room |> run)

[<Fact>]
let ``the PostgreSQL event log refuses UPDATE and DELETE (AV-050, AV-158)`` () =
    match Postgres.connection with
    | None -> Assert.False(Postgres.required, "AEVOR_REQUIRE_POSTGRES is set but AEVOR_TEST_DATABASE is not")
    | Some _ ->
        use s = stores Postgres
        s.Events.Append room Sequence.zero (command gm (CreateRoom("Store", rules, None))) created |> run |> ignore
        use connection = (Option.get s.Database).Source.OpenConnection()

        for sql in [ "UPDATE aevor.room_event SET issuer_seat = 'x'"; "DELETE FROM aevor.room_event" ] do
            use cmd = new NpgsqlCommand(sql, connection)
            let error = Assert.Throws<PostgresException>(fun () -> cmd.ExecuteNonQuery() |> ignore)
            Assert.Contains("append-only", error.MessageText)

[<Fact>]
let ``an older event payload version is upcast on read, a newer one refused (AV-080)`` () =
    Assert.Equal(Ok SessionStarted, EventCodec.decode 1 "\"SessionStarted\"")
    Assert.True((EventCodec.decode (EventCodec.current + 1) "\"SessionStarted\"").IsError)
    Assert.True((EventCodec.decode 1 "{not json").IsError)
