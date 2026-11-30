namespace Aevor.Session

open System
open System.Security.Cryptography
open System.Text
open Aevor.Contracts

/// The identity a valid seat credential resolves to. The host builds every
/// command envelope and every read from it: a client never names its own
/// seat (AV-003, AV-060).
type SeatAccess =
    { Room: RoomId
      Seat: SeatId
      Generation: int }

type InviteId = InviteId of string

/// Durable seat credentials, room invites and recovery codes
/// (DF-AEVOR-2026-0010). Every secret is stored only as its SHA-256 hash; the
/// plain value exists once, in the response that hands it to a device, and
/// never in an event, a log or a diagnostic (AV-063).
type AccessStore =
    { SaveCredential: RoomId -> SeatId -> int -> string -> Async<unit>
      /// The seat a credential hash authorizes, unless it was revoked.
      FindCredential: string -> Async<SeatAccess option>
      /// True when the seat holds an unrevoked credential of this generation.
      HasCredential: RoomId -> SeatId -> int -> Async<bool>
      /// Revokes every credential of a seat (removal, AV-004).
      RevokeSeat: RoomId -> SeatId -> Async<unit>
      /// Revokes the seat's credentials older than a generation (recovery, AV-005).
      RevokeBefore: RoomId -> SeatId -> int -> Async<unit>
      SaveInvite: RoomId -> InviteId -> string -> Async<unit>
      InviteValid: RoomId -> string -> Async<bool>
      RevokeInvite: RoomId -> InviteId -> Async<bool>
      SaveRecovery: RoomId -> SeatId -> int -> string -> Async<unit>
      /// Redeems a recovery code once: the seat and generation it grants.
      RedeemRecovery: RoomId -> string -> Async<(SeatId * int) option> }

[<RequireQualifiedAccess>]
module Secret =
    /// A fresh 256-bit secret, base64url without padding.
    let create () =
        Convert.ToBase64String(RandomNumberGenerator.GetBytes 32).TrimEnd('=').Replace('+', '-').Replace('/', '_')

    /// The stored form of a secret.
    let hash (secret: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes secret)).ToLowerInvariant()

/// Credential operations over an AccessStore (AV-002..AV-005).
[<RequireQualifiedAccess>]
module Access =
    /// Issues a credential for a seat generation and returns the only copy of
    /// the plain token.
    let issue (store: AccessStore) (room: RoomId) (seat: SeatId) (generation: int) =
        async {
            let token = Secret.create ()
            do! store.SaveCredential room seat generation (Secret.hash token)
            return token
        }

    let authenticate (store: AccessStore) (token: string) =
        if String.IsNullOrWhiteSpace token || token.Length > 128 then
            async { return None }
        else
            store.FindCredential(Secret.hash token)

    /// The pipeline's credential port: the generation must be current.
    let check (store: AccessStore) : CredentialCheck = store.HasCredential

    let createInvite (store: AccessStore) (room: RoomId) =
        async {
            let secret = Secret.create ()
            let id = InviteId(Guid.NewGuid().ToString "N")
            do! store.SaveInvite room id (Secret.hash secret)
            return id, secret
        }

    let inviteValid (store: AccessStore) (room: RoomId) (secret: string) =
        if String.IsNullOrWhiteSpace secret || secret.Length > 128 then
            async { return false }
        else
            store.InviteValid room (Secret.hash secret)

    /// GM-authorized recovery (AV-005): older credentials stop working now;
    /// the returned single-use code lets a replacement device take the seat.
    let authorizeRecovery (store: AccessStore) (room: RoomId) (seat: SeatId) (generation: int) =
        async {
            do! store.RevokeBefore room seat generation
            let code = Secret.create ()
            do! store.SaveRecovery room seat generation (Secret.hash code)
            return code
        }

    let redeemRecovery (store: AccessStore) (room: RoomId) (code: string) =
        async {
            if String.IsNullOrWhiteSpace code || code.Length > 128 then
                return None
            else
                match! store.RedeemRecovery room (Secret.hash code) with
                | Some(seat, generation) ->
                    let! token = issue store room seat generation
                    return Some({ Room = room; Seat = seat; Generation = generation }, token)
                | None -> return None
        }

/// An AccessStore in memory, for tests and the isolated practice room.
[<RequireQualifiedAccess>]
module InMemoryAccessStore =
    type private Credential =
        { Access: SeatAccess
          Revoked: bool }

    type private Data =
        { Credentials: Map<string, Credential>
          Invites: Map<RoomId * InviteId, string * bool>
          Recoveries: Map<RoomId * string, SeatId * int * bool> }

    let create () : AccessStore =
        let gate = obj ()

        let mutable data =
            { Credentials = Map.empty
              Invites = Map.empty
              Recoveries = Map.empty }

        let read f = async { return lock gate (fun () -> f data) }

        let write f =
            async { return lock gate (fun () -> data <- f data) }

        let revokeWhere room seat predicate (d: Data) =
            { d with
                Credentials =
                    d.Credentials
                    |> Map.map (fun _ c ->
                        if c.Access.Room = room && c.Access.Seat = seat && predicate c.Access.Generation then
                            { c with Revoked = true }
                        else
                            c) }

        { SaveCredential =
            fun room seat generation hash ->
                write (fun d ->
                    { d with
                        Credentials =
                            d.Credentials.Add(
                                hash,
                                { Access =
                                    { Room = room
                                      Seat = seat
                                      Generation = generation }
                                  Revoked = false }
                            ) })
          FindCredential =
            fun hash ->
                read (fun d ->
                    d.Credentials.TryFind hash
                    |> Option.filter (fun c -> not c.Revoked)
                    |> Option.map _.Access)
          HasCredential =
            fun room seat generation ->
                read (fun d ->
                    d.Credentials
                    |> Map.exists (fun _ c ->
                        not c.Revoked
                        && c.Access = { Room = room; Seat = seat; Generation = generation }))
          RevokeSeat = fun room seat -> write (revokeWhere room seat (fun _ -> true))
          RevokeBefore = fun room seat generation -> write (revokeWhere room seat (fun g -> g < generation))
          SaveInvite = fun room id hash -> write (fun d -> { d with Invites = d.Invites.Add((room, id), (hash, false)) })
          InviteValid =
            fun room hash ->
                read (fun d ->
                    d.Invites
                    |> Map.exists (fun (r, _) (h, revoked) -> r = room && h = hash && not revoked))
          RevokeInvite =
            fun room id ->
                async {
                    return
                        lock gate (fun () ->
                            match data.Invites.TryFind((room, id)) with
                            | Some(hash, false) ->
                                data <- { data with Invites = data.Invites.Add((room, id), (hash, true)) }
                                true
                            | _ -> false)
                }
          SaveRecovery =
            fun room seat generation hash ->
                write (fun d ->
                    { d with
                        Recoveries = d.Recoveries.Add((room, hash), (seat, generation, false)) })
          RedeemRecovery =
            fun room hash ->
                async {
                    return
                        lock gate (fun () ->
                            match data.Recoveries.TryFind((room, hash)) with
                            | Some(seat, generation, false) ->
                                data <-
                                    { data with
                                        Recoveries = data.Recoveries.Add((room, hash), (seat, generation, true)) }

                                Some(seat, generation)
                            | _ -> None)
                } }
