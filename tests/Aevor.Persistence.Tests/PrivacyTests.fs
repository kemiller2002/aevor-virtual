/// The private-information scenario (AV-060, AV-061, AV-063; FIRST-PLAYABLE
/// M7): every body another seat receives — live catch-up, reconnect
/// snapshot, history, outcomes, status — is inspected for content it may not
/// see: another seat's card face, a GM-only roll, future deck contents.
module Aevor.Persistence.Tests.PrivacyTests

open System
open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private privateRoll =
    RollDice
        { Expression = { Groups = [ { Count = 1; Sides = 20 } ]; Modifier = 37; Operation = None }
          Audience = GameMasters
          ManualFaces = None }

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``another seat's traffic, snapshot and history carry no private content (AV-061)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    let draw = CommandId(Guid.NewGuid())
    Assert.Equal(200, (ada.Submit(draw, TestRules.personalDraw)).Status)
    gm.Command privateRoll |> accepted |> ignore

    // Bo reads through every path he has.
    bo.Events Sequence.zero |> ignore
    bo.Events(Sequence 3L, 1) |> ignore
    let snapshot = bo.Send(HttpMethod.Get, bo.RoomPath "/snapshot")
    bo.Send(HttpMethod.Get, bo.RoomPath "/status") |> ignore
    let othersOutcome = bo.Outcome draw
    Assert.Equal(404, othersOutcome.Status)

    for body in bo.Traffic do
        Assert.DoesNotContain("universal-", body) // the card definitions behind every face
        Assert.DoesNotContain("personal:", body) // copy ids in Ada's deck and hand
        Assert.DoesNotContain("\"Modifier\":37", body) // the GM-only roll

    // Bo still learns that the sequence advanced, so his cursor stays gap-free.
    let view = (decode<Snapshot<ProjectedEvent list>> snapshot).View
    Assert.Equal<int64 list>([ 1L .. int64 view.Length ], view |> List.map (fun e -> Sequence.value e.Sequence))
    Assert.Contains(view, fun e -> e.CausedBy = draw && e.Event.IsNone && e.Audience.IsNone)

    // The owner and the GM see exactly what is theirs.
    let adaSees = (decode<CatchUpResponse> (ada.Events Sequence.zero)).Events

    Assert.Contains(adaSees, fun e ->
        match e.Event with
        | Some(CardMoved(copy, _, InHand seat)) -> seat = ada.Seat && (let (CardDefinitionId d) = copy.Definition in d.StartsWith "universal-")
        | _ -> false)

    Assert.DoesNotContain(String.concat "" ada.Traffic, "\"Modifier\":37")
    Assert.Contains("\"Modifier\":37", (gm.Events Sequence.zero).Body)
    // Future deck order is ServerOnly: not even the GM receives it.
    let gmSees = (decode<CatchUpResponse> (gm.Events Sequence.zero)).Events

    Assert.DoesNotContain(gmSees, fun e ->
        match e.Event with
        | Some(DecksPrepared _ | PileOrderSet _) -> true
        | _ -> false)

    Assert.Contains(gmSees, fun e -> e.Event.IsNone) // the deck preparation, as a bare sequence

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a fault carries no gameplay content to the device or the log (AV-157, AV-078)`` (backend: Backend) =
    use s = stores backend

    let broken (store: EventStore) =
        { store with
            ReadAfter =
                fun room after ->
                    async {
                        let! events = store.ReadAfter room after

                        if events |> List.exists (fun e -> e.Event.IsDecksPrepared) then
                            return raise (InvalidOperationException "deck-copy-1 is the Ace of Knives")
                        else
                            return events
                    } }

    use server = new Server(s, broken)
    let gm, players, _ = table server [ "Ada" ]
    let reply = players[0].Events Sequence.zero
    // A programming defect stays fail-loud (500), but anonymous.
    Assert.Equal(500, reply.Status)
    Assert.Contains(Faults.Unexpected, reply.Body)
    Assert.DoesNotContain("Ace of Knives", reply.Body)
    Assert.DoesNotContain(server.Logs, fun line -> line.Contains "Ace of Knives")

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``operational metrics count outcomes and refusals without naming rooms, seats or content (AV-078)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada" ]
    let ada = players[0]
    ada.Command TestRules.personalDraw |> accepted |> ignore
    ada.Command PauseSession |> ignore // refused: not a GM
    use stranger = new Device(server)
    stranger.Room <- created.Room
    stranger.Credential <- "not-a-credential"
    stranger.Events Sequence.zero |> ignore
    let reply = gm.Send(HttpMethod.Get, "/api/metrics")
    let metrics = decode<Map<string, int64>> reply
    Assert.True(metrics["command accepted"] >= 2L)
    Assert.Equal(1L, metrics[$"command rejected {RejectionCode.notAuthorized}"])
    Assert.Equal(1L, metrics["access refused stale-credential"])
    Assert.Equal(1L, metrics["room created"])
    let (RoomId room) = created.Room
    let (SeatId seat) = ada.Seat

    for forbidden in [ room; seat; "Ada"; "universal-"; "personal:"; gm.Credential ] do
        Assert.DoesNotContain(forbidden, reply.Body)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a private break request is seen by all but its issuer is known only to the requester (AV-136)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    ada.Command RequestBreak |> accepted |> ignore

    let breakFor (device: Device) =
        (decode<CatchUpResponse> (device.Events Sequence.zero)).Events
        |> List.filter (fun e -> e.Event = Some BreakRequested)
        |> List.exactlyOne

    Assert.Equal(None, (breakFor bo).Issuer)
    Assert.Equal(None, (breakFor gm).Issuer)
    Assert.Equal(Some ada.Seat, (breakFor ada).Issuer)
    // The snapshot and history path hides it too.
    let snapshot = decode<Snapshot<ProjectedEvent list>> (bo.Send(HttpMethod.Get, bo.RoomPath "/snapshot"))
    Assert.DoesNotContain(snapshot.View, fun e -> e.Event = Some BreakRequested && e.Issuer.IsSome)
