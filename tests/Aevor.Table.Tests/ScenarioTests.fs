module Aevor.Table.Tests.ScenarioTests

open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Table.Tests.Harness

let private scenario = Scenarios.starter.Ref
let private both = [ "first", ada; "second", ben ]
let private room () = step (step (step [] gm (CreateRoom("n", Presets.starterRevision, None))) ada (ClaimSeat "Ada")) ben (ClaimSeat "Ben")
let private launched () = step (room ()) gm (LaunchScenario(scenario, both))
let private telegram = HandoutId "telegram"

[<Fact>]
let ``launching creates the pregenerated characters for their seats and gives the handout to the game masters only (AV-137, AV-142)`` () =
    let events = room ()
    let after = step events gm (LaunchScenario(scenario, both))
    let s = state after
    Assert.Equal(Some scenario, s.Scenario)
    Assert.Equal(2, s.Characters.Count)
    let owners = s.Characters.Values |> Seq.map (fun c -> c.Owner) |> Seq.sort |> List.ofSeq
    Assert.Equal<SeatId option list>([ Some ada; Some ben ], owners)
    // The second character starts below the package's starting value.
    let second = s.Characters.Values |> Seq.find (fun c -> c.Owner = Some ben)
    Assert.Equal(2, second.Resources["resolve"])
    let delivered = added events after
    Assert.Equal(GameMasters, (delivered |> List.find (fun e -> match e.Event with HandoutPrepared _ -> true | _ -> false)).Audience)
    Assert.Equal(GameMasters, (delivered |> List.find (fun e -> match e.Event with ScenarioLaunched _ -> true | _ -> false)).Audience)

[<Fact>]
let ``the prepared handout and the GM notes reach the game master and no player, not even the one it names (AV-142)`` () =
    let events = room ()
    let delivered = added events (step events gm (LaunchScenario(scenario, both)))
    let viewers =
        [ "gm", { Seat = gm; Roles = set [ GameMaster ] }, true
          "ada", { Seat = ada; Roles = set [ Player ] }, false
          "ben", { Seat = ben; Roles = set [ Player ] }, false
          "observer", { Seat = cy; Roles = set [ Observer ] }, false ]

    for event in delivered do
        match event.Event with
        | HandoutPrepared _
        | ScenarioLaunched _ ->
            for (name, viewer, expected) in viewers do
                Assert.True((Audience.admits viewer event.Audience = expected), $"{name} sees {event.Event}")
        | _ -> ()

    // Revealing one portion to Ada still gives her only that portion's event.
    let launched = step events gm (LaunchScenario(scenario, both))
    let revealed = added launched (step launched gm (RevealHandoutPortion(telegram, "front", Seats(set [ ada ]))))
    let event = revealed |> List.exactlyOne
    Assert.True(Audience.admits { Seat = ada; Roles = set [ Player ] } event.Audience)
    Assert.False(Audience.admits { Seat = ben; Roles = set [ Player ] } event.Audience)

[<Fact>]
let ``launch is validated: GM only, known scenario, matching rules, every slot a distinct seat (AV-137)`` () =
    let events = room ()
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (LaunchScenario(scenario, both))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (LaunchScenario({ Id = "nope"; Revision = 1 }, both))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (LaunchScenario(scenario, [ "first", ada ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (LaunchScenario(scenario, [ "first", ada; "second", ada ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (LaunchScenario(scenario, [ "first", ada; "second", SeatId "ghost" ]))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (LaunchScenario(scenario, both @ [ "third", gm ]))))
    // A room on a different package cannot run this scenario.
    let other = step (step [] gm (CreateRoom("n", lastCard.Revision, None))) ada (ClaimSeat "Ada")
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run other gm (LaunchScenario(scenario, both))))

[<Fact>]
let ``a scenario launches once and not while paused`` () =
    let events = launched ()
    Assert.Equal(RejectionCode.illegalTransition, refusalCode (run events gm (LaunchScenario(scenario, both))))
    let paused = step (step (room ()) gm StartSession) gm PauseSession
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run paused gm (LaunchScenario(scenario, both))))

[<Fact>]
let ``scenario rules reject undescribed images, duplicate portions and out-of-range resources`` () =
    let seats = set [ ada; ben ]
    let bad =
        { Scenarios.starter with
            Characters = [ { Slot = "first"; Name = "A"; Resources = [ "resolve", 9; "grit", 1 ] }; { Slot = "second"; Name = "B"; Resources = [] } ]
            Handouts =
              [ { Id = telegram
                  Title = "T"
                  Portions =
                    [ { Id = "a"; Text = ""; Image = Some "photo.png"; Description = None }
                      { Id = "a"; Text = "again"; Image = None; Description = None } ] } ] }

    let problems = ScenarioRules.validate Presets.starter seats both bad
    let kinds = problems |> List.map _.Kind
    Assert.Contains(InvalidRange, kinds)
    Assert.Contains(MissingReference, kinds)
    Assert.Contains(DuplicateIdentifier, kinds)
    Assert.Contains(problems, fun p -> p.Field = "handouts[telegram].portions[a]" && p.Detail.Contains "description")
    Assert.Empty(ScenarioRules.validate Presets.starter seats both Scenarios.starter)

