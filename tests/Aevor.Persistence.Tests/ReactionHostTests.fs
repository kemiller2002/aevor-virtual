/// Reaction windows through the session host and both stores (AV-132,
/// AV-133): a GM closes a contested window with a linked ruling in one
/// command, the window resolves, and every seat receives the decision.
module Aevor.Persistence.Tests.ReactionHostTests

open System
open Xunit
open Aevor.Contracts
open Aevor.Persistence.Tests.Harness

let private all (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events |> List.choose _.Event

let private pick f (device: Device) = all device |> List.pick f

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a GM closes a contested window with a ruling and every seat sees the decision (AV-132, AV-133)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    gm.Command(TriggerDraws(OpeningDeal, "opening")) |> accepted |> ignore
    let hero = character ada
    ada.Command(roll Table) |> accepted |> ignore
    let subject = pick (function DiceRolled r -> Some r.Roll | _ -> None) gm
    gm.Command(OpenReactionWindow subject) |> accepted |> ignore
    let window = pick (function ReactionWindowOpened(w, _) -> Some w | _ -> None) gm

    let card =
        pick (function CardMoved(copy, _, InHand seat) when seat = bo.Seat -> Some copy.Id | _ -> None) bo

    // A spend and a card compete; the test package declares no priority.
    ada.Command(SubmitReaction(window, SpendResource(hero, "resolve", 1))) |> accepted |> ignore
    bo.Command(SubmitReaction(window, PlayCardReaction card)) |> accepted |> ignore
    gm.Command(RecordRuling "Bo's card lands first; Ada keeps her Resolve.") |> accepted |> ignore
    let ruling = pick (function RulingRecorded(r, _) -> Some r | _ -> None) gm

    // The wire form the client sends: the ruling id inside the close.
    let body = Codec.encode (CloseReactionWindow(window, Some ruling))
    Assert.Contains("\"kind\":\"CloseReactionWindow\"", body)
    gm.Command(CloseReactionWindow(window, Some ruling)) |> accepted |> ignore
    gm.Command(ResolveReactionWindow window) |> accepted |> ignore

    for device in [ gm; ada; bo ] do
        let seen = all device
        Assert.Contains(ReactionWindowClosed(window, Some ruling), seen)
        Assert.Contains(ReactionWindowResolved window, seen)
        Assert.Contains(seen, fun e -> match e with RulingRecorded(r, text) -> r = ruling && text.StartsWith "Bo's card" | _ -> false)
        // Both intentions are preserved for everyone at the table.
        Assert.Equal(2, seen |> List.filter (function ReactionSubmitted(w, _, _) -> w = window | _ -> false) |> List.length)

    // A late submission is refused with the ruling and a way to ask for review.
    match bo.Command(SubmitReaction(window, Pass)) with
    | Rejected r ->
        Assert.Equal(RejectionCode.windowClosed, r.Code)
        Assert.Contains("Bo's card lands first", r.Explanation)
        Assert.Contains("review", r.Explanation)
    | Accepted _ -> failwith "accepted"

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a close naming an unknown ruling is refused and the window stays open (AV-133)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada" ]
    players[0].Command(roll Table) |> accepted |> ignore
    let subject = pick (function DiceRolled r -> Some r.Roll | _ -> None) gm
    gm.Command(OpenReactionWindow subject) |> accepted |> ignore
    let window = pick (function ReactionWindowOpened(w, _) -> Some w | _ -> None) gm

    match gm.Command(CloseReactionWindow(window, Some(RulingId(Guid.NewGuid().ToString())))) with
    | Rejected r -> Assert.Equal(RejectionCode.invalidInput, r.Code)
    | Accepted _ -> failwith "accepted"

    Assert.DoesNotContain(all gm, fun e -> match e with ReactionWindowClosed _ -> true | _ -> false)
    players[0].Command(SubmitReaction(window, Pass)) |> accepted |> ignore
