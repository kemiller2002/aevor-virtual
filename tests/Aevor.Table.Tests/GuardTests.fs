module Aevor.Table.Tests.GuardTests

open Xunit
open Aevor.Contracts
open Aevor.Table

let private player id =
    { Seat = SeatId id
      Roles = set [ Player ] }

let private gm =
    { Seat = SeatId "gm"
      Roles = set [ GameMaster ] }

[<Fact>]
let ``a player cannot play a card from another player's hand (AV-027)`` () =
    let result = CardLifecycle.authorize (player "b") (InHand(SeatId "a")) CardLifecycle.Play

    match result with
    | Error refusal -> Assert.Equal(RejectionCode.wrongOwner, refusal.Code)
    | Ok() -> failwith "accepted"

[<Fact>]
let ``the holder and a game master can move a hand card`` () =
    Assert.True(Result.isOk (CardLifecycle.authorize (player "a") (InHand(SeatId "a")) CardLifecycle.Play))
    Assert.True(Result.isOk (CardLifecycle.authorize gm (InHand(SeatId "a")) (CardLifecycle.Discard(PileId "d"))))

[<Fact>]
let ``only the recipient keeps an offered card`` () =
    let offered = Offered(OfferId "o")
    Assert.True(Result.isError (CardLifecycle.authorize (player "b") offered (CardLifecycle.Keep(SeatId "a"))))
    Assert.True(Result.isOk (CardLifecycle.authorize (player "a") offered (CardLifecycle.Keep(SeatId "a"))))

let private seat id roles state =
    { Id = SeatId id
      DisplayName = id
      Roles = set roles
      State = state
      CredentialGeneration = 1 }

[<Fact>]
let ``the last game master cannot be removed (AV-007)`` () =
    let seats = [ seat "gm" [ GameMaster ] Occupied; seat "p" [ Player ] Occupied ]

    match SeatLifecycle.guardLastGameMaster seats (SeatId "gm") with
    | Error refusal -> Assert.Equal(RejectionCode.lastGameMaster, refusal.Code)
    | Ok() -> failwith "accepted"

[<Fact>]
let ``a game master can be removed once another holds the role`` () =
    let seats = [ seat "gm" [ GameMaster ] Occupied; seat "gm2" [ GameMaster ] Occupied ]
    Assert.True(Result.isOk (SeatLifecycle.guardLastGameMaster seats (SeatId "gm")))
