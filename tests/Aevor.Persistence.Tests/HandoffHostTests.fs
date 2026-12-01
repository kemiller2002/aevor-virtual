/// The campaign handoff through the real host, over both stores (AV-042;
/// DF-AEVOR-2026-0017): a handoff is confirmed in room N, starts room N+1
/// exactly once however often the request is retried, never reaches a fork or
/// an unrelated room, and its claim and initialization are not commands any
/// seat can send.
module Aevor.Persistence.Tests.HandoffHostTests

open System.Net.Http
open System.Threading.Tasks
open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Server
open Aevor.Persistence.Tests.Harness
open Aevor.Tests

let private run a = Async.RunSynchronously a
let private lantern = CardDefinitionId "universal-1"
let private state (s: Stores) room = Checkpoints.load Checkpoints.none s.Events room |> run

let private startFrom (gm: Device) (handoff: HandoffId) (name: string) =
    let (HandoffId h) = handoff
    gm.Send(HttpMethod.Post, gm.RoomPath $"/handoffs/{h}/room", Codec.encode ({ Name = name; Rules = Some rules; DisplayName = None }: Wire.CreateRoom))

/// A table where Ada's character holds a lantern and the GM confirmed a handoff of it.
let private confirmed (server: Server) (s: Stores) =
    let gm, players, created = table server [ "Ada" ]
    let ada = players[0]
    let hero = character ada
    gm.Command(ChangePossession(hero, lantern, true)) |> accepted |> ignore
    gm.Command(CommitHandoff [ hero ]) |> accepted |> ignore
    let handoff = (state s created.Room).Handoffs.Keys |> Seq.exactlyOne
    gm, ada, hero, created, handoff

