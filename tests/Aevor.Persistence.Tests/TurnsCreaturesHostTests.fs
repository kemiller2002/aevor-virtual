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
    let wolf = created gm (function CreatureAdded(id, _, _) -> Some id | _ -> None)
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
            | CreatureAdded _
            | GroupFormed _
            | TurnOrderSet _
            | TurnStarted _
            | TurnEnded _ -> true
            | _ -> false

        let fresh = lines |> List.filter (fun e -> isNew e.Event.Value)
        Assert.Equal(6, fresh.Length)
        Assert.All(fresh, fun e -> Assert.Equal(Some Table, e.Audience))
        Assert.Contains(fresh, fun e -> e.Event = Some(TurnEnded(encounter, wolf, Some "The wolf circles.", false)))
