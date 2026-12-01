module Aevor.Table.Tests.ResearchDecisionTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private flagOf events = (state events).Flags.Keys |> Seq.head

[<Fact>]
let ``one action flags confusion, linked to the exchange and the rules revision (AV-066)`` () =
    let events = step (started [ ada; ben ]) gm (StartEncounter "The vault")
    let encounter = (state events).ActiveEncounter.Value
    let events = step events gm (AdvanceExchange encounter)
    let exchange = (state events).Encounters[encounter].Exchange
    let flagged = step events ada (FlagFriction Confusion)

    match (added events flagged) with
    | [ e ] ->
        Assert.Equal(SeatsAndGameMasters(set [ ada ]), e.Audience)

        match e.Event with
        | FrictionFlagged(_, Confusion, seat, place, rules) ->
            Assert.Equal(ada, seat)
            Assert.Equal(Some encounter, place.Encounter)
            Assert.Equal(exchange, place.Exchange)
            Assert.Equal(Aevor.Rules.Presets.starterRevision, rules)
        | other -> failwith $"{other}"
    | other -> failwith $"{other.Length} events"

[<Fact>]
let ``a flag outside an encounter has no exchange, and a pause does not block it`` () =
    let paused = step (started [ ada ]) gm PauseSession
    let flagged = step paused ada (FlagFriction Friction)
    Assert.Equal({ Encounter = None; Exchange = None }, (state flagged).Flags[flagOf flagged].Place)

[<Fact>]
let ``only a seated participant flags`` () =
    let events = started [ ada ]
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events (SeatId "stranger") (FlagFriction Confusion)))

[<Fact>]
let ``the flagging seat explains later, once, and nobody else can (AV-066)`` () =
    let flagged = step (started [ ada; ben ]) ada (FlagFriction Friction)
    let id = flagOf flagged
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run flagged ben (ExplainFlag(id, "no"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run flagged ada (ExplainFlag(id, "   "))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run flagged ada (ExplainFlag(id, String.replicate 2001 "x"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run flagged ada (ExplainFlag(FlagId "ghost", "x"))))
    let explained = step flagged ada (ExplainFlag(id, "  The reaction button was hidden.  "))
    Assert.Equal(Some "The reaction button was hidden.", (state explained).Flags[id].Explanation)
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), (List.last explained).Audience)
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run explained ada (ExplainFlag(id, "again"))))

[<Fact>]
let ``a participant may debrief once, after the session too; only they and the GM see it (AV-067)`` () =
    let ended = step (started [ ada; ben ]) gm EndSession
    let debriefed = step ended ada (SubmitDebrief "Reactions were hard to find.")
    Assert.Equal("Reactions were hard to find.", (state debriefed).Debriefs[ada])
    Assert.Equal(SeatsAndGameMasters(set [ ada ]), (List.last debriefed).Audience)
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run debriefed ada (SubmitDebrief "more")))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run ended ben (SubmitDebrief "")))

[<Fact>]
let ``other seats cannot see a flag or a debrief (AV-060)`` () =
    let events = step (step (started [ ada; ben ]) ada (FlagFriction Confusion)) ben (SubmitDebrief "ok")
    let visible seat = events |> List.filter (fun e -> Audience.admits { Seat = seat; Roles = (state events).Seats[seat].Roles } e.Audience)

    let research (list: EventEnvelope list) =
        list |> List.filter (fun e -> match e.Event with FrictionFlagged _ | DebriefSubmitted _ -> true | _ -> false) |> List.length

    Assert.Equal(1, research (visible ada))
    Assert.Equal(1, research (visible ben))
    Assert.Equal(2, research (visible gm))
