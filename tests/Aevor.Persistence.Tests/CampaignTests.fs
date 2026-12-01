/// Campaign ownership transfer, archive and resumption, authorized search and
/// export (AV-081).
module Aevor.Persistence.Tests.CampaignTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private transfer (device: Device) (target: SeatId) (keep: bool) =
    device.Send(HttpMethod.Post, device.RoomPath "/ownership", Codec.encode ({ To = target; KeepAsCoGm = keep }: Wire.Transfer))

let private find (device: Device) (text: string) =
    decode<ProjectedEvent list> (device.Send(HttpMethod.Get, device.RoomPath $"/search?q={text}"))

let private privateRoll =
    RollDice
        { Expression = { Groups = [ { Count = 1; Sides = 20 } ]; Modifier = 37; Operation = None }
          Audience = GameMasters
          ManualFaces = None; Preset = None }

let private history (s: Stores) room = s.Events.ReadAfter room Sequence.zero |> Async.RunSynchronously

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``ownership passes to another seat, recorded, and the room is never left without an owner (AV-081, AV-007)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    Assert.Equal(403, (transfer ada bo.Seat false).Status)
    Assert.Equal(422, (transfer gm (SeatId "ghost") false).Status)
    Assert.Equal(400, (transfer gm gm.Seat false).Status)
    // A refused transfer changed nothing: the GM is still the owner.
    Assert.Equal(201, gm.Send(HttpMethod.Post, gm.RoomPath "/invites").Status)

    let moved = decode<Wire.Transferred> (transfer gm ada.Seat true)
    Assert.Equal(3, moved.Outcomes.Length)
    Assert.True(moved.Outcomes |> List.forall (fun o -> o.IsAccepted))
    let roles =
        history s created.Room
        |> List.choose (fun e -> match e.Event with RoleGranted(x, r) -> Some("grant", x, r) | RoleRevoked(x, r) -> Some("revoke", x, r) | _ -> None)
    Assert.Equal<(string * SeatId * Role) list>([ "grant", ada.Seat, GameMaster; "grant", gm.Seat, CoGameMaster; "revoke", gm.Seat, GameMaster ], roles)
    // The new owner holds the keys; the former owner is a co-GM and cannot hand it on or take it back.
    Assert.Equal(201, ada.Send(HttpMethod.Post, ada.RoomPath "/invites").Status)
    Assert.Equal(403, (transfer gm bo.Seat false).Status)
    gm.Command(GrantRole(gm.Seat, GameMaster)) |> ignore
    Assert.False((decode<RoomStatus> (gm.Send(HttpMethod.Get, gm.RoomPath "/status"))).Name = "")
    // Stepping down entirely: the former owner is an ordinary seat.
    let back = decode<Wire.Transferred> (transfer ada gm.Seat false)
    Assert.True(back.Outcomes |> List.forall (fun o -> o.IsAccepted))
    Assert.Equal(403, ada.Send(HttpMethod.Post, ada.RoomPath "/invites").Status)
    Assert.Equal(201, gm.Send(HttpMethod.Post, gm.RoomPath "/invites").Status)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``an archived session reads, searches and exports but cannot be played, and reopens with every value intact (AV-081)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada" ]
    let ada = players[0]
    let hero = character ada
    ada.Command(AdjustResource(hero, "resolve", -2)) |> accepted |> ignore
    gm.Command(RecordRuling "The lantern is cursed.") |> accepted |> ignore
    let before = history s created.Room
    gm.Command EndSession |> accepted |> ignore
    // Archived: no play, but the record stays readable and findable.
    Assert.True((ada.Command(AdjustResource(hero, "resolve", 1))).IsRejected)
    Assert.True((gm.Command(roll Table)).IsRejected)
    Assert.Equal(Ended, (decode<RoomStatus> (gm.Send(HttpMethod.Get, gm.RoomPath "/status"))).State)
    Assert.NotEmpty(find ada "cursed")
    Assert.Equal(200, ada.Send(HttpMethod.Get, ada.RoomPath "/export").Status)
    // The GM's table list still shows it, as ended, and a name search finds it.
    let listed query =
        decode<RoomStatus list> (gm.Send(HttpMethod.Post, "/api/resumable", Codec.encode ({ Credentials = [ gm.Credential ]; Query = query }: Wire.Resumable)))
    Assert.Equal<RoomState list>([ Ended ], listed None |> List.map _.State)
    Assert.Equal(1, (listed (Some "NIGHT")).Length)
    Assert.Empty(listed (Some "no such table"))
    // A player cannot reopen it.
    Assert.True((ada.Command ReopenSession).IsRejected)

    gm.Command ReopenSession |> accepted |> ignore
    Assert.Equal(Paused, (decode<RoomStatus> (gm.Send(HttpMethod.Get, gm.RoomPath "/status"))).State)
    gm.Command ResumeSession |> accepted |> ignore
    ada.Command(AdjustResource(hero, "resolve", 1)) |> accepted |> ignore
    // Everything recorded before the archive is exactly as it was.
    let after = history s created.Room
    Assert.Equal<EventEnvelope list>(before, after |> List.truncate before.Length)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``search and export never reach beyond what the seat may read (AV-081, AV-060)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    ada.Command(AddNotebookEntry("my secret about the zephyr", NoteEntry, [])) |> accepted |> ignore
    gm.Command privateRoll |> accepted |> ignore
    Assert.NotEmpty(find ada "zephyr")
    Assert.Empty(find bo "zephyr")
    Assert.Empty(find gm "zephyr")
    Assert.Empty(find bo "Modifier")
    Assert.NotEmpty(find gm "Modifier")
    Assert.Equal(400, (bo.Send(HttpMethod.Get, bo.RoomPath "/search?q=")).Status)
    // Exports are the seat's own projection.
    let exported (d: Device) = d.Send(HttpMethod.Get, d.RoomPath "/export")
    Assert.Contains("zephyr", (exported ada).Body)
    Assert.DoesNotContain("zephyr", (exported bo).Body)
    Assert.DoesNotContain("\"Modifier\":37", (exported bo).Body)
    Assert.Contains("\"Modifier\":37", (exported gm).Body)
    let doc = decode<Wire.CampaignExport> (exported bo)
    Assert.Equal(1, doc.Version)
    // No credential, no export.
    use stranger = new Device(server)
    stranger.Room <- gm.Room
    Assert.Equal(401, (exported stranger).Status)
    Assert.Equal(401, (stranger.Send(HttpMethod.Get, stranger.RoomPath "/search?q=zephyr")).Status)
