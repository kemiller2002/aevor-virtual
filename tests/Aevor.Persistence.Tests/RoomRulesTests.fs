/// The room's pinned rules package served to its seats (AV-008, WI-0060):
/// GET /api/rooms/{room}/rules. Seat-authorized; a game master reads the
/// whole package, a player only what it may meet as a player.
module Aevor.Persistence.Tests.RoomRulesTests

open System.Net.Http
open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Server
open Aevor.Session
open Aevor.Tests
open Aevor.Persistence.Tests.Harness

let private rulesOf (device: Device) = device.Send(HttpMethod.Get, device.RoomPath "/rules")

let private seen (device: Device) =
    (decode<CatchUpResponse> (device.Events Sequence.zero)).Events
    |> List.choose (fun e ->
        match e.Event with
        | Some(CardMoved(copy, _, _))
        | Some(EncounterCardRevealed(copy, _)) -> Some copy.Definition
        | Some(PossessionChanged(_, item, true)) -> Some item
        | _ -> None)
    |> Set.ofList

/// A started table on the initiative test package, which has capabilities.
let private initiativeTable (server: Server) =
    let gm = new Device(server)
    let body = $"""{{"Name":"Ambush","Rules":{Codec.encode TestRules.initiativeRevision}}}"""
    let room = decode<Wire.RoomCreated> (gm.Send(HttpMethod.Post, "/api/rooms", body))
    gm.Room <- room.Room
    gm.Seat <- room.Seat
    gm.Credential <- room.Credential
    let ada = new Device(server)
    join ada room.Room room.Invite "Ada"
    gm.Command StartSession |> accepted |> ignore
    gm, ada

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-008 a game master reads the room's whole pinned package`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada = initiativeTable server
    use gm = gm
    use ada = ada
    let reply = rulesOf gm
    Assert.Equal(200, reply.Status)
    let served = decode<Wire.RoomRules> reply
    Assert.True(served.Complete)
    Assert.Equal(TestRules.initiativePackage, served.Package)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-008 a player reads its decks' cards and what it was shown, never the GM's deck or creature capabilities`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada = initiativeTable server
    use gm = gm
    use ada = ada
    let package = TestRules.initiativePackage
    let encounterCards = package.Decks |> List.filter (fun d -> d.Kind = EncounterDeck) |> List.collect (fun d -> d.Entries |> List.map _.Card)
    Assert.NotEmpty encounterCards

    let player () = decode<Wire.RoomRules> (rulesOf ada)
    let before = player ()
    Assert.False(before.Complete)
    Assert.Equal(package.Revision, before.Package.Revision)
    Assert.Equal(package.Name, before.Package.Name)
    Assert.DoesNotContain(before.Package.Decks, fun d -> d.Kind = EncounterDeck)
    Assert.Empty before.Package.Capabilities
    Assert.All(before.Package.DrawRules, fun r -> Assert.Contains(before.Package.Decks, fun d -> d.Id = r.Source))
    Assert.DoesNotContain(before.Package.Cards, fun c -> List.contains c.Id encounterCards && not ((seen ada).Contains c.Id))
    // The player's own deck is there in full: its hand's names come from it.
    let personal = package.Decks |> List.find (fun d -> match d.Kind with PersonalDeck _ -> true | _ -> false)
    Assert.All(personal.Entries, fun e -> Assert.Contains(before.Package.Cards, fun c -> c.Id = e.Card))
    Assert.Equal<ResourceDefinition list>(package.Resources, before.Package.Resources)
    Assert.Equal(package.Settings, before.Package.Settings)

    // An encounter card the table was shown becomes the player's to read; the rest stay out.
    gm.Command(StartEncounter "Ambush") |> accepted |> ignore
    gm.Command(RevealEncounterCard(PileId "encounter")) |> ignore
    let shown = seen ada |> Set.filter (fun c -> List.contains c encounterCards)
    Assert.NotEmpty shown
    let after = player ()
    Assert.All(shown, fun c -> Assert.Contains(after.Package.Cards, fun d -> d.Id = c))
    Assert.DoesNotContain(after.Package.Cards, fun c -> List.contains c.Id encounterCards && not (shown.Contains c.Id))

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-008 the rules are read only with a seat credential of that room`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada = initiativeTable server
    use gm = gm
    use ada = ada
    use stranger = new Device(server)
    stranger.Room <- gm.Room
    Assert.Equal(401, (rulesOf stranger).Status)
    // A credential for another room does not open this one.
    let otherGm, otherAda = initiativeTable server
    use otherGm = otherGm
    use otherAda = otherAda
    otherAda.Room <- gm.Room
    Assert.Equal(401, (rulesOf otherAda).Status)

