module Aevor.Session.Tests.ProjectionTests

open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Session.Tests.Fixture

[<Fact>]
let ``a GM-only roll reaches the GM and only the sequence reaches players (AV-021, AV-061)`` () =
    let h = started ()

    match submit h (envelope gm (roll GameMasters)) with
    | Rejected r -> failwith r.Code
    | Accepted ack ->
        let stored = events h |> List.find (fun e -> e.Sequence = ack.Last)
        let forGm = Projection.project (viewer gm [ GameMaster ]) stored
        let forAda = Projection.project (viewer ada [ Player ]) stored
        Assert.True(forGm.Event.IsSome)
        Assert.True(forAda.Event.IsNone)
        Assert.Equal(ack.Last, forAda.Sequence)
        // The audience travels with the content it labels, never without it (AV-092).
        Assert.Equal(Some GameMasters, forGm.Audience)
        Assert.Equal(None, forAda.Audience)
        Assert.Equal(Some gm, forGm.Issuer)
        Assert.Equal(None, forAda.Issuer)
        // The event's id goes with its content (decision 15): a hidden event's id is as hidden as it.
        Assert.Equal(Some stored.EventId, forGm.EventId)
        Assert.Equal(None, forAda.EventId)

[<Fact>]
let ``a break request is visible to all but its issuer only to the requester (AV-136)`` () =
    let h = started ()

    match submit h (envelope ada RequestBreak) with
    | Rejected r -> failwith r.Code
    | Accepted ack ->
        let stored = events h |> List.find (fun e -> e.Sequence = ack.Last)
        let project v = Projection.project v stored
        Assert.Equal(Some BreakRequested, (project (viewer bo [ Player ])).Event)
        Assert.Equal(None, (project (viewer bo [ Player ])).Issuer)
        Assert.Equal(Some BreakRequested, (project (viewer gm [ GameMaster ])).Event)
        Assert.Equal(None, (project (viewer gm [ GameMaster ])).Issuer)
        Assert.Equal(Some ada, (project (viewer ada [ Player ])).Issuer)

[<Fact>]
let ``catch-up resumes strictly after the cursor and pages in order (AV-045)`` () =
    let h = started ()
    let all = events h
    let ada' = viewer ada [ Player ]
    let page = Projection.catchUp ada' { Room = room; After = Sequence 2L } 1 all
    Assert.Equal<int64 list>([ 3L ], page.Events |> List.map (fun e -> Sequence.value e.Sequence))
    let rest = Projection.catchUp ada' page.Next 100 all
    Assert.Equal<int64 list>([ 4L .. int64 all.Length ], rest.Events |> List.map (fun e -> Sequence.value e.Sequence))
    let none = Projection.catchUp ada' rest.Next 100 all
    Assert.Empty(none.Events)
    Assert.Equal(rest.Next, none.Next)

[<Fact>]
let ``a deck-list snapshot and a possession reach the owner and the GM and no other player (AV-042, AV-148, AV-061)`` () =
    let rev = { Package = PackageId "p"; Revision = 1 }
    let deck = [ { Card = CardDefinitionId "lantern"; Copies = 2 } ]
    let owner = SeatsAndGameMasters(set [ ada ])

    let stored (event: RoomEvent) =
        { Room = room
          Sequence = Sequence 9L
          EventId = EventId(System.Guid.NewGuid())
          CausedBy = CommandId(System.Guid.NewGuid())
          Issuer = ada
          RecordedAt = System.DateTimeOffset.UnixEpoch
          Audience = owner
          Event = event }

    for event in [ DeckListSnapshotted(EntityId "c1", "sharpen", 1, deck, deck, rev); PossessionChanged(EntityId "c1", CardDefinitionId "lantern", true) ] do
        let e = stored event
        Assert.True((Projection.project (viewer ada [ Player ]) e).Event.IsSome)
        Assert.True((Projection.project (viewer gm [ GameMaster ]) e).Event.IsSome)
        let other = Projection.project (viewer (SeatId "cy") [ Player ]) e
        Assert.True(other.Event.IsNone)
        Assert.Equal(None, other.Audience)
        Assert.DoesNotContain("lantern", Codec.encode other)

