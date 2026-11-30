namespace Aevor.Persistence

open System
open Npgsql
open Aevor.Contracts
open Aevor.Session

/// Seat credentials, invites and recovery codes in PostgreSQL
/// (DF-AEVOR-2026-0010). Every value stored is a hash.
[<RequireQualifiedAccess>]
module PostgresAccessStore =
    let private run (source: NpgsqlDataSource) sql (bind: NpgsqlCommand -> NpgsqlCommand) =
        Database.single source (fun c -> Database.command c None sql |> bind) Database.execute

    let private rows (source: NpgsqlDataSource) sql (bind: NpgsqlCommand -> NpgsqlCommand) map =
        Database.single source (fun c -> Database.command c None sql |> bind) (Database.query map)

    let create (source: NpgsqlDataSource) (now: unit -> DateTimeOffset) : AccessStore =
        let room (RoomId r) = r
        let seat (SeatId s) = s

        { SaveCredential =
            fun r s generation hash ->
                run
                    source
                    "INSERT INTO aevor.seat_credential (token_hash, room_id, seat_id, generation, issued_at)
                     VALUES (@hash, @room, @seat, @generation, @at)"
                    (Database.parameter "hash" hash
                     >> Database.parameter "room" (room r)
                     >> Database.parameter "seat" (seat s)
                     >> Database.parameter "generation" generation
                     >> Database.parameter "at" (now ()))
                |> Async.Ignore
          FindCredential =
            fun hash ->
                async {
                    let! found =
                        rows
                            source
                            "SELECT room_id, seat_id, generation FROM aevor.seat_credential
                              WHERE token_hash = @hash AND revoked_at IS NULL"
                            (Database.parameter "hash" hash)
                            (fun r ->
                                { Room = RoomId(r.GetString 0)
                                  Seat = SeatId(r.GetString 1)
                                  Generation = r.GetInt32 2 })

                    return List.tryHead found
                }
          HasCredential =
            fun r s generation ->
                async {
                    let! found =
                        rows
                            source
                            "SELECT 1 FROM aevor.seat_credential
                              WHERE room_id = @room AND seat_id = @seat AND generation = @generation AND revoked_at IS NULL
                              LIMIT 1"
                            (Database.parameter "room" (room r)
                             >> Database.parameter "seat" (seat s)
                             >> Database.parameter "generation" generation)
                            (fun _ -> ())

                    return not found.IsEmpty
                }
          RevokeSeat =
            fun r s ->
                run
                    source
                    "UPDATE aevor.seat_credential SET revoked_at = @at
                      WHERE room_id = @room AND seat_id = @seat AND revoked_at IS NULL"
                    (Database.parameter "room" (room r) >> Database.parameter "seat" (seat s) >> Database.parameter "at" (now ()))
                |> Async.Ignore
          RevokeBefore =
            fun r s generation ->
                run
                    source
                    "UPDATE aevor.seat_credential SET revoked_at = @at
                      WHERE room_id = @room AND seat_id = @seat AND generation < @generation AND revoked_at IS NULL"
                    (Database.parameter "room" (room r)
                     >> Database.parameter "seat" (seat s)
                     >> Database.parameter "generation" generation
                     >> Database.parameter "at" (now ()))
                |> Async.Ignore
          SaveInvite =
            fun r (InviteId id) hash ->
                run
                    source
                    "INSERT INTO aevor.room_invite (invite_id, room_id, secret_hash, created_at) VALUES (@id, @room, @hash, @at)"
                    (Database.parameter "id" id
                     >> Database.parameter "room" (room r)
                     >> Database.parameter "hash" hash
                     >> Database.parameter "at" (now ()))
                |> Async.Ignore
          InviteValid =
            fun r hash ->
                async {
                    let! found =
                        rows
                            source
                            "SELECT 1 FROM aevor.room_invite WHERE room_id = @room AND secret_hash = @hash AND revoked_at IS NULL"
                            (Database.parameter "room" (room r) >> Database.parameter "hash" hash)
                            (fun _ -> ())

                    return not found.IsEmpty
                }
          RevokeInvite =
            fun r (InviteId id) ->
                async {
                    let! changed =
                        run
                            source
                            "UPDATE aevor.room_invite SET revoked_at = @at WHERE room_id = @room AND invite_id = @id AND revoked_at IS NULL"
                            (Database.parameter "room" (room r) >> Database.parameter "id" id >> Database.parameter "at" (now ()))

                    return changed > 0
                }
          SaveRecovery =
            fun r s generation hash ->
                run
                    source
                    "INSERT INTO aevor.seat_recovery (code_hash, room_id, seat_id, generation, created_at)
                     VALUES (@hash, @room, @seat, @generation, @at)"
                    (Database.parameter "hash" hash
                     >> Database.parameter "room" (room r)
                     >> Database.parameter "seat" (seat s)
                     >> Database.parameter "generation" generation
                     >> Database.parameter "at" (now ()))
                |> Async.Ignore
          RedeemRecovery =
            fun r hash ->
                async {
                    let! redeemed =
                        rows
                            source
                            "UPDATE aevor.seat_recovery SET redeemed_at = @at
                              WHERE room_id = @room AND code_hash = @hash AND redeemed_at IS NULL
                              RETURNING seat_id, generation"
                            (Database.parameter "room" (room r) >> Database.parameter "hash" hash >> Database.parameter "at" (now ()))
                            (fun row -> SeatId(row.GetString 0), row.GetInt32 1)

                    return List.tryHead redeemed
                } }
