/// A new room's rules revision (AV-001, AV-008, DF-AEVOR-2026-0014): omitted,
/// the server resolves the one starter default and records it; explicit, a
/// supported revision is honored; an unavailable default fails before any room
/// is committed; and a room created earlier keeps what it was pinned to.
module Aevor.Persistence.Tests.DefaultRulesTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Server
open Aevor.Persistence.Tests.Harness

let private pinned (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events
    |> List.pick (fun e -> match e.Event with Some(RoomCreated(_, rules, _)) -> Some rules | _ -> None)

let private create (gm: Device) (body: string) =
    let reply = gm.Send(HttpMethod.Post, "/api/rooms", body)

    if reply.Status = 201 then
        let created = decode<Wire.RoomCreated> reply
        gm.Room <- created.Room
        gm.Seat <- created.Seat
        gm.Credential <- created.Credential

    reply

let private served (device: Device) = decode<Wire.RoomRules> (device.Send(HttpMethod.Get, device.RoomPath "/rules"))

let private r1 = Presets.starterRevision

/// The configured default, from packages/manifest.json (decision 14).
let private defaultRevision =
    match PackageConfiguration.defaultStarter () with
    | Ok revision -> revision
    | Error problem -> failwith problem

[<Fact>]
let ``the default is starter revision 2, from the one setting`` () =
    Assert.Equal(Presets.starterR2.Revision, defaultRevision)
    Assert.Equal(2, defaultRevision.Revision)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-008 a direct request with no revision pins the starter default and persists it`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)

    for body in [ """{"Name":"Night one"}"""; """{"Name":"Night one","Rules":null,"DisplayName":null}"""; """{"Name":"Night one","DisplayName":"Mara"}""" ] do
        use gm = new Device(server)
        Assert.Equal(201, (create gm body).Status)
        Assert.Equal(defaultRevision, pinned gm)
        Assert.Equal(defaultRevision, (served gm).Package.Revision)
        Assert.True((served gm).Package.DegreeTables |> List.exists (fun t -> t.Id = "check"))

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-008 an explicit revision 1 request is honored, and so is an explicit revision 2`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)

    for revision in [ r1; Presets.starterR2.Revision ] do
        use gm = new Device(server)
        let body = $"""{{"Name":"Night one","Rules":{Codec.encode revision}}}"""
        Assert.Equal(201, (create gm body).Status)
        Assert.Equal(revision, pinned gm)
        Assert.Equal(revision, (served gm).Package.Revision)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-008 an unsupported explicit revision is refused with the supported ones named, and no room exists`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    use gm = new Device(server)
    let body = $"""{{"Name":"Night one","Rules":{{"Package":"aevor-starter","Revision":99}}}}"""
    let reply = create gm body
    Assert.Equal(400, reply.Status)
    Assert.Contains("revision 99", reply.Body)
    Assert.Contains("aevor-starter revision 2", reply.Body)
    Assert.DoesNotContain("Credential", reply.Body)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-008 when the default cannot be loaded creation fails with an actionable error before any room is committed`` (backend: Backend) =
    use s = stores backend
    let appends = ref 0

    let counting (store: Aevor.Session.EventStore) =
        { store with
            Append =
                fun room expected command events ->
                    appends.Value <- appends.Value + 1
                    store.Append room expected command events }

    use server = new Server(s, wrap = counting, available = (fun r -> r <> defaultRevision))
    use gm = new Device(server)
    let reply = create gm """{"Name":"Night one"}"""
    Assert.Equal(503, reply.Status)
    let problem = decode<Wire.Problem> reply
    Assert.Equal("rules-unavailable", problem.Code)
    Assert.Contains("revision 2", problem.Message)
    Assert.Contains("Choose a supported revision", problem.Message)
    Assert.DoesNotContain("Credential", reply.Body)

    // Nothing was committed, no seat or invite was issued, and an explicit supported revision still works.
    Assert.Equal(0, appends.Value)
    Assert.Equal(201, (create gm $"""{{"Name":"Night one","Rules":{Codec.encode r1}}}""").Status)
    Assert.Equal(1, appends.Value)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-008 a revision 1 room resumed after a restart keeps revision 1 while new rooms get revision 2`` (backend: Backend) =
    use s = stores backend

    let room, credential =
        use server = new Server(s)
        use gm = new Device(server)
        Assert.Equal(201, (create gm $"""{{"Name":"Old table","Rules":{Codec.encode r1}}}""").Status)
        gm.Command StartSession |> accepted |> ignore
        gm.Command PauseSession |> accepted |> ignore
        gm.Room, gm.Credential

    use server = new Server(s)
    use gm = new Device(server)
    gm.Room <- room
    gm.Credential <- credential
    gm.Command ResumeSession |> accepted |> ignore
    Assert.Equal(r1, pinned gm)
    Assert.Equal(r1, (served gm).Package.Revision)
    Assert.Empty((served gm).Package.DegreeTables)

    use fresh = new Device(server)
    Assert.Equal(201, (create fresh """{"Name":"New table"}""").Status)
    Assert.Equal(defaultRevision, pinned fresh)
    Assert.Equal(r1, pinned gm)

let private root =
    let rec up (dir: System.IO.DirectoryInfo) =
        if System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "App.slnx")) then dir.FullName else up dir.Parent

    up (System.IO.DirectoryInfo(System.AppContext.BaseDirectory))

[<Fact>]
let ``the configuration the host ships is packages/manifest.json, and it validates (decision 14)`` () =
    let file = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "packages", "manifest.json"))
    Assert.Equal(PackageManifest.parse file, PackageConfiguration.embedded ())
    Assert.Equal(Ok Presets.starterR2.Revision, PackageConfiguration.defaultStarter ())
    // Start-up refuses nothing about it today; a manifest that drifted would be reported by name.
    Assert.DoesNotContain(Settings.problems (fun _ -> ""), fun p -> p.Contains "packages/manifest.json")

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``the create page is offered every revision the host serves and the configured default (decision 14)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    use device = new Device(server)
    let reply = device.Send(HttpMethod.Get, "/api/starter-revisions")
    Assert.Equal(200, reply.Status)
    let offered = decode<Wire.StarterRevisions> reply
    Assert.Equal(Some defaultRevision, offered.Default)
    Assert.Equal<PackageRevision list>(Presets.builtIn |> List.map _.Revision, offered.Revisions |> List.map _.Revision)
    Assert.Contains(offered.Revisions, fun c -> c.Label.Contains "revision 4")

    // A revision the host cannot serve is not offered, and an unavailable default is reported as none.
    use limited = new Server(s, available = (fun r -> r.Revision <> 4 && r <> defaultRevision))
    use other = new Device(limited)
    let narrowed = decode<Wire.StarterRevisions> (other.Send(HttpMethod.Get, "/api/starter-revisions"))
    Assert.Equal(None, narrowed.Default)
    Assert.DoesNotContain(narrowed.Revisions, fun c -> c.Revision.Revision = 4)
