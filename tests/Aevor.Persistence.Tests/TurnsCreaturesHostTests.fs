/// Turns, creatures and groups through the session host and both stores
/// (AV-037, AV-038): every new event reaches exactly its audience, and a
/// turn refusal reaches the device that acted out of turn.
module Aevor.Persistence.Tests.TurnsCreaturesHostTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Server
open Aevor.Tests
open Aevor.Persistence.Tests.Harness

let private seen (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events |> List.filter (fun e -> e.Event.IsSome)

let private refused (outcome: CommandOutcome) =
    match outcome with
    | Rejected r -> r.Code = RejectionCode.notAuthorized
    | Accepted _ -> false

let private created (device: Device) f =
    seen device |> List.pick (fun e -> e.Event |> Option.bind f)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``initiative, creatures and groups reach every seat as Table events (AV-037, AV-038)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    use gm = new Device(server)
    // Written by hand so the body suits the host with or without DisplayName.
    let body = $"""{{"Name":"Ambush","Rules":{Codec.encode TestRules.initiativeRevision}}}"""
    let room = decode<Wire.RoomCreated> (gm.Send(HttpMethod.Post, "/api/rooms", body))
    gm.Room <- room.Room
    gm.Seat <- room.Seat
    gm.Credential <- room.Credential
    use ada = new Device(server)
    join ada room.Room room.Invite "Ada"
    gm.Command StartSession |> accepted |> ignore
    let mara = character ada
    gm.Command(AddCreature("Wolf", [ "bite" ])) |> accepted |> ignore
    let wolf = created gm (function CreatureIntroduced(id, _) -> Some id | _ -> None)
    gm.Command(FormGroup("Pack", [ wolf ], [ "resolve" ])) |> accepted |> ignore
    gm.Command(StartEncounter "Ambush") |> accepted |> ignore
    let encounter = created gm (function EncounterStarted(id, _) -> Some id | _ -> None)
    gm.Command(SetTurnOrder(encounter, [ wolf; mara ])) |> accepted |> ignore

    // Ada acts out of turn and is told whose turn it is.
    match ada.Command(roll Table) with
    | Rejected r ->
        Assert.Equal("AEVOR.TURN.NOT_YOUR_TURN", r.Code)
        Assert.Contains("Wolf", r.Explanation)
    | Accepted _ -> failwith "accepted"

    gm.Command(EndTurn(encounter, Some "The wolf circles.")) |> accepted |> ignore
    ada.Command(roll Table) |> accepted |> ignore

    for device in [ gm; ada ] do
        let lines = seen device

        let isNew (e: RoomEvent) =
            match e with
            | CreatureIntroduced _
            | GroupFormed _
            | TurnOrderSet _
            | TurnStarted _
            | TurnEnded _ -> true
            | _ -> false

        let fresh = lines |> List.filter (fun e -> isNew e.Event.Value)
        Assert.Equal(6, fresh.Length)
        Assert.All(fresh, fun e -> Assert.Equal(Some Table, e.Audience))
        Assert.Contains(fresh, fun e -> e.Event = Some(TurnEnded(encounter, wolf, Some "The wolf circles.", false)))

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a creature's capabilities reach a player only once revealed; group ending reaches everyone (AV-038, AV-061, DF-AEVOR-2026-0020)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    use gm = new Device(server)
    let body = $"""{{"Name":"Ambush","Rules":{Codec.encode TestRules.initiativeRevision}}}"""
    let room = decode<Wire.RoomCreated> (gm.Send(HttpMethod.Post, "/api/rooms", body))
    gm.Room <- room.Room
    gm.Seat <- room.Seat
    gm.Credential <- room.Credential
    use ada = new Device(server)
    join ada room.Room room.Invite "Ada"
    gm.Command StartSession |> accepted |> ignore
    gm.Command(AddCreature("Wolf", [ "bite" ])) |> accepted |> ignore
    let wolf = created gm (function CreatureIntroduced(id, _) -> Some id | _ -> None)

    let capabilitiesIn (device: Device) =
        seen device
        |> List.collect (fun e ->
            match e.Event with
            | Some(CreatureCapabilitiesSet(_, defs)) -> defs |> List.map _.Id
            | Some(CapabilityRevealed(_, d)) -> [ d.Id ]
            | Some(CreatureAdded(_, _, defs)) -> defs |> List.map _.Id
            | _ -> [])

    // The game master holds both; the player holds none and sees only that the sequence advanced.
    Assert.Equal<string list>([ "bite" ], capabilitiesIn gm)
    Assert.Empty(capabilitiesIn ada)
    Assert.Contains(seen ada, fun e -> e.Event = Some(CreatureIntroduced(wolf, "Wolf")))

    Assert.True(refused (ada.Command(RevealCapability(wolf, "bite"))))
    gm.Command(RevealCapability(wolf, "bite")) |> accepted |> ignore
    Assert.Equal<string list>([ "bite" ], capabilitiesIn ada)
    Assert.Empty(capabilitiesIn ada |> List.filter ((<>) "bite"))

    gm.Command(FormGroup("Pack", [ wolf ], [])) |> accepted |> ignore
    let pack = created gm (function GroupFormed(id, _, _, _) -> Some id | _ -> None)
    Assert.True(refused (ada.Command(DisbandGroup pack)))
    gm.Command(DisbandGroup pack) |> accepted |> ignore

    for device in [ gm; ada ] do
        let ended = seen device |> List.find (fun e -> e.Event = Some(GroupDisbanded pack))
        Assert.Equal(Some Table, ended.Audience)
