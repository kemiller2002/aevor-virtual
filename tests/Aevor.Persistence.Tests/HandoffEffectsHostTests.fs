/// Injuries, resource values and consequences through the real host, over both
/// stores (AV-042; DF-AEVOR-2026-0017 v1.1.0): the preview is what is
/// recorded, the next room applies the package's policy once, and a retried
/// request grants nothing twice.
module Aevor.Persistence.Tests.HandoffEffectsHostTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private run a = Async.RunSynchronously a
let private state (s: Stores) room = Checkpoints.load Checkpoints.none s.Events room |> run

let private carryingTable (server: Server) =
    let gm = new Device(server)

    let reply =
        gm.Send(HttpMethod.Post, "/api/rooms", Codec.encode ({ Name = "Night one"; Rules = Some TestRules.carryingRevision; DisplayName = None }: Wire.CreateRoom))

    let created = decode<Wire.RoomCreated> reply
    gm.Room <- created.Room
    gm.Seat <- created.Seat
    gm.Credential <- created.Credential
    let ada = new Device(server)
    join ada created.Room created.Invite "Ada"
    gm.Command StartSession |> accepted |> ignore
    gm, ada, created

let private preview (gm: Device) (entity: EntityId) =
    let (EntityId e) = entity
    gm.Send(HttpMethod.Get, gm.RoomPath $"/handoff-preview?characters={e}")

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``the preview shows what the commit records, and the next room applies it once, retry or not (AV-042)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada, created = carryingTable server
    let hero = character ada
    gm.Command(SetCondition(hero, "wounded", true, Lasting)) |> accepted |> ignore
    gm.Command(AdjustResource(hero, "resolve", -2)) |> accepted |> ignore
    gm.Command(RaiseChoice(UnresolvedOutcome, "The ferryman remembers.", None, None)) |> accepted |> ignore
    // Before confirming: the effective handoff, for a game master only.
    Assert.Equal(403, (preview ada hero).Status)
    let shown = decode<HandoffPreview> (preview gm hero)
    let effects = Option.get shown.Effects
    Assert.Equal(3, (effects.Characters.Head.Resources |> List.find (fun r -> r.Resource = "resolve")).After)
    gm.Command(CommitHandoff [ hero ]) |> accepted |> ignore
    let recorded = (state s created.Room).HandoffEffects |> Map.toList |> List.exactlyOne |> snd
    Assert.Equal({ effects with Handoff = recorded.Handoff }, recorded)
    // Start the next room, then the same request again after a lost answer.
    let handoff = recorded.Handoff
    let (HandoffId h) = handoff
    let start () = gm.Send(HttpMethod.Post, gm.RoomPath $"/handoffs/{h}/room", Codec.encode ({ Name = "Night two"; Rules = Some TestRules.carryingRevision; DisplayName = None }: Wire.CreateRoom))
    let first = decode<Wire.RoomFromHandoff> (start ())
    let again = decode<Wire.RoomFromHandoff> (start ())
    Assert.Equal(first.Room, again.Room)
    let next = state s first.Room
    Assert.Equal(Some handoff, next.EffectsApplied)
    Assert.Equal(Lasting, next.Characters[hero].Conditions["wounded"])
    Assert.Equal(3, next.Characters[hero].Resources["resolve"])
    Assert.Equal<(string * (EntityId * string)) list>([ $"inj:{let (EntityId e) = hero in e}:wounded", (hero, "wounded") ], next.CarriedInjuries |> Map.toList)
    let applied = s.Events.ReadAfter first.Room Sequence.zero |> run |> List.filter (fun e -> match e.Event with HandoffEffectsApplied _ -> true | _ -> false)
    Assert.Single applied |> ignore
    let raised = next.Choices.Values |> Seq.filter (fun c -> c.Text = "The ferryman remembers.") |> Seq.length
    Assert.Equal(1, raised)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``applying effects is a host-only command no seat can send (AV-042, AV-060)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada, created = carryingTable server
    let hero = character ada
    gm.Command(CommitHandoff [ hero ]) |> accepted |> ignore
    let effects = (state s created.Room).HandoffEffects |> Map.toList |> List.exactlyOne |> snd

    for device in [ gm; ada ] do
        match device.Command(ApplyHandoffEffects effects) with
        | Rejected r -> Assert.Equal(RejectionCode.notAuthorized, r.Code)
        | Accepted _ -> failwith "a host-only command was accepted from a seat"

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``the shipped starter revision 5 carries an injury, Resolve and a consequence into the next room once (AV-042)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let r5 = Aevor.Rules.Presets.starterR5.Revision
    let gm = new Device(server)
    let created = decode<Wire.RoomCreated> (gm.Send(HttpMethod.Post, "/api/rooms", Codec.encode ({ Name = "Night one"; Rules = Some r5; DisplayName = None }: Wire.CreateRoom)))
    gm.Room <- created.Room
    gm.Seat <- created.Seat
    gm.Credential <- created.Credential
    gm.Command StartSession |> accepted |> ignore
    gm.Command(AddCharacter("Mara", None)) |> accepted |> ignore
    let hero = (state s created.Room).Characters.Keys |> Seq.exactlyOne
    gm.Command(SetCondition(hero, "wounded", true, Lasting)) |> accepted |> ignore
    gm.Command(AdjustResource(hero, "resolve", -2)) |> accepted |> ignore
    gm.Command(RaiseChoice(UnresolvedOutcome, "The ferryman remembers.", None, None)) |> accepted |> ignore
    gm.Command(CommitHandoff [ hero ]) |> accepted |> ignore
    let (HandoffId h) = (state s created.Room).HandoffEffects |> Map.toList |> List.exactlyOne |> fst
    let start () = gm.Send(HttpMethod.Post, gm.RoomPath $"/handoffs/{h}/room", Codec.encode ({ Name = "Night two"; Rules = Some r5; DisplayName = None }: Wire.CreateRoom))
    let first = decode<Wire.RoomFromHandoff> (start ())
    let again = decode<Wire.RoomFromHandoff> (start ())
    Assert.Equal(first.Room, again.Room)
    let next = state s first.Room
    Assert.Equal(Lasting, next.Characters[hero].Conditions["wounded"])
    Assert.Equal(3, next.Characters[hero].Resources["resolve"])
    Assert.Equal(1, next.Choices.Values |> Seq.filter (fun c -> c.Text = "The ferryman remembers.") |> Seq.length)
    Assert.True next.EffectsApplied.IsSome
