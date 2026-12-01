module Aevor.Session.Tests.HandoffProjectionTests

open Xunit
open Aevor.Contracts
open Aevor.Session
open Aevor.Session.Tests.Fixture

let private fact = { Item = ItemId "i1"; Definition = CardDefinitionId "secret-lamp"; Quantity = 1; Condition = None }
let private character = { Character = EntityId "c1"; Name = "Mara"; Owner = Some ada; OwnerName = Some "Ada"; Items = [ { Fact = fact; Visibility = OwnerAndGameMasters } ] }
let private handoff = { Id = HandoffId "h1"; Campaign = CampaignId "r0"; Source = room; Rules = rules; Characters = [ character ] }

let private stored (audience: Audience) (event: RoomEvent) =
    { Room = room
      Sequence = Sequence 9L
      EventId = EventId(System.Guid.NewGuid())
      CausedBy = CommandId(System.Guid.NewGuid())
      Issuer = gm
      RecordedAt = System.DateTimeOffset.UnixEpoch
      Audience = audience
      Event = event }

[<Fact>]
let ``handoff events and rulings reach the game masters only, never a player, with the item named nowhere else (AV-042, AV-061)`` () =
    let init = { Handoff = handoff.Id; Campaign = handoff.Campaign; Source = room; Characters = [ character ]; Withheld = [] }

    for event in
        [ HandoffCommitted handoff
          HandoffClaimed(handoff.Id, RoomId "next")
          RoomInitializedFromHandoff init
          HeldPossessionRuled(fact.Item, RetireHeldItem "withdrawn", RulingId "r1") ] do
        let e = stored GameMasters event
        Assert.True((Projection.project (viewer gm [ GameMaster ]) e).Event.IsSome)
        let player = Projection.project (viewer ada [ Player ]) e
        Assert.True(player.Event.IsNone)
        Assert.DoesNotContain("secret-lamp", Codec.encode player)

[<Fact>]
let ``a disclosure of held items reaches the new controller and the game masters, a transfer its two owners (AV-061)`` () =
    let disclosed = stored (SeatsAndGameMasters(set [ ada ])) (PossessionsDisclosed(EntityId "c1", [ fact ]))
    Assert.True((Projection.project (viewer ada [ Player ]) disclosed).Event.IsSome)
    Assert.True((Projection.project (viewer bo [ Player ]) disclosed).Event.IsNone)
    let moved = stored (SeatsAndGameMasters(set [ ada; bo ])) (PossessionTransferred(fact, EntityId "c1", EntityId "c2", ada))
    Assert.True((Projection.project (viewer bo [ Player ]) moved).Event.IsSome)
    Assert.True((Projection.project (viewer (SeatId "cy") [ Player ]) moved).Event.IsNone)
