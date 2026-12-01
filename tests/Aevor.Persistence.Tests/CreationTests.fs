/// Creating a room under the GM's chosen display name (AV-001, WI-0061):
/// the name is a Table fact every seat receives, it is optional, and an
/// unusable name is refused before a room exists.
module Aevor.Persistence.Tests.CreationTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Server
open Aevor.Persistence.Tests.Harness

let private create (gm: Device) (body: string) =
    let reply = gm.Send(HttpMethod.Post, "/api/rooms", body)

    if reply.Status = 201 then
        let created = decode<Wire.RoomCreated> reply
        gm.Room <- created.Room
        gm.Seat <- created.Seat
        gm.Credential <- created.Credential

    reply

let private seen (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``the GM's chosen name reaches every seat and the seat stays the game master (AV-001)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    use gm = new Device(server)
    let body = Codec.encode ({ Name = "Night one"; Rules = Some rules; DisplayName = Some "  Mara  " }: Wire.CreateRoom)
    Assert.Equal(201, (create gm body).Status)
    let invite = decode<Wire.InviteIssued> (gm.Send(HttpMethod.Post, gm.RoomPath "/invites"))
    use ada = new Device(server)
    join ada gm.Room invite.Invite "Ada"
    gm.Command StartSession |> accepted |> ignore

    for device in [ gm; ada ] do
        let named = seen device |> List.filter (fun e -> match e.Event with Some(GameMasterNamed _) -> true | _ -> false)
        let line = List.exactlyOne named
        Assert.Equal(Some(GameMasterNamed(gm.Seat, "Mara")), line.Event)
        Assert.Equal(Some Table, line.Audience)
        Assert.Equal(2L, Sequence.value line.Sequence)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a room created without a display name keeps the default label (AV-001)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    use gm = new Device(server)
    // The body an older client sends: no DisplayName field at all.
    let (PackageId package) = rules.Package
    let body = $"""{{"Name":"Night one","Rules":{{"Package":"{package}","Revision":{rules.Revision}}}}}"""
    Assert.Equal(201, (create gm body).Status)
    Assert.DoesNotContain(seen gm, fun e -> match e.Event with Some(GameMasterNamed _) -> true | _ -> false)
    gm.Command StartSession |> accepted |> ignore

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``an unusable display name is refused and no room is created (AV-001)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)

    for name in [ ""; "   "; String.replicate 41 "x"; "Ma\u0007ra" ] do
        use gm = new Device(server)
        let reply = create gm (Codec.encode ({ Name = "Night one"; Rules = Some rules; DisplayName = Some name }: Wire.CreateRoom))
        Assert.Equal(400, reply.Status)
        Assert.Contains(RejectionCode.invalidInput, reply.Body)