[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``AV-008 a player reads a creature capability definition only once the table was shown it (DF-AEVOR-2026-0020)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada = initiativeTable server
    use gm = gm
    use ada = ada
    gm.Command(AddCreature("Wolf", [ "bite" ])) |> accepted |> ignore
    let wolf =
        (decode<CatchUpResponse> (gm.Events Sequence.zero)).Events
        |> List.pick (fun e -> match e.Event with Some(CreatureIntroduced(id, _)) -> Some id | _ -> None)

    let ids (device: Device) = (decode<Wire.RoomRules> (rulesOf device)).Package.Capabilities |> List.map _.Id
    Assert.Empty(ids ada)
    Assert.Equal<string list>([ "bite" ], ids gm)
    gm.Command(RevealCapability(wolf, "bite")) |> accepted |> ignore
    Assert.Equal<string list>([ "bite" ], ids ada)

/// Owner decision 10 (DF-AEVOR-2026-0020): through every normal entry point a
/// player's responses hold no unrevealed capability, even after the creature
/// is named in a condition and a public roll.
[<Theory; MemberData("Backends", MemberType = typeof<Data>)>]
let ``item 10 an unrevealed capability is absent from every read path a player uses, and a reveal persists (DF-AEVOR-2026-0020)`` (backend: Backend) =
    use s = stores backend
    use server = new Server(s)
    let gm, ada = initiativeTable server
    use gm = gm
    use ada = ada
    gm.Command(AddCreature("Wolf", [ "bite" ])) |> accepted |> ignore
    let wolf =
        (decode<CatchUpResponse> (gm.Events Sequence.zero)).Events
        |> List.pick (fun e -> match e.Event with Some(CreatureIntroduced(id, _)) -> Some id | _ -> None)
    // A visible effect resolves in public: a condition on the creature and a table roll.
    gm.Command(SetCondition(wolf, "muzzled", true, Lasting)) |> accepted |> ignore
    gm.Command(roll Table) |> ignore

    let profile = [ "Bite"; "2 harm" ]
    let bodies () =
        [ "events", ada.Send(HttpMethod.Get, ada.RoomPath "/events?after=0")
          "snapshot", ada.Send(HttpMethod.Get, ada.RoomPath "/snapshot")
          "replay", ada.Send(HttpMethod.Get, ada.RoomPath "/replay")
          "search", ada.Send(HttpMethod.Get, ada.RoomPath "/search?q=harm")
          "export", ada.Send(HttpMethod.Get, ada.RoomPath "/export")
          "rules", rulesOf ada ]
    for (name, reply: Reply) in bodies () do
        let body = reply.Body
        for word in profile do
            Assert.False(body.Contains(word, System.StringComparison.OrdinalIgnoreCase), $"{name} leaked '{word}' to a player")
    // The research export is the game master's alone.
    Assert.DoesNotContain("Bite", (ada.Send(HttpMethod.Get, ada.RoomPath "/research-export")).Body)
    // The game master's own view holds it.
    Assert.Contains("Bite", (gm.Send(HttpMethod.Get, gm.RoomPath "/events?after=0")).Body)

    // One reveal, then a "reload": a fresh read from sequence 0 and a snapshot both carry it.
    gm.Command(RevealCapability(wolf, "bite")) |> accepted |> ignore
    for reply in [ ada.Send(HttpMethod.Get, ada.RoomPath "/events?after=0"); ada.Send(HttpMethod.Get, ada.RoomPath "/snapshot") ] do
        Assert.Contains("Bite", reply.Body)

[<Fact>]
let ``seenBy names the card of every item instance a seat's projection holds or watched move`` () =
    let fact name : ItemFact = { Item = ItemId name; Definition = CardDefinitionId $"card-{name}"; Quantity = 1; Condition = None }
    let line event : ProjectedEvent =
        { Sequence = Sequence 1L; CausedBy = CommandId System.Guid.Empty; Issuer = None; Audience = None; Event = Some event; EventId = None }
    let ada, bob = EntityId "ada", EntityId "bob"
    let seen =
        RoomRules.seenBy
            [ line (PossessionGranted(fact "a", ada))
              line (PossessionDropped(fact "b", ada, SeatId "ada", None))
              line (PossessionRecovered(fact "c", ada, SeatId "ada"))
              line (PossessionTransferred(fact "d", ada, bob, SeatId "ada"))
              line (PossessionsDisclosed(ada, [ fact "e"; fact "f" ])) ]
    Assert.Equal<Set<CardDefinitionId>>(set ([ "a"; "b"; "c"; "d"; "e"; "f" ] |> List.map (fun n -> CardDefinitionId $"card-{n}")), seen)

let private entry card copies : DeckEntry = { Card = CardDefinitionId card; Copies = copies }

[<Fact>]
let ``AV-148 a player reads the advancement options of her own character, with deck rules free of a game master's cards`` () =
    let personalCard = CardDefinitionId "own-1"
    let secret = CardDefinitionId "gm-secret"
    let card (CardDefinitionId id as definition) = { Id = definition; Name = id; CardType = "t"; Effect = "e"; Timing = None; Cost = None; Flavor = None; Art = None; TextOnly = false }
    let rule: DeckChangeRule =
        { Additions = [ entry "own-1" 1; entry "gm-secret" 1 ]; Removals = []; Swaps = [ { Out = personalCard; In = secret; Copies = 1 } ]
          RequiresCards = []; RequiresAdvancements = []; MinSize = None; MaxSize = None; Timing = NextSession }
    let advancement id requires : Advancement = { Id = id; Label = id; Requires = requires; Grants = []; ResourceChanges = []; Deck = Some rule; Unlocks = []; Approval = NoApproval }
    let package =
        { TestRules.initiativePackage with
            Cards = [ card personalCard; card secret ]
            Decks =
              [ { Id = "p"; Label = "P"; Kind = PersonalDeck(SeatId ""); Custody = DigitalCustody; Entries = [ entry "own-1" 2 ] }
                { Id = "g"; Label = "G"; Kind = EncounterDeck; Custody = DigitalCustody; Entries = [ entry "gm-secret" 1 ] } ]
            DrawRules = []
            Advancements =
              [ { advancement "mine" [] with Unlocks = [ OccupationUnlock "scout" ] }
                { advancement "earned" [] with Unlocks = [ ResourceUnlock("xp", 2) ] }
                { advancement "other" [] with Unlocks = [ OccupationUnlock "pirate" ] } ] }

    let facts occupation xp : BuildRules.Facts =
        { Occupation = occupation; Abilities = []; Advancements = []; Balance = (fun r -> if r = "xp" then xp else 0); Conditions = Set.empty; Possessions = [] }

    let availableTo f = fun a -> BuildRules.eligible f a
    let served = RoomRules.forSeat package false Set.empty Set.empty (availableTo (facts (Some "scout") 0)) Set.empty
    Assert.Equal<string list>([ "mine" ], served.Advancements |> List.map _.Id)
    // An earned option opens across occupations: a pirate with experience sees it beside her own.
    let earned = RoomRules.forSeat package false Set.empty Set.empty (availableTo (facts (Some "pirate") 2)) Set.empty
    Assert.Equal<string list>([ "earned"; "other" ], earned.Advancements |> List.map _.Id)
    let rule' = served.Advancements.Head.Deck.Value
    Assert.Equal<DeckEntry list>([ entry "own-1" 1 ], rule'.Additions)
    Assert.Empty rule'.Swaps
    Assert.DoesNotContain(served.Cards, fun c -> c.Id = secret)
    Assert.Contains(served.Cards, fun c -> c.Id = personalCard)
    // A seat with no character sees none; an advancement already taken stays readable; a game master reads all.
    Assert.Empty (RoomRules.forSeat package false Set.empty Set.empty (fun _ -> false) Set.empty).Advancements
    Assert.Equal<string list>([ "other" ], (RoomRules.forSeat package false Set.empty Set.empty (fun _ -> false) (set [ "other" ])).Advancements |> List.map _.Id)
    Assert.Equal<Advancement list>(package.Advancements, (RoomRules.forSeat package true Set.empty Set.empty (fun _ -> false) Set.empty).Advancements)

[<Fact>]
let ``AV-148 the deck cards a seat has seen are only those of events projected to it`` () =
    let rev = { Package = PackageId "p"; Revision = 1 }
    let own = SeatId "ada"
    let owner = SeatsAndGameMasters(set [ own ])
    let stored (event: RoomEvent) : EventEnvelope =
        { Room = RoomId "r"; Sequence = Sequence 1L; EventId = EventId(System.Guid.NewGuid()); CausedBy = CommandId(System.Guid.NewGuid()); Issuer = own
          RecordedAt = System.DateTimeOffset.UnixEpoch; Audience = owner; Event = event }
    let event = stored (DeckChangeScheduled(EntityId "c1", "trade", 2, [ entry "own-1" 1 ], [ entry "own-2" 1 ], rev))
    let project seat roles = [ Projection.project { Seat = SeatId seat; Roles = set roles } event ]
    Assert.Equal<Set<CardDefinitionId>>(set [ CardDefinitionId "own-1"; CardDefinitionId "own-2" ], RoomRules.seenBy (project "ada" [ Player ]))
    Assert.Empty(RoomRules.seenBy (project "ben" [ Player ]))
