namespace Aevor.Persistence

open System
open System.IO
open Npgsql
open Aevor.Contracts
open Aevor.Session

/// The EventStore port over the Strata-managed schema (DF-AEVOR-2026-0002,
/// 0007, 0010). One transaction per command: receipt check, sequence
/// allocation guarded by the expected sequence, events, receipt, COMMIT; the
/// session acknowledges only after it returns (AV-045, AV-119, AV-158).
[<RequireQualifiedAccess>]
module PostgresEventStore =
    let private outcomeOf (json: string) =
        match Codec.decode<CommandOutcome> json with
        | Ok outcome -> outcome
        | Error problem -> raise (InvalidDataException problem)

    let private receiptOf (source: NpgsqlDataSource) (CommandId id) =
        async {
            let! rows =
                Database.single
                    source
                    (fun c ->
                        Database.command c None "SELECT room_id, issuer_seat, outcome::text FROM aevor.command_receipt WHERE command_id = @id"
                        |> Database.parameter "id" id)
                    (Database.query (fun r ->
                        { Room = RoomId(r.GetString 0)
                          Issuer = SeatId(r.GetString 1)
                          Outcome = outcomeOf (r.GetString 2) }))

            return List.tryHead rows
        }

    let private readAfter (source: NpgsqlDataSource) (RoomId room) (Sequence after) =
        Database.single
            source
            (fun c ->
                Database.command
                    c
                    None
                    "SELECT sequence, event_id, command_id, issuer_seat, recorded_at, audience::text, schema_version, payload::text
                       FROM aevor.room_event WHERE room_id = @room AND sequence > @after ORDER BY sequence"
                |> Database.parameter "room" room
                |> Database.parameter "after" after)
            (Database.query (fun r ->
                let sequence = r.GetInt64 0

                let decoded =
                    EventCodec.decode (r.GetInt32 6) (r.GetString 7)
                    |> Result.bind (fun event -> Codec.decode<Audience> (r.GetString 5) |> Result.map (fun a -> event, a))

                match decoded with
                | Ok(event, audience) ->
                    { Room = RoomId room
                      Sequence = Sequence sequence
                      EventId = EventId(r.GetGuid 1)
                      CausedBy = CommandId(r.GetGuid 2)
                      Issuer = SeatId(r.GetString 3)
                      RecordedAt = Database.timestamp r 4
                      Audience = audience
                      Event = event }
                | Error problem -> raise (InvalidDataException $"Event {sequence} of {room}: {problem}")))

    let private currentSequence (connection: NpgsqlConnection) (tx: NpgsqlTransaction) (RoomId room) =
        async {
            let! rows =
                Database.command connection (Some tx) "SELECT last_sequence FROM aevor.room WHERE room_id = @room"
                |> Database.parameter "room" room
                |> Database.query (fun r -> r.GetInt64 0)

            return rows |> List.tryHead |> Option.defaultValue 0L |> Sequence
        }

    let private createRoomRow connection tx (RoomId room) (recordedAt: DateTimeOffset) decided =
        decided
        |> List.tryPick (fun (_, event) ->
            match event with
            | RoomCreated(name, rules, _) -> Some(name, rules)
            | _ -> None)
        |> function
            | Some(name, rules) ->
                let (PackageId package) = rules.Package

                Database.command
                    connection
                    (Some tx)
                    "INSERT INTO aevor.room (room_id, name, rules_package, rules_revision, created_at, last_sequence)
                     VALUES (@room, @name, @package, @revision, @at, 0) ON CONFLICT (room_id) DO NOTHING"
                |> Database.parameter "room" room
                |> Database.parameter "name" name
                |> Database.parameter "package" package
                |> Database.parameter "revision" rules.Revision
                |> Database.parameter "at" recordedAt
                |> Database.execute
                |> Async.Ignore
            | None -> async { return () }

    let private insertEvent connection tx (envelope: EventEnvelope) =
        let (RoomId room) = envelope.Room
        let (EventId eventId) = envelope.EventId
        let (CommandId commandId) = envelope.CausedBy
        let (SeatId issuer) = envelope.Issuer
        let version, payload = EventCodec.encode envelope.Event

        Database.command
            connection
            (Some tx)
            "INSERT INTO aevor.room_event (room_id, sequence, event_id, command_id, issuer_seat, recorded_at, audience, schema_version, payload)
             VALUES (@room, @sequence, @event, @command, @issuer, @at, @audience, @version, @payload)"
        |> Database.parameter "room" room
        |> Database.parameter "sequence" (Sequence.value envelope.Sequence)
        |> Database.parameter "event" eventId
        |> Database.parameter "command" commandId
        |> Database.parameter "issuer" issuer
        |> Database.parameter "at" envelope.RecordedAt
        |> Database.jsonb "audience" (Codec.encode envelope.Audience)
        |> Database.parameter "version" version
        |> Database.jsonb "payload" payload
        |> Database.execute
        |> Async.Ignore

    let private insertReceipt connection tx (command: CommandEnvelope) (outcome: CommandOutcome) (at: DateTimeOffset) =
        let (CommandId id) = command.CommandId
        let (RoomId room) = command.Room
        let (SeatId issuer) = command.Issuer

        let first, last =
            match outcome with
            | Accepted ack -> Some(Sequence.value ack.First), Some(Sequence.value ack.Last)
            | Rejected _ -> None, None

        Database.command
            connection
            tx
            "INSERT INTO aevor.command_receipt (command_id, room_id, issuer_seat, outcome, first_sequence, last_sequence, recorded_at)
             SELECT @id, @room, @issuer, @outcome, @first, @last, @at
              WHERE EXISTS (SELECT 1 FROM aevor.room WHERE room_id = @room)
             ON CONFLICT (command_id) DO NOTHING"
        |> Database.parameter "id" id
        |> Database.parameter "room" room
        |> Database.parameter "issuer" issuer
        |> Database.jsonb "outcome" (Codec.encode outcome)
        |> Database.nullable "first" first
        |> Database.nullable "last" last
        |> Database.parameter "at" at
        |> Database.execute

    let private append (source: NpgsqlDataSource) (now: unit -> DateTimeOffset) room expected (command: CommandEnvelope) decided =
        async {
            use! connection = Database.beforeCommit (Database.open' source)
            use! tx = Database.beforeCommit (Database.awaitValue (connection.BeginTransactionAsync()))
            let recordedAt = now ()

            let! prepared =
                Database.beforeCommit (
                    async {
                        let! existing = receiptOf source command.CommandId

                        match existing with
                        | Some receipt -> return Error(Duplicate receipt.Outcome)
                        | None ->
                            if expected = Sequence.zero then
                                do! createRoomRow connection tx room recordedAt decided

                            let count = int64 (List.length decided)
                            let (RoomId roomId) = room

                            let! allocated =
                                Database.command
                                    connection
                                    (Some tx)
                                    "UPDATE aevor.room SET last_sequence = last_sequence + @count
                                      WHERE room_id = @room AND last_sequence = @expected"
                                |> Database.parameter "count" count
                                |> Database.parameter "room" roomId
                                |> Database.parameter "expected" (Sequence.value expected)
                                |> Database.execute

                            if allocated = 0 then
                                let! current = currentSequence connection tx room
                                return Error(Conflict current)
                            else
                                let envelopes =
                                    decided
                                    |> List.mapi (fun i (audience, event) ->
                                        { Room = room
                                          Sequence = Sequence(Sequence.value expected + int64 i + 1L)
                                          EventId = EventId(Guid.NewGuid())
                                          CausedBy = command.CommandId
                                          Issuer = command.Issuer
                                          RecordedAt = recordedAt
                                          Audience = audience
                                          Event = event })

                                for envelope in envelopes do
                                    do! insertEvent connection tx envelope

                                let outcome =
                                    Accepted
                                        { CommandId = command.CommandId
                                          First = (List.head envelopes).Sequence
                                          Last = (List.last envelopes).Sequence }

                                let! recorded = insertReceipt connection (Some tx) command outcome recordedAt

                                if recorded = 0 then
                                    // Another process decided this id between
                                    // our check and now: theirs stands.
                                    let! theirs = receiptOf source command.CommandId

                                    return
                                        theirs
                                        |> Option.map (fun r -> Error(Duplicate r.Outcome))
                                        |> Option.defaultWith (fun () -> raise (InvalidDataException "A receipt vanished."))
                                else
                                    return Ok envelopes
                    }
                )

            match prepared with
            | Error result -> return result
            | Ok envelopes ->
                do! Database.commit tx
                return Committed envelopes
        }

    let private recordRejection (source: NpgsqlDataSource) (now: unit -> DateTimeOffset) (command: CommandEnvelope) rejection =
        async {
            do!
                Database.beforeCommit (
                    async {
                        use! connection = Database.open' source
                        let! _ = insertReceipt connection None command (Rejected rejection) (now ())
                        return ()
                    }
                )

            let! receipt = receiptOf source command.CommandId
            return receipt |> Option.map _.Outcome |> Option.defaultValue (Rejected rejection)
        }

    let create (source: NpgsqlDataSource) (now: unit -> DateTimeOffset) : EventStore =
        { ReadAfter = readAfter source
          Append = append source now
          OutcomeOf =
            fun id ->
                async {
                    let! receipt = receiptOf source id
                    return receipt |> Option.map _.Outcome
                }
          RecordRejection = recordRejection source now
          ReceiptOf = receiptOf source }
