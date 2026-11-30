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
    gm.Command(Shuffle(PileId "deck")) |> accepted |> ignore // hidden future deck
    let draw = CommandId(Guid.NewGuid())
    ada.Submit(draw, DrawCards(None, PileId "deck", 1)) |> ignore
    gm.Command privateRoll |> accepted |> ignore

    // Bo reads through every path he has.
    bo.Events Sequence.zero |> ignore
    bo.Events(Sequence 3L, 1) |> ignore
    let snapshot = bo.Send(HttpMethod.Get, bo.RoomPath "/snapshot")
    bo.Send(HttpMethod.Get, bo.RoomPath "/status") |> ignore
    let othersOutcome = bo.Outcome draw
    Assert.Equal(404, othersOutcome.Status)

    for body in bo.Traffic do
        Assert.DoesNotContain("ace-of-knives", body) // the card definition behind every face
        Assert.DoesNotContain("deck-copy", body) // copy ids in the hidden pile and Ada's hand
        Assert.DoesNotContain("\"Modifier\":37", body) // the GM-only roll

    // Bo still learns that the sequence advanced, so his cursor stays gap-free.
    let view = (decode<Snapshot<ProjectedEvent list>> snapshot).View
    Assert.Equal<int64 list>([ 1L .. int64 view.Length ], view |> List.map (fun e -> Sequence.value e.Sequence))
    Assert.Contains(view, fun e -> e.CausedBy = draw && e.Event.IsNone && e.Audience.IsNone)

    // The owner and the GM see exactly what is theirs.
    let adaSees = (decode<CatchUpResponse> (ada.Events Sequence.zero)).Events

    Assert.Contains(adaSees, fun e ->
        match e.Event with
        | Some(CardMoved(copy, _, InHand seat)) -> seat = ada.Seat && copy.Definition = CardDefinitionId "ace-of-knives"
        | _ -> false)

    Assert.DoesNotContain(String.concat "" ada.Traffic, "\"Modifier\":37")
    Assert.Contains("\"Modifier\":37", (gm.Events Sequence.zero).Body)
    // Future deck order is ServerOnly: not even the GM receives it.
    Assert.Equal<int>(0, (decode<CatchUpResponse> (gm.Events Sequence.zero)).Events |> List.filter (fun e -> e.Event |> Option.exists (function CardMoved(_, _, InPile _) -> true | _ -> false)) |> List.length)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a fault carries no gameplay content to the device or the log (AV-157, AV-078)`` (backend: Backend) =
    use s = stores backend

    let broken (store: EventStore) =
        { store with
            ReadAfter =
                fun room after ->
                    async {
                        let! events = store.ReadAfter room after

                        if events |> List.exists (fun e -> e.Event.IsCardMoved) then
                            return raise (InvalidOperationException "deck-copy-1 is the Ace of Knives")
                        else
                            return events
                    } }

    use server = new Server(s, broken)
    let gm, players, _ = table server [ "Ada" ]
    gm.Command(Shuffle(PileId "deck")) |> accepted |> ignore
    let reply = players[0].Events Sequence.zero
    // A programming defect stays fail-loud (500), but anonymous.
    Assert.Equal(500, reply.Status)
    Assert.Contains(Faults.Unexpected, reply.Body)
    Assert.DoesNotContain("Ace of Knives", reply.Body)
    Assert.DoesNotContain(server.Logs, fun line -> line.Contains "Ace of Knives")
