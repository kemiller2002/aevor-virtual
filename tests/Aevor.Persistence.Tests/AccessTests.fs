/// Joining, credentials, removal and recovery over HTTP (AV-002..AV-005,
/// AV-060, AV-062, AV-063; FIRST-PLAYABLE M2).
module Aevor.Persistence.Tests.AccessTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Server
open Aevor.Persistence.Tests.Harness

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``players join with one invite into distinct seats; duplicate names stay distinguishable (AV-002, AV-003)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada"; "Ada" ]
    Assert.NotEqual(players[0].Seat, players[1].Seat)
    Assert.NotEqual<string>(players[0].Credential, players[1].Credential)
    Assert.DoesNotContain(created.Invite, created.Room |> fun (RoomId r) -> r)
    // The invite admits a newcomer to a new seat; it never yields an existing seat's credential.
    use late = new Device(server)
    join late created.Room created.Invite "Ada"
    Assert.DoesNotContain(late.Seat, [ gm.Seat; players[0].Seat; players[1].Seat ])
    // Every seat is authorized separately: Ada's credential cannot act as Bo.
    let ada = players[0]
    ada.Command(roll Table) |> accepted |> ignore

    let issuers =
        s.Events.ReadAfter created.Room Sequence.zero
        |> Async.RunSynchronously
        |> List.filter (fun e -> e.Event.IsDiceRolled)
        |> List.map _.Issuer

    Assert.Equal<SeatId list>([ ada.Seat ], issuers)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``closed admission and revoked invites refuse late joins; bad input is bounded (AV-004, AV-062)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, _, created = table server [ "Ada" ]
    use late = new Device(server)
    Assert.Equal(400, (joinReply late created.Room created.Invite (String.replicate 41 "x")).Status)
    Assert.Equal(400, (joinReply late created.Room created.Invite "Ada\u0000").Status)
    Assert.Equal(403, (joinReply late created.Room "guessed-invite" "Eve").Status)
    gm.Command CloseAdmission |> accepted |> ignore
    let refused = joinReply late created.Room created.Invite "Late"
    Assert.Equal(422, refused.Status)
    Assert.True((decode<Wire.Joined> refused).Credential.IsNone)
    gm.Command ReopenAdmission |> accepted |> ignore
    let revoke = gm.Send(HttpMethod.Delete, gm.RoomPath $"/invites/{(fun (InviteId i) -> i) created.InviteId}")
    Assert.Equal(204, revoke.Status)
    Assert.Equal(403, (joinReply late created.Room created.Invite "Late").Status)
    // A new invite from the GM admits again; a player cannot issue one.
    let fresh = decode<Wire.InviteIssued> (gm.Send(HttpMethod.Post, gm.RoomPath "/invites"))
    join late created.Room fresh.Invite "Late"
    Assert.Equal(403, late.Send(HttpMethod.Post, late.RoomPath "/invites").Status)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a removed seat loses commands and every read path (AV-004, AV-060)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let bo = players[1]
    gm.Command(RemoveSeat bo.Seat) |> accepted |> ignore

    for reply in
        [ bo.Submit(CommandId(System.Guid.NewGuid()), roll Table)
          bo.Events Sequence.zero
          bo.Send(HttpMethod.Get, bo.RoomPath "/snapshot")
          bo.Send(HttpMethod.Get, bo.RoomPath "/status") ] do
        Assert.Equal(401, reply.Status)

    Assert.Equal(200, (players[0].Events Sequence.zero).Status)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``GM-authorized recovery moves a seat to a new device and the old credential stops (AV-005)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada" ]
    let ada = players[0]
    ada.Command(roll (Seats(set [ ada.Seat ]))) |> accepted |> ignore
    let (SeatId seat) = ada.Seat
    let body () =
        Codec.encode ({ CommandId = CommandId(System.Guid.NewGuid()); BasedOn = Sequence.zero; Command = StartSession }: Wire.Submit)

    // Only a game master authorizes recovery.
    let refused = decode<Wire.RecoveryIssued> (ada.Send(HttpMethod.Post, ada.RoomPath $"/seats/{seat}/recovery", body ()))
    Assert.True(refused.Outcome.IsRejected)
    Assert.True(refused.Code.IsNone)
    let issued = decode<Wire.RecoveryIssued> (gm.Send(HttpMethod.Post, gm.RoomPath $"/seats/{seat}/recovery", body ()))
    let code = Option.get issued.Code
    Assert.Equal(401, (ada.Events Sequence.zero).Status)
    use phone = new Device(server)
    phone.Room <- ada.Room
    let recovered = decode<Wire.Recovered> (phone.Send(HttpMethod.Post, phone.RoomPath "/recover", Codec.encode ({ Code = code }: Wire.Recover)))
    Assert.Equal(ada.Seat, recovered.Seat)
    phone.Credential <- recovered.Credential
    // The same seat and its private history return on the new device.
    let mine = (decode<CatchUpResponse> (phone.Events Sequence.zero)).Events
    Assert.Contains(mine, fun e -> e.Event |> Option.exists _.IsDiceRolled)
    phone.Command(roll Table) |> accepted |> ignore
    Assert.Equal(403, (phone.Send(HttpMethod.Post, phone.RoomPath "/recover", Codec.encode ({ Code = code }: Wire.Recover))).Status)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``credentials and invitation secrets never reach a URL or a log (AV-063, AV-154)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada" ]
    players[0].Command(roll Table) |> accepted |> ignore
    players[0].Events Sequence.zero |> ignore
    let secrets = [ gm.Credential; players[0].Credential; created.Invite ]
    Assert.NotEmpty(server.Logs)

    for secret in secrets do
        Assert.DoesNotContain(server.Logs, fun line -> line.Contains secret)
        Assert.DoesNotContain(secret, created.Room |> fun (RoomId r) -> r)

    let events = s.Events.ReadAfter created.Room Sequence.zero |> Async.RunSynchronously |> Codec.encode

    for secret in secrets do
        Assert.DoesNotContain(secret, events)