let private device (server: Server) (started: Wire.RoomFromHandoff) =
    let d = new Device(server)
    d.Room <- started.Room
    d.Seat <- started.Seat
    d.Credential <- started.Credential
    d

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``no seat, game master or player, can send a handoff claim or an initialization over the command endpoint (AV-042, AV-060)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada, hero, created, handoff = confirmed server s
    let handoffRecord = (state s created.Room).Handoffs[handoff].Handoff

    for device in [ gm; ada ] do
        for command in [ ClaimHandoff(handoff, RoomId "elsewhere"); InitializeFromHandoff handoffRecord ] do
            match device.Command command with
            | Rejected r -> Assert.Equal(RejectionCode.notAuthorized, r.Code)
            | Accepted _ -> failwith "a host-only command was accepted from a seat"

    // Nothing was claimed and the room never started from a handoff.
    Assert.Equal(None, (state s created.Room).Handoffs[handoff].ClaimedBy)
    Assert.Equal(None, (state s created.Room).InitializedFrom)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``creating the next room names the handoff, restores its items once, and a retry after a lost acknowledgement finds the same room (AV-042)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada, hero, created, handoff = confirmed server s
    // A player cannot start the room.
    Assert.Equal(403, (startFrom ada handoff "Night two").Status)
    Assert.Equal(404, (startFrom gm (HandoffId "unknown") "Night two").Status)
    let first = startFrom gm handoff "Night two"
    Assert.Equal(201, first.Status)
    let started = decode<Wire.RoomFromHandoff> first
    Assert.False started.Retried
    Assert.Equal(CampaignId(let (RoomId r) = created.Room in r), started.Campaign)
    // The acknowledgement was lost: the same request again.
    let again = startFrom gm handoff "Night two"
    Assert.Equal(200, again.Status)
    let retry = decode<Wire.RoomFromHandoff> again
    Assert.True retry.Retried
    Assert.Equal(started.Room, retry.Room)
    Assert.Equal(started.Seat, retry.Seat)
    let next = state s started.Room
    Assert.Equal(Some(handoff, created.Room), next.InitializedFrom)
    Assert.Equal(1, next.Items.Count)
    Assert.Empty(ItemLedger.audit next.Items)
    let item = next.Items.Values |> Seq.exactlyOne
    Assert.Equal(1, item.Issued)
    Assert.Equal(1, ItemLedger.heldBy hero item)
    Assert.Equal(lantern, item.Definition)
    let initializations =
        s.Events.ReadAfter started.Room Sequence.zero |> run |> List.filter (fun e -> match e.Event with RoomInitializedFromHandoff _ -> true | _ -> false)
    Assert.Single initializations |> ignore
    // Every seat's view learns the continuing character by the same id, as for any added character.
    let announced =
        s.Events.ReadAfter started.Room Sequence.zero |> run |> List.choose (fun e -> match e.Event with CharacterAdded(id, _, None) -> Some id | _ -> None)
    Assert.Equal<EntityId list>([ hero ], announced)
    // The source room records the one claim, for that room only.
    Assert.Equal(Some started.Room, (state s created.Room).Handoffs[handoff].ClaimedBy)
    // The new room is playable by its own game master with the credential it was given.
    use nextGm = device server started
    Assert.Equal(200, (nextGm.Events Sequence.zero).Status)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``two requests racing for one handoff start one room, never two (AV-042)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, _, _, created, handoff = confirmed server s
    use other = new Device(server)
    other.Room <- gm.Room
    other.Seat <- gm.Seat
    other.Credential <- gm.Credential

    let replies =
        [ Task.Run(fun () -> startFrom gm handoff "Night two"); Task.Run(fun () -> startFrom other handoff "Night two") ]
        |> Task.WhenAll
        |> fun t -> t.Result

    let rooms =
        replies
        |> Array.filter (fun r -> r.Status < 300)
        |> Array.map (fun r -> (decode<Wire.RoomFromHandoff> r).Room)
        |> Array.distinct

    Assert.Equal(1, rooms.Length)
    Assert.Equal(Some rooms[0], (state s created.Room).Handoffs[handoff].ClaimedBy)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``a fresh room outside the campaign holds nothing and cannot consume the handoff (AV-042)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let _, _, _, _, handoff = confirmed server s
    use other = new Device(server)
    let outside = createRoom other
    Assert.Empty((state s outside.Room).Items)
    Assert.Equal(None, (state s outside.Room).Campaign)
    // It has no such handoff of its own to name.
    Assert.Equal(404, (startFrom other handoff "Stolen").Status)

[<Fact>]
let ``a fork neither commits a handoff nor starts a room from one, and cannot consume the continuing campaign's (AV-149, AV-150, AV-042)`` () =
    match Postgres.connection with
    | None -> Assert.False(Postgres.required, "AEVOR_REQUIRE_POSTGRES is set but AEVOR_TEST_DATABASE is not")
    | Some _ ->
        use s = stores Postgres
        use server = new Server(s)
        let gm, _, hero, created, handoff = confirmed server s
        let boundary = (state s created.Room).Sequence
        let forked = decode<Wire.RoomForked> (gm.Send(HttpMethod.Post, gm.RoomPath "/forks", Codec.encode ({ At = boundary; Change = "Try it"; Rules = None }: Wire.Fork)))
        use forkGm = new Device(server)
        forkGm.Room <- forked.Room
        forkGm.Seat <- forked.Seat
        forkGm.Credential <- forked.Credential
        // The fork inherited the parent's committed handoff in its history, but may neither commit nor consume.
        match forkGm.Command(CommitHandoff [ hero ]) with
        | Rejected r -> Assert.Equal(RejectionCode.handoffUnavailable, r.Code)
        | Accepted _ -> failwith "a fork committed a handoff"
        Assert.Equal(422, (startFrom forkGm handoff "From a fork").Status)
        Assert.Equal(None, (state s created.Room).Handoffs[handoff].ClaimedBy)
        // The continuing campaign still can.
        Assert.Equal(201, (startFrom gm handoff "Night two").Status)