[<Fact>]
let ``a creature stored with its capabilities reaches a player without them and a game master with them (DF-AEVOR-2026-0020)`` () =
    let h = started ()
    let bite = { Id = "bite"; Label = "Bite"; Summary = "2 harm"; SuppressedBy = [] }
    let stored = { (events h |> List.head) with Audience = Table; Event = CreatureAdded(EntityId "wolf", "Wolf", [ bite ]) }
    let capabilities (p: ProjectedEvent) = match p.Event with Some(CreatureAdded(_, _, c)) -> c | _ -> failwith "no creature"
    Assert.Equal<CapabilityDefinition list>([ bite ], capabilities (Projection.project (viewer gm [ GameMaster ]) stored))
    Assert.Empty(capabilities (Projection.project (viewer ada [ Player ]) stored))

[<Fact>]
let ``a creature's capabilities are for game masters until revealed (AV-061, DF-AEVOR-2026-0020)`` () =
    let h = started ()
    let bite = { Id = "bite"; Label = "Bite"; Summary = "2 harm"; SuppressedBy = [] }
    let at audience event = { (events h |> List.head) with Audience = audience; Event = event }
    let hidden = at GameMasters (CreatureCapabilitiesSet(EntityId "wolf", [ bite ]))
    Assert.True((Projection.project (viewer gm [ GameMaster ]) hidden).Event.IsSome)
    Assert.True((Projection.project (viewer ada [ Player ]) hidden).Event.IsNone)
    Assert.True((Projection.project (viewer ada [ Player ]) (at Table (CapabilityRevealed(EntityId "wolf", bite)))).Event.IsSome)

let ``a scheduled and an applied deck change reach the owner and the GM and no other player (AV-148, AV-061)`` () =
    let rev = { Package = PackageId "p"; Revision = 1 }
    let owner = SeatsAndGameMasters(set [ ada ])
    let secret = CardDefinitionId "secret-lantern"
    let entry card copies : DeckEntry = { Card = card; Copies = copies }

    let stored (event: RoomEvent) =
        { Room = room
          Sequence = Sequence 9L
          EventId = EventId(System.Guid.NewGuid())
          CausedBy = CommandId(System.Guid.NewGuid())
          Issuer = ada
          RecordedAt = System.DateTimeOffset.UnixEpoch
          Audience = owner
          Event = event }

    for event in
        [ DeckChangeScheduled(EntityId "c1", "sharpen", 2, [ entry secret 1 ], [], rev)
          DeckChangeApplied(EntityId "c1", "sharpen", 2, NextSession, [ { Copy = { Id = CardCopyId "x#1"; Definition = secret }; Pile = PileId "x" } ], [], [], rev) ] do
        let e = stored event
        Assert.True((Projection.project (viewer ada [ Player ]) e).Event.IsSome)
        Assert.True((Projection.project (viewer gm [ GameMaster ]) e).Event.IsSome)
        let other = Projection.project (viewer (SeatId "cy") [ Player ]) e
        Assert.True(other.Event.IsNone)
        Assert.Equal(None, other.Audience)
        Assert.DoesNotContain("secret-lantern", Codec.encode other)

[<Fact>]
let ``an advancement request, decision and override reach the owner and the GM and no other player (AV-148, AV-061)`` () =
    let owner = SeatsAndGameMasters(set [ ada ])
    let choice = { Add = [ { Card = CardDefinitionId "secret-lantern"; Copies = 1 } ]; Remove = []; Swap = [] }

    let stored (event: RoomEvent) =
        { Room = room
          Sequence = Sequence 9L
          EventId = EventId(System.Guid.NewGuid())
          CausedBy = CommandId(System.Guid.NewGuid())
          Issuer = ada
          RecordedAt = System.DateTimeOffset.UnixEpoch
          Audience = owner
          Event = event }

    for event in
        [ AdvancementRequested(AdvancementRequestId "r1", EntityId "c1", "sharpen", choice, ada)
          AdvancementDecided(AdvancementRequestId "r1", false, Some "secret-lantern is not yours", gm)
          AdvancementOverridden(EntityId "c1", "sharpen", "secret-lantern", [], gm) ] do
        let e = stored event
        Assert.True((Projection.project (viewer ada [ Player ]) e).Event.IsSome)
        Assert.True((Projection.project (viewer gm [ GameMaster ]) e).Event.IsSome)
        let other = Projection.project (viewer (SeatId "cy") [ Player ]) e
        Assert.True(other.Event.IsNone)
        Assert.DoesNotContain("secret-lantern", Codec.encode other)
