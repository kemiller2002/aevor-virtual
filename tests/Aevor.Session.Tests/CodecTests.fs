module Aevor.Session.Tests.CodecTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Session
open Aevor.Session.Tests.Fixture
open Aevor.Tests

let private roundTrip<'T when 'T: equality> (value: 'T) =
    match Codec.decode<'T> (Codec.encode value) with
    | Ok back -> Assert.Equal<'T>(value, back)
    | Error problem -> failwith problem

[<Fact>]
let ``events, outcomes and authoritative state survive the codec exactly (AV-080, AV-121)`` () =
    let h = started ()
    submit h (envelope ada (roll (Seats(set [ ada ])))) |> ignore
    submit h (envelope ada TestRules.personalDraw) |> ignore
    let stored = events h
    roundTrip stored
    roundTrip (Decider.fold stored)
    roundTrip (submit h (envelope ada PauseSession))
    roundTrip (DrawCards(Some "refill", PileId "deck", 2))

[<Fact>]
let ``the wire shape is adjacently tagged with named fields`` () =
    Assert.Equal("""{"kind":"DrawCards","fields":{"rule":null,"source":"p","count":2}}""", Codec.encode (DrawCards(None, PileId "p", 2)))
    Assert.Equal("\"StartSession\"", Codec.encode StartSession)
    Assert.Equal("\"room-1\"", Codec.encode room)

[<Fact>]
let ``an undecodable document is an error that names no content`` () =
    match Codec.decode<RoomEvent> """{"kind":"CardMoved","fields":{"secret":"Ace of Knives"}}""" with
    | Ok _ -> failwith "decoded"
    | Error problem -> Assert.DoesNotContain("Ace of Knives", problem)

[<Fact>]
let ``the GM's display name travels on CreateRoom and GameMasterNamed (AV-001, WI-0061)`` () =
    let rules = { Package = PackageId "p"; Revision = 1 }
    Assert.Equal(
        """{"kind":"CreateRoom","fields":{"name":"Night one","rules":{"Package":"p","Revision":1},"gameMaster":"Mara"}}""",
        Codec.encode (CreateRoom("Night one", rules, Some "Mara"))
    )
    roundTrip (CreateRoom("Night one", rules, None))
    Assert.Equal("""{"kind":"GameMasterNamed","fields":{"seat":"gm","displayName":"Mara"}}""", Codec.encode (GameMasterNamed(SeatId "gm", "Mara")))
    roundTrip (GameMasterNamed(SeatId "gm", "Mara"))
