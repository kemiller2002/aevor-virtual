/// The room's pinned rules package served to its seats (AV-008, WI-0060):
/// GET /api/rooms/{room}/rules. Seat-authorized; a game master reads the
/// whole package, a player only what it may meet as a player.
module Aevor.Persistence.Tests.RoomRulesTests

open System.Net.Http
open Xunit
open Aevor.Contracts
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
