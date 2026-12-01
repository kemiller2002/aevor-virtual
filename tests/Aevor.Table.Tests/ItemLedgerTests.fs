module Aevor.Table.Tests.ItemLedgerTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private lantern = CardDefinitionId "universal-1"
let private rope = CardDefinitionId "universal-2"

let private table () =
    let events = startedOn itemful.Revision [ ada; ben ]
    let built = step events ada (AddCharacter("Mara", Some ada))
    built, (state built).Characters.Values |> Seq.find (fun c -> c.Owner = Some ada) |> _.Id

let private fact id card quantity = { Item = ItemId id; Definition = card; Quantity = quantity; Condition = None }
let private owner = SeatsAndGameMasters(set [ ada ])

let private held (events: EventEnvelope list) (c: EntityId) (id: string) = ItemLedger.heldBy c (state events).Items[ItemId id]

[<Fact>]
let ``PossessionChanged keeps its meaning: a grant of one unit, or the removal of the units held (AV-042, AV-080)`` () =
    let built, c = table ()
    let given = appendEvents built gm [ owner, PossessionChanged(c, lantern, true); owner, PossessionChanged(c, rope, true) ]
    Assert.Equal<CardDefinitionId list>([ lantern; rope ], (state given).Characters[c].Possessions)
    Assert.Equal(1, held given c $"legacy:{let (EntityId e) = c in e}:universal-1:1")
    accounted given []
    let taken = appendEvents given gm [ owner, PossessionChanged(c, lantern, false) ]
    Assert.Equal<CardDefinitionId list>([ rope ], (state taken).Characters[c].Possessions)
    accounted taken []
    // Given again, it is a new unit under the next stable id; the retired one stays on record.
    let again = appendEvents taken gm [ owner, PossessionChanged(c, lantern, true) ]
    let items = (state again).Items
    Assert.Equal(3, items.Count)
    Assert.Equal(1, ItemLedger.units items[ItemId $"legacy:{let (EntityId e) = c in e}:universal-1:1"] Retired)
    accounted again []

[<Fact>]
let ``item events move units between holders and every unit stays accounted for (AV-042)`` () =
    let built, c = table ()
    let npc = step built gm (AddCharacter("Ferryman", Some ben))
    let ben' = (state npc).Characters.Values |> Seq.find (fun x -> x.Owner = Some ben) |> _.Id
    let granted = appendEvents npc gm [ owner, PossessionGranted(fact "i1" rope 5, c) ]
    accounted granted [ ItemId "i1", 5 ]
    let dropped = appendEvents granted ada [ Table, PossessionDropped(fact "i1" rope 2, c, ada, None) ]
    let recovered = appendEvents dropped gm [ Table, PossessionRecovered(fact "i1" rope 1, ben', gm) ]
    let transferred = appendEvents recovered ada [ Table, PossessionTransferred(fact "i1" rope 2, c, ben', ada) ]
    let retired = appendEvents transferred gm [ owner, PossessionChanged(ben', rope, false) ]
    let record = (state retired).Items[ItemId "i1"]
    // The game master's take-away retires every unit of the card the character holds.
    Assert.Equal(1, ItemLedger.heldBy c record)
    Assert.Equal(0, ItemLedger.heldBy ben' record)
    Assert.Equal(1, ItemLedger.units record InScene)
    Assert.Equal(3, ItemLedger.units record Retired)
    Assert.Equal(5, ItemLedger.total record)
    Assert.Equal<string list>([ "issued"; "dropped"; "recovered"; "transferred"; "retired" ], record.History |> List.map _.Kind |> List.map (fun k -> if k = "granted" then "issued" else k))
    for e in [ granted; dropped; recovered; transferred; retired ] do
        accounted e [ ItemId "i1", 5 ]

[<Fact>]
let ``a carried handoff places items with their characters, withholds what the package lacks and records the campaign (AV-042)`` () =
    let created = step [] gm (CreateRoom("Night two", itemful.Revision, None))
    let carried = { Item = ItemId "i1"; Definition = rope; Quantity = 3; Condition = Some "worn" }
    let lost = { Item = ItemId "i2"; Definition = CardDefinitionId "gone"; Quantity = 1; Condition = None }

    let mara =
        { Character = EntityId "ch-1"
          Name = "Mara"
          Owner = Some(SeatId "old-seat")
          OwnerName = Some "Ada"
          Items = [ { Fact = carried; Visibility = OwnerAndGameMasters } ] }

    let init =
        { Handoff = HandoffId "h1"
          Campaign = CampaignId "room-0"
          Source = RoomId "room-0"
          Characters = [ mara ]
          Withheld = [ { Character = EntityId "ch-1"; Item = { Fact = lost; Visibility = GameMastersOnly }; Reason = "not defined in this table's rules" } ] }

    let started = appendEvents created gm [ GameMasters, RoomInitializedFromHandoff init ]
    let s = state started
    Assert.Equal(Some(CampaignId "room-0"), s.Campaign)
    Assert.Equal(Some(HandoffId "h1", RoomId "room-0"), s.InitializedFrom)
    Assert.Equal("Mara", s.Characters[EntityId "ch-1"].Name)
    Assert.Equal<CardDefinitionId list>([ rope ], s.Characters[EntityId "ch-1"].Possessions)
    Assert.Equal(1, ItemLedger.units s.Items[ItemId "i2"] (AwaitingRuling(EntityId "ch-1")))
    Assert.Equal(CarriedFrom(HandoffId "h1"), s.Items[ItemId "i1"].Origin)
    Assert.Equal(GameMastersOnly, s.Items[ItemId "i2"].Visibility)
    accounted started [ ItemId "i1", 3; ItemId "i2", 1 ]

    // A ruling retires the withheld unit, or substitutes a card the package has.
    let ruled = appendEvents started gm [ GameMasters, HeldPossessionRuled(ItemId "i2", RetireHeldItem "the card was withdrawn", RulingId "r1") ]
    Assert.Equal(1, ItemLedger.units (state ruled).Items[ItemId "i2"] Retired)
    accounted ruled [ ItemId "i2", 1 ]
    let swapped = appendEvents started gm [ GameMasters, HeldPossessionRuled(ItemId "i2", SubstituteHeldItem(lantern, "closest card"), RulingId "r2") ]
    Assert.Equal(lantern, (state swapped).Items[ItemId "i2"].Definition)
    Assert.Equal(1, ItemLedger.heldBy (EntityId "ch-1") (state swapped).Items[ItemId "i2"])
    accounted swapped [ ItemId "i2", 1 ]

[<Fact>]
let ``handoffs are recorded and claimed once in the room that committed them (AV-042)`` () =
    let built, c = table ()

    let handoff =
        { Id = HandoffId "h1"; Campaign = CampaignId "room-1"; Source = room; Rules = itemful.Revision
          Characters = [ { Character = c; Name = "Mara"; Owner = Some ada; OwnerName = Some "ada"; Items = [] } ] }

    let committed = appendEvents built gm [ GameMasters, HandoffCommitted handoff ]
    Assert.Equal(None, (state committed).Handoffs[HandoffId "h1"].ClaimedBy)
    let claimed = appendEvents committed gm [ GameMasters, HandoffClaimed(HandoffId "h1", RoomId "room-2") ]
    Assert.Equal(Some(RoomId "room-2"), (state claimed).Handoffs[HandoffId "h1"].ClaimedBy)
