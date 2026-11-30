/// Seat credentials, invites, recovery and removal (AV-002..AV-005, AV-060).
module Aevor.Session.Tests.AccessTests

open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Session.Tests.Fixture

let private run a = Async.RunSynchronously a

[<Fact>]
let ``a credential is stored only as its hash and resolves to its seat (AV-003, AV-063)`` () =
    let store = InMemoryAccessStore.create ()
    let token = Access.issue store room ada 1 |> run
    Assert.True(token.Length >= 43)
    Assert.Equal(Some(access ada 1), Access.authenticate store token |> run)
    Assert.Equal(None, Access.authenticate store (token + "x") |> run)
    Assert.Equal(None, Access.authenticate store "" |> run)
    Assert.NotEqual<string>(token, Secret.hash token)

[<Fact>]
let ``an invite admits but a revoked invite does not (AV-003, AV-004)`` () =
    let store = InMemoryAccessStore.create ()
    let id, secret = Access.createInvite store room |> run
    Assert.True(Access.inviteValid store room secret |> run)
    Assert.False(Access.inviteValid store (RoomId "other") secret |> run)
    Assert.True(store.RevokeInvite room id |> run)
    Assert.False(Access.inviteValid store room secret |> run)

[<Fact>]
let ``recovery invalidates the old credential and the code works once (AV-005)`` () =
    let store = InMemoryAccessStore.create ()
    let old = Access.issue store room ada 1 |> run
    let code = Access.authorizeRecovery store room ada 2 |> run
    Assert.Equal(None, Access.authenticate store old |> run)
    Assert.False(Access.check store room ada 1 |> run)

    match Access.redeemRecovery store room code |> run with
    | Some(granted, token) ->
        Assert.Equal(access ada 2, granted)
        Assert.Equal(Some granted, Access.authenticate store token |> run)
        Assert.True(Access.check store room ada 2 |> run)
    | None -> failwith "not redeemed"

    Assert.Equal(None, Access.redeemRecovery store room code |> run)

[<Fact>]
let ``admission commands are refused on the seat command path`` () =
    let h = started ()

    match submit h (envelope ada (ClaimSeat "Ada again")) with
    | Rejected r -> Assert.Equal(RejectionCode.notAuthorized, r.Code)
    | Accepted _ -> failwith "accepted"

[<Fact>]
let ``a removed seat can neither act nor read (AV-004, AV-060)`` () =
    let h = started ()
    let before = events h |> List.length
    let removal = Pipeline.execute h.Deps (envelope gm (RemoveSeat bo)) |> run

    match removal with
    | Ok handled -> Assert.True(handled.Committed |> List.exists (fun e -> e.Event = SeatRemoved bo))
    | Error fault -> failwith (Faults.code fault)

    Assert.Equal<int>(before + 1, events h |> List.length)

    match submit h (envelope bo (roll Table)) with
    | Rejected r -> Assert.Equal(RejectionCode.notAuthorized, r.Code)
    | Accepted _ -> failwith "a removed seat acted"

    Assert.Equal(Error NotSeated, Reads.catchUp h.Checkpoints h.Store (access bo 1) Sequence.zero 50 |> run)
    Assert.Equal(Error NotSeated, Reads.snapshot h.Checkpoints h.Store (access bo 1) |> run |> Result.map ignore)
    Assert.True((Reads.catchUp h.Checkpoints h.Store (access ada 1) Sequence.zero 50 |> run).IsOk)