[<Fact>]
let ``a staged reveal grants only the revealed portion (AV-142, AV-143)`` () =
    let events = launched ()
    let front = step events gm (RevealHandoutPortion(telegram, "front", Seats(set [ ada ])))
    let delivered = added events front |> List.exactlyOne
    Assert.Equal(Seats(set [ ada ]), delivered.Audience)
    (match delivered.Event with
     | HandoutRevealed(_, portion, _) -> Assert.Equal("front", portion.Id)
     | _ -> failwith "wrong event")
    Assert.False((state front).HandoutReveals.ContainsKey(telegram, "back"))
    let wider = step front gm (RevealHandoutPortion(telegram, "front", Table))
    Assert.Equal(Table, (state wider).HandoutReveals[(telegram, "front")])

[<Fact>]
let ``reveals are the GM's, of existing portions, to a new audience`` () =
    let events = launched ()
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (RevealHandoutPortion(telegram, "front", Table))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RevealHandoutPortion(telegram, "missing", Table))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RevealHandoutPortion(HandoutId "ghost", "front", Table))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (RevealHandoutPortion(telegram, "front", ServerOnly))))
    let shown = step events gm (RevealHandoutPortion(telegram, "front", Table))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run shown gm (RevealHandoutPortion(telegram, "front", Table))))

[<Fact>]
let ``a recipient shares the portion they were given, and nothing else (AV-142)`` () =
    let events = launched ()
    let given = step events gm (RevealHandoutPortion(telegram, "front", Seats(set [ ada ])))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run given ben (ShareHandoutPortion(telegram, "front", Table))))
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run given ada (ShareHandoutPortion(telegram, "back", Table))))
    let shared = step given ada (ShareHandoutPortion(telegram, "front", Seats(set [ ada; ben ])))
    Assert.Equal(Seats(set [ ada; ben ]), (List.last shared).Audience)
    Assert.False((state shared).HandoutReveals.ContainsKey(telegram, "back"))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run shared ada (ShareHandoutPortion(telegram, "front", Seats(set [ ada ])))))

[<Fact>]
let ``the GM updates the scene in one action and reconnecting seats can review the changes (AV-144)`` () =
    let events = launched ()
    let one = step events gm (UpdateScene(Location, "The station platform"))
    let two = step one gm (UpdateScene(EstablishedFact "door", "The door is locked"))
    let s = state two
    Assert.Equal("The station platform", s.Scene[Location])
    Assert.Equal("The door is locked", s.Scene[EstablishedFact "door"])
    Assert.Equal(2, two |> List.filter (fun (e: EventEnvelope) -> match e.Event with SceneChanged _ -> true | _ -> false) |> List.length)
    Assert.Equal(Table, (List.last two).Audience)

[<Fact>]
let ``scene updates are the GM's, non-blank and a real change`` () =
    let events = launched ()
    Assert.Equal(RejectionCode.notAuthorized, refusalCode (run events ada (UpdateScene(Pressure, "x"))))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run events gm (UpdateScene(Pressure, " "))))
    let one = step events gm (UpdateScene(Pressure, "A storm is coming"))
    Assert.Equal(RejectionCode.invalidInput, refusalCode (run one gm (UpdateScene(Pressure, "A storm is coming"))))
    Assert.Equal(RejectionCode.roomPaused, refusalCode (run (step (step one gm StartSession) gm PauseSession) gm (UpdateScene(People, "x"))))

[<Fact>]
let ``a launch carries the scenario's encounter references to the game masters only (AV-137)`` () =
    let events = room ()
    let after = step events gm (LaunchScenario(scenario, both))
    let prepared = added events after |> List.find (fun e -> match e.Event with ScenarioEncountersPrepared _ -> true | _ -> false)
    Assert.Equal(GameMasters, prepared.Audience)
    Assert.Equal<string list>([ "Opening encounter" ], (state after).ScenarioEncounters)
    Assert.Empty((state events).ScenarioEncounters)

[<Fact>]
let ``launching on a revision that removed a required definition is refused before anything is recorded; revision 2 launches the revision 1 scenario (decision 13)`` () =
    // Revision 2 declares the scenario and passes: the revision 1 scenario launches, and both pins stay put.
    let r2 = step (step (step [] gm (CreateRoom("n", Presets.starterR2.Revision, None))) ada (ClaimSeat "Ada")) ben (ClaimSeat "Ben")
    let after = step r2 gm (LaunchScenario(scenario, both))
    Assert.Equal(Some scenario, (state after).Scenario)
    Assert.Equal(Some Presets.starterR2.Revision, (state after).Rules)
    Assert.Equal(Some Scenarios.starter, Scenarios.find (state after).Scenario.Value)

    // A descendant the scenario declares but that dropped a required card: refused, and nothing was appended.
    let stripped =
        { Presets.starterR2 with
            Revision = { Presets.starterR2.Revision with Revision = 6 }
            Cards = Presets.starterR2.Cards |> List.filter (fun c -> c.Id <> CardDefinitionId "universal-1") }

    let scenarios (r: ScenarioRef) = Scenarios.find r |> Option.map (fun s -> { s with Compatible = stripped.Revision :: s.Compatible })
    let catalog (r: PackageRevision) = if r = stripped.Revision then Some stripped else Presets.find r
    let room = step (step (step [] gm (CreateRoom("n", stripped.Revision, None))) ada (ClaimSeat "Ada")) ben (ClaimSeat "Ben")
    let env = envelope gm (LaunchScenario(scenario, both))

    match Decider.decideIn catalog scenarios (contextFor room) (Decider.fold room) env with
    | Error refusal ->
        Assert.Equal(RejectionCode.invalidInput, refusal.Code)
        Assert.Contains("universal-1", refusal.Explanation)
    | Ok _ -> failwith "the launch should have been refused"
