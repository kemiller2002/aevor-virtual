module Aevor.Table.Tests.SeatDecisionTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private seatOf events seat = (state events).Seats[seat]

[<Fact>]
let ``the GM closes and reopens admission and a late join is refused (AV-004)`` () =
    let events = started [ ada ]
    let closed = step events gm CloseAdmission
    Assert.False((state closed).AdmissionOpen)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run closed ben (ClaimSeat "Ben")))
    let reopened = step closed gm ReopenAdmission
    Assert.True((run reopened ben (ClaimSeat "Ben")).IsOk)

[<Fact>]
let ``only a GM changes admission and it cannot be changed twice`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada CloseAdmission))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run events gm ReopenAdmission))
    let closed = step events gm CloseAdmission
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run closed ada ReopenAdmission))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run closed gm CloseAdmission))

[<Fact>]
let ``a seat cannot be claimed twice, with a blank name or after removal`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run events ada (ClaimSeat "Again")))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events ben (ClaimSeat "  ")))
    let removed = step events gm (RemoveSeat ada)
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run removed ada (ClaimSeat "Ada")))

[<Fact>]
let ``the GM removes a participant and a participant may leave (AV-004)`` () =
    let events = started [ ada; ben ]
    Assert.Equal(Removed, seatOf (step events gm (RemoveSeat ada)) ada |> _.State)
    Assert.Equal(Removed, seatOf (step events ben (RemoveSeat ben)) ben |> _.State)

[<Fact>]
let ``a player cannot remove another seat and a removed seat cannot be removed again`` () =
    let events = started [ ada; ben ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (RemoveSeat ben)))
    let removed = step events gm (RemoveSeat ben)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run removed gm (RemoveSeat ben)))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RemoveSeat(SeatId "ghost"))))

[<Fact>]
let ``the last game master cannot be removed or demoted (AV-007)`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.lastGameMaster, refusalCode (run events gm (RemoveSeat gm)))
    Assert.Equal(RejectionCode.lastGameMaster, refusalCode (run events gm (RevokeRole(gm, GameMaster))))
    let two = step events gm (GrantRole(ada, GameMaster))
    Assert.True((run two gm (RevokeRole(gm, GameMaster))).IsOk)

[<Fact>]
let ``GM-authorized recovery raises the credential generation (AV-005)`` () =
    let events = started [ ada ]
    let recovered = step events gm (RecoverSeat ada)
    Assert.Equal(2, (seatOf recovered ada).CredentialGeneration)
    let again = step recovered gm (RecoverSeat ada)
    Assert.Equal(3, (seatOf again ada).CredentialGeneration)
    Assert.Contains(added events recovered, fun (e: EventEnvelope) -> e.Event = SeatRecovered(ada, 2))

[<Fact>]
let ``recovery needs a GM and an existing seat`` () =
    let events = started [ ada; ben ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (RecoverSeat ben)))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RecoverSeat(SeatId "ghost"))))
    let removed = step events gm (RemoveSeat ben)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run removed gm (RecoverSeat ben)))

[<Fact>]
let ``roles are granted and revoked by a GM only`` () =
    let events = started [ ada; ben ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (GrantRole(ben, CoGameMaster))))
    let granted = step events gm (GrantRole(ben, CoGameMaster))
    Assert.True((seatOf granted ben).Roles.Contains CoGameMaster)
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run granted gm (GrantRole(ben, CoGameMaster))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RevokeRole(ben, CoGameMaster))))
    Assert.False((seatOf (step granted gm (RevokeRole(ben, CoGameMaster))) ben).Roles.Contains CoGameMaster)

[<Fact>]
let ``a co-GM runs the table but cannot change roles or remove the game master (AV-007)`` () =
    let events = step (started [ ada; ben ]) gm (GrantRole(ben, CoGameMaster))
    // The co-GM keeps GM powers over the table...
    Assert.True((run events ben CloseAdmission).IsOk)
    Assert.True((run events ben (RemoveSeat ada)).IsOk)
    // ...but not over the roles that define who is in charge.
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ben (GrantRole(ben, GameMaster))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ben (GrantRole(ada, CoGameMaster))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ben (RevokeRole(ben, CoGameMaster))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ben (RemoveSeat gm)))

[<Fact>]
let ``an observer-only seat watches: it may leave, ask for a break and keep private notes, nothing else (AV-007)`` () =
    let events = consenting [ ben ] (started [ ada; ben ])
    let watching = step (step events gm (GrantRole(ben, Observer))) gm (RevokeRole(ben, Player))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run watching ben (AddCharacter("Hero", Some ben))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run watching ben (RollDice { Expression = { Groups = [ { Count = 1; Sides = 6 } ]; Modifier = 0; Operation = None }; Audience = Table; ManualFaces = None; Preset = None })))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run watching ben (GrantRole(ben, CoGameMaster))))
    Assert.True((run watching ben (SetReminder "ask about the lantern")).IsOk)
    Assert.True((run watching ben RequestBreak).IsOk)
    Assert.True((run watching ben (FlagFriction Confusion)).IsOk)
    Assert.True((run watching ben (RemoveSeat ben)).IsOk)
    // Observing alongside playing, or with a GM role, restricts nothing.
    let both = step events gm (GrantRole(ben, Observer))
    Assert.True((run both ben (AddCharacter("Hero", Some ben))).IsOk)

[<Fact>]
let ``game master duty passes to another seat and never lapses by accident (AV-007)`` () =
    let events = started [ ada; ben ]
    Assert.Equal(RejectionCode.lastGameMaster, refusalCode (run events gm (RevokeRole(gm, GameMaster))))
    Assert.Equal(RejectionCode.lastGameMaster, refusalCode (run events gm (RemoveSeat gm)))
    let handed = step events gm (GrantRole(ada, GameMaster))
    let left = step handed gm (RevokeRole(gm, GameMaster))
    Assert.False((seatOf left gm).Roles.Contains GameMaster)
    Assert.Equal(RejectionCode.lastGameMaster, refusalCode (run left ada (RevokeRole(ada, GameMaster))))

[<Fact>]
let ``seat changes are refused once the session has ended`` () =
    let ended = step (started [ ada ]) gm EndSession
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run ended gm (RecoverSeat ada)))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run ended gm CloseAdmission))

[<Fact>]
let ``an ended session reopens paused for a GM only and keeps every earlier value (AV-081)`` () =
    let events = started [ ada; ben ]
    let ended = step events gm EndSession
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run ended ada ReopenSession))
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run events gm ReopenSession))
    let reopened = step ended gm ReopenSession
    Assert.Equal(Paused, (state reopened).State)
    Assert.Equal<Map<SeatId, Seat>>((state ended).Seats, (state reopened).Seats)
    Assert.Equal(Active, (state (step reopened gm ResumeSession)).State)
