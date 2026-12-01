/// Observer, co-GM and temporary character control through explicit grants,
/// over HTTP (AV-007): each grant changes what a seat may do and see, and none
/// leaks another seat's private information.
module Aevor.Persistence.Tests.GrantTests

open System
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private privateRoll =
    RollDice
        { Expression = { Groups = [ { Count = 1; Sides = 20 } ]; Modifier = 37; Operation = None }
          Audience = GameMasters
          ManualFaces = None; Preset = None }

let private events (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events

/// What a seat sees of each sequence: the whole event or nothing.
let private visible (device: Device) =
    events device |> List.map (fun e -> Sequence.value e.Sequence, e.Event.IsSome)

let private refusedWith (code: string) (outcome: CommandOutcome) =
    match outcome with
    | Rejected r -> Assert.Equal(code, r.Code)
    | Accepted _ -> failwith "expected a refusal"

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``an observer grant watches the table and sees nothing private (AV-007)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada"; "Watcher" ]
    let ada, watcher = players[0], players[1]
    ada.Command TestRules.personalDraw |> accepted |> ignore
    gm.Command privateRoll |> accepted |> ignore
    gm.Command(roll Table) |> accepted |> ignore
    // Only the GM grants it; a player cannot promote themselves.
    refusedWith RejectionCode.notAuthorized (watcher.Command(GrantRole(watcher.Seat, Observer)))
    gm.Command(GrantRole(watcher.Seat, Observer)) |> accepted |> ignore
    gm.Command(RevokeRole(watcher.Seat, Player)) |> accepted |> ignore

    // The watcher sees the shared table, and only the shared table.
    let seen = events watcher
    Assert.Contains(seen, fun e -> e.Event.IsSome && e.Event.Value.IsDiceRolled)
    Assert.DoesNotContain(String.concat "" watcher.Traffic, "\"Modifier\":37")
    Assert.DoesNotContain(String.concat "" watcher.Traffic, "personal:")
    Assert.DoesNotContain(String.concat "" watcher.Traffic, "universal-")
    Assert.Contains(seen, fun e -> e.Event.IsNone) // the sequences it may not read stay bare
    // A snapshot and the replay are no wider than the live feed.
    watcher.Send(System.Net.Http.HttpMethod.Get, watcher.RoomPath "/snapshot") |> ignore
    watcher.Send(System.Net.Http.HttpMethod.Get, watcher.RoomPath "/replay") |> ignore
    Assert.DoesNotContain(String.concat "" watcher.Traffic, "\"Modifier\":37")
    Assert.DoesNotContain(String.concat "" watcher.Traffic, "personal:")
    // It cannot act on the table, but can still ask for a break or leave.
    refusedWith RejectionCode.notAuthorized (watcher.Command(roll Table))
    refusedWith RejectionCode.notAuthorized (watcher.Command TestRules.personalDraw)
    refusedWith RejectionCode.notAuthorized (watcher.Command(AddCharacter("Hero", Some watcher.Seat)))
    refusedWith RejectionCode.notAuthorized (watcher.Command(GrantRole(watcher.Seat, CoGameMaster)))
    Assert.Equal(403, watcher.Send(System.Net.Http.HttpMethod.Post, watcher.RoomPath "/invites").Status)
    watcher.Command(AddNotebookEntry("who is that?", NoteEntry, [])) |> accepted |> ignore
    // Ada's view is untouched by the grant.
    Assert.Contains(events ada, fun e -> match e.Event with Some(CardMoved(_, _, InHand seat)) -> seat = ada.Seat | _ -> false)
    Assert.Equal(created.Room, watcher.Room)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a co-GM sees what a GM sees, no more, and loses it on revocation (AV-007)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    ada.Command TestRules.personalDraw |> accepted |> ignore
    gm.Command privateRoll |> accepted |> ignore
    Assert.DoesNotContain("\"Modifier\":37", String.concat "" bo.Traffic)
    // Before the grant Bo reads neither the roll nor Ada's draw; he has no GM tools.
    let before = visible bo
    Assert.Equal(403, bo.Send(System.Net.Http.HttpMethod.Post, bo.RoomPath "/invites").Status)

    gm.Command(GrantRole(bo.Seat, CoGameMaster)) |> accepted |> ignore
    // The grant reveals exactly the game masters' audience: the GM's own view.
    Assert.Equal<(int64 * bool) list>(visible gm, visible bo)
    Assert.Contains("\"Modifier\":37", (bo.Events Sequence.zero).Body)
    let boView = events bo
    Assert.DoesNotContain(boView, fun e -> match e.Event with Some(DecksPrepared _ | PileOrderSet _) -> true | _ -> false)
    Assert.True(visible bo |> List.length > before.Length)
    // It carries the GM's table tools, but cannot reshape who is in charge.
    Assert.Equal(201, bo.Send(System.Net.Http.HttpMethod.Post, bo.RoomPath "/invites").Status)
    refusedWith RejectionCode.notAuthorized (bo.Command(GrantRole(bo.Seat, GameMaster)))
    refusedWith RejectionCode.notAuthorized (bo.Command(RemoveSeat gm.Seat))
    // Ada's personal draw is hers (and the GM's, by design); the grant adds nothing of hers beyond the GM's view.
    Assert.Equal<(int64 * bool) list>(visible gm, visible bo)

    gm.Command(RevokeRole(bo.Seat, CoGameMaster)) |> accepted |> ignore
    Assert.Equal<(int64 * bool) list>(before, visible bo |> List.truncate before.Length)
    let afterBody = (bo.Events Sequence.zero).Body
    Assert.DoesNotContain("\"Modifier\":37", afterBody)
    Assert.Equal(403, bo.Send(System.Net.Http.HttpMethod.Post, bo.RoomPath "/invites").Status)
    refusedWith RejectionCode.notAuthorized (bo.Command CloseAdmission)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``temporary control hands a character over and back, recorded, without exposing the lender's hand (AV-007)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, created = table server [ "Ada"; "Bo" ]
    let ada, bo = players[0], players[1]
    ada.Command TestRules.personalDraw |> accepted |> ignore
    let hero = character ada
    refusedWith RejectionCode.notAuthorized (bo.Command(AdjustResource(hero, "resolve", -1)))
    refusedWith RejectionCode.notAuthorized (ada.Command(ChangeController(hero, bo.Seat)))

    let lent = gm.Command(ChangeController(hero, bo.Seat)) |> accepted
    bo.Command(AdjustResource(hero, "resolve", -1)) |> accepted |> ignore
    refusedWith RejectionCode.notAuthorized (ada.Command(AdjustResource(hero, "resolve", -1)))
    // The borrower learns nothing of the lender's private hand.
    Assert.DoesNotContain("personal:", String.concat "" bo.Traffic)
    Assert.DoesNotContain("universal-", String.concat "" bo.Traffic)
    for e in events bo do
        Assert.True((match e.Event with Some(CardMoved(_, _, InHand seat)) -> seat <> ada.Seat | _ -> true))

    gm.Command(ChangeController(hero, ada.Seat)) |> accepted |> ignore
    ada.Command(AdjustResource(hero, "resolve", 1)) |> accepted |> ignore
    refusedWith RejectionCode.notAuthorized (bo.Command(AdjustResource(hero, "resolve", 1)))
    // Both transfers are in the history everyone shares, in order.
    let transfers =
        s.Events.ReadAfter created.Room Sequence.zero
        |> Async.RunSynchronously
        |> List.choose (fun e -> match e.Event with ControllerChanged(c, before, after) when c = hero -> Some(before, after) | _ -> None)

    Assert.Equal<(SeatId option * SeatId) list>([ Some ada.Seat, bo.Seat; Some bo.Seat, ada.Seat ], transfers)
    Assert.True(Sequence.value lent.First > 0L)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``game master duty transfers deliberately and a room never loses its last GM (AV-007)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, players, _ = table server [ "Ada" ]
    let ada = players[0]
    refusedWith RejectionCode.lastGameMaster (gm.Command(RevokeRole(gm.Seat, GameMaster)))
    refusedWith RejectionCode.lastGameMaster (gm.Command(RemoveSeat gm.Seat))
    gm.Command(GrantRole(ada.Seat, GameMaster)) |> accepted |> ignore
    gm.Command(RevokeRole(gm.Seat, GameMaster)) |> accepted |> ignore
    // The former GM is an ordinary seat; the new GM holds the keys.
    Assert.Equal(403, gm.Send(System.Net.Http.HttpMethod.Post, gm.RoomPath "/invites").Status)
    Assert.Equal(201, ada.Send(System.Net.Http.HttpMethod.Post, ada.RoomPath "/invites").Status)
    refusedWith RejectionCode.lastGameMaster (ada.Command(RevokeRole(ada.Seat, GameMaster)))
