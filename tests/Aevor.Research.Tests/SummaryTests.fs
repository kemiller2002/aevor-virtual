module Aevor.Research.Tests.SummaryTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Research
open Aevor.Research.Tests.Harness

let private room = RoomId "room-live"
let private run events issuer command = step room events issuer command

/// ada flags during exchange 2 of "The vault", the GM records and corrects a
/// ruling, the encounter ends, the session ends, ben debriefs.
let private played () =
    let events = consenting room [ ada; ben ] (started room [ ada; ben ])
    let events = run events gm (StartEncounter "The vault")
    let encounter = (state events).ActiveEncounter.Value
    let events = run events gm (AdvanceExchange encounter)
    let events = run events ben (FlagFriction Friction)
    let events = run events gm (AdvanceExchange encounter)
    let events = run events ada (FlagFriction Confusion)
    let flag = (state events).Flags |> Map.toList |> List.find (fun (_, f) -> f.Seat = ada) |> fst
    let events = run events ada (ExplainFlag(flag, "I could not tell whose turn it was."))
    let events = run events gm (RecordRuling "The door gives way.")
    let ruling = events |> List.find (fun e -> match e.Event with RulingRecorded _ -> true | _ -> false)
    let events = run events gm (CorrectEvent(ruling.EventId, "It held."))
    let events = run events gm (EndEncounter(encounter, "Escaped"))
    let events = run events gm EndSession
    run events ben (SubmitDebrief "Clear after the first exchange.")

[<Fact>]
let ``the GM's summary covers exchanges, outcomes, flags, rulings and debriefs (AV-067)`` () =
    let events = played ()

    match SessionSummary.build (viewerOf events gm) events with
    | Error r -> failwith r.Explanation
    | Ok s ->
        Assert.Equal("Night one", s.Name)
        Assert.Equal(2, s.Exchanges)
        Assert.Equal<EncounterLine list>([ { Encounter = (s.Encounters.Head).Encounter; Name = "The vault"; Exchanges = 2; Outcome = Some "Escaped" } ], s.Encounters)
        Assert.Equal(2, s.Flags.Length)
        Assert.True(s.Started.IsSome && s.Ended.IsSome)
        Assert.Equal<PackageRevision list>([ Presets.starterRevision ], s.Rules)
        let r = s.Rulings.Head
        Assert.Equal("The door gives way.", r.Text)
        Assert.Equal("It held.", r.Corrections.Head.Explanation)
        Assert.Equal(1, s.Corrections.Length)
        Assert.Equal<(string * string) list>([ "ben", "Clear after the first exchange." ], s.Debriefs |> List.map (fun d -> d.Name, d.Text))

[<Fact>]
let ``each flag names its exchange, encounter, rules revision and later explanation (AV-066)`` () =
    let events = played ()
    let s = SessionSummary.build (viewerOf events gm) events |> Result.defaultWith (fun r -> failwith r.Code)
    let ben', ada' = s.Flags[0], s.Flags[1]
    Assert.Equal((Friction, Some "The vault", Some 1, None), (ben'.Kind, ben'.Encounter, ben'.Exchange, ben'.Explanation))
    Assert.Equal((Confusion, Some "The vault", Some 2, Some "I could not tell whose turn it was."), (ada'.Kind, ada'.Encounter, ada'.Exchange, ada'.Explanation))
    Assert.Equal(Presets.starterRevision, ada'.Rules)

[<Fact>]
let ``a player cannot read the summary (AV-060)`` () =
    let events = played ()
    let result = SessionSummary.build (viewerOf events ada) events
    Assert.Equal(RejectionCode.notAuthorized, (match result with Error r -> r.Code | Ok _ -> ""))

[<Fact>]
let ``events the viewer may not see never contribute`` () =
    let events = played ()
    // A viewer who is a GM seat but sees only the table audience would miss
    // seat-private evidence: filter by audience, not by role alone.
    let hidden = events |> List.map (fun e -> { e with Audience = ServerOnly })
    let s = SessionSummary.build (viewerOf events gm) hidden |> Result.defaultWith (fun r -> failwith r.Code)
    Assert.Empty s.Flags
    Assert.Empty s.Debriefs
    Assert.Equal(0, s.Exchanges)

[<Fact>]
let ``a session with no flags or debriefs still summarises`` () =
    let events = run (started room [ ada ]) gm EndSession
    let s = SessionSummary.build (viewerOf events gm) events |> Result.defaultWith (fun r -> failwith r.Code)
    Assert.Empty s.Flags
    Assert.Empty s.Debriefs
    Assert.Empty s.Encounters

[<Fact>]
let ``the summary is a pure function of the events`` () =
    let events = played ()
    let v = viewerOf events gm
    Assert.Equal(SessionSummary.build v events, SessionSummary.build v events)

[<Fact>]
let ``flags, explanations and debriefs survive the durable JSON form (AV-043)`` () =
    let events = played ()

    for e in events do
        match e.Event with
        | FrictionFlagged _ | FlagExplained _ | DebriefSubmitted _ ->
            Assert.Equal(Ok e, Codec.decode<EventEnvelope> (Codec.encode e))
        | _ -> ()
