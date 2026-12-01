module App.Engine.Tests.SummaryTests

// The game master's session summary screen (AV-067): opened only by a game
// master at a real table, shown as the host provides it, refused for a player
// and absent from a practice table (AV-138).

open System
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol
open Aevor.Engine.ServerWire

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = ""; Hash = "" }
let private event (model: Model) name = Update.step (Some model) (Event(name, None, None, None))
let private https (requests: Request list) = requests |> List.choose (function | Http(id, m, url, _, _) -> Some(id, m, url) | _ -> None)
let private answer (model: Model) id status body = fst (Update.step (Some model) (HttpResult(id, HttpSucceeded(status, body))))
let private value (model: Model) name = Project.view model |> List.find (fun (k, _) -> k = name) |> snd
let private text model name = match value model name with | View.Value(View.Text t) -> t | _ -> failwith name
let private flag model name = match value model name with | View.Value(View.Flag f) -> f | _ -> failwith name
let private rows model name = match value model name with | View.Items r -> r |> List.map (fun row -> row |> List.map (fun (k, v) -> k, (match v with | View.Text t -> t | _ -> "")) |> Map.ofList) | _ -> failwith name

let private seat = SeatId "seat-9"

/// A remote table joined, caught up, with the seat holding `roles`.
let private seated (roles: Set<Role>) =
    let model, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard"; "Http" ], { page with Hash = "#/join/r1?invite=abc" }, None))
    let model = { model with Seat = Some seat; Sync = ClientSync.reconnected (ClientSync.start (RoomId "r1")) }
    let info: SeatInfo = { Id = seat; Name = "Marlowe"; Roles = roles; State = Occupied }
    { model with Facts = { model.Facts with Seats = Map.ofList [ seat, info ] } }

let private gm () = seated (set [ GameMaster ])
let private player () = seated (set [ Player ])

let private rules: PackageRevision = { Package = PackageId "aevor-starter"; Revision = 1 }

let private body: SummaryWire.Body =
    { Name = "Gallery night"
      Started = Some(DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero))
      Ended = Some(DateTimeOffset(2026, 12, 1, 20, 30, 0, TimeSpan.Zero))
      Rules = [ rules ]
      Exchanges = 3
      Encounters = [ { Name = "The gatehouse"; Exchanges = 3; Outcome = Some "The party got through." } ]
      Flags = [ { Flag = FlagId "f1"; Name = "Ann"; Kind = RuleLookup; Encounter = Some "The gatehouse"; Exchange = Some 2; Rules = rules; Explanation = Some "The draw rule was unclear." }
                { Flag = FlagId "f2"; Name = "Bo"; Kind = Confusion; Encounter = None; Exchange = None; Rules = rules; Explanation = None } ]
      Uncertainties = [ { Flag = FlagId "u1"; Passage = { Kind = RulePassage; Reference = "Rule 4.2"; Revision = rules; Text = "Draw until satisfied." }; Interpretation = "Draw two."; Encounter = Some "The gatehouse"; Exchange = Some 1 } ]
      Blind = Some { Packet = "Packet 1.2"; Assisted = true; Assistance = [ "Explained the draw rule." ] }
      Rulings = [ { Text = "Draw two."; Corrections = [ { Explanation = "It was draw three."; AlreadyDisclosed = true } ] }
                  { Text = "Hold fire."; Corrections = [] } ]
      Corrections = [ { Explanation = "It was draw three."; AlreadyDisclosed = true } ]
      Debriefs = [ { Name = "Ann"; Text = "I liked the pace." } ] }

let private opened (model: Model) =
    let asked, requests = event model "openSummary"
    asked, https requests |> List.exactlyOne

[<Fact>]
let ``a game master is offered the summary control, a player is not`` () =
    Assert.True(flag (gm ()) "showSummary")
    Assert.False(flag (player ()) "showSummary")
    Assert.False(flag (player ()) "summaryLoaded")

[<Fact>]
let ``a practice table has no summary control`` () =
    let practice, _ = Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Query = "?practice"; Hash = "#/create" }, None))
    Assert.False(flag practice "showSummary")
    let tried, requests = event practice "openSummary"
    Assert.Empty(https requests)
    Assert.Contains("no session summary", text tried "summaryNote" + " " + (match tried.Summary with | Unavailable w -> w | _ -> ""))

[<Fact>]
let ``a player who sends the command anyway is refused and nothing is asked of the host`` () =
    let model, requests = event (player ()) "openSummary"
    Assert.Empty(https requests)
    Assert.Equal(Unavailable "Only a game master can see the session summary.", model.Summary)
    Assert.False(flag model "summaryLoaded")
    Assert.False(flag model "showSummary")
    Assert.Equal("", text model "summaryNote")

[<Fact>]
let ``opening asks the host for the room's summary and shows everything it provides`` () =
    let model, (id, verb, url) = opened (gm ())
    Assert.Equal("GET", verb)
    Assert.EndsWith("/api/rooms/r1/summary", url)
    Assert.Contains("Reading", text model "summaryNote")
    let model = answer model id 200 (Codec.encode body)
    Assert.True(flag model "summaryLoaded")
    Assert.Equal("Summary of Gallery night", text model "summaryTitle")
    Assert.Contains("3 exchanges in 1 encounter", text model "summaryExchanges")
    Assert.Contains("2026-12-01 20:30 UTC", text model "summaryTimes")
    Assert.Equal<string list>([ "aevor-starter revision 1" ], rows model "summaryRules" |> List.map (fun r -> r["text"]))
    Assert.Contains("Outcome: The party got through.", (rows model "summaryEncounters").Head["text"])
    let flags = rows model "summaryFlags"
    Assert.Contains("Rule lookup", flags.Head["text"])
    Assert.Contains("During The gatehouse, exchange 2", flags.Head["text"])
    Assert.Contains("aevor-starter revision 1", flags.Head["text"])
    Assert.Equal("Explained: The draw rule was unclear.", flags.Head["note"])
    Assert.Equal("No explanation given.", flags[1]["note"])
    let u = (rows model "summaryUncertainties").Head
    Assert.Contains("Rule 4.2", u["text"])
    Assert.Contains("Draw until satisfied.", u["text"])
    Assert.Contains("Read as: Draw two.", u["note"])
    Assert.Contains("assisted run", text model "summaryBlind")
    Assert.Equal<string list>([ "Explained the draw rule." ], rows model "summaryAssistance" |> List.map (fun r -> r["text"]))
    let rulings = rows model "summaryRulings"
    Assert.Contains("It was draw three.", rulings.Head["note"])
    Assert.Equal("Not corrected.", rulings[1]["note"])
    Assert.Equal("Ann: I liked the pace.", (rows model "summaryDebriefs").Head["text"])
    Assert.False(flag model "summaryNoFlags")

[<Fact>]
let ``an empty summary says what is absent instead of showing nothing`` () =
    let model, (id, _, _) = opened (gm ())
    let model = answer model id 200 (Codec.encode { body with Encounters = []; Flags = []; Uncertainties = []; Blind = None; Rulings = []; Corrections = []; Debriefs = []; Ended = None; Exchanges = 1 })
    for name in [ "summaryNoEncounters"; "summaryNoFlags"; "summaryNoUncertainties"; "summaryNoRulings"; "summaryNoDebriefs" ] do
        Assert.True(flag model name, name)
    Assert.Contains("not declared a blind playtest", text model "summaryBlind")
    Assert.Contains("Not ended yet", text model "summaryTimes")
    Assert.Contains("1 exchange in", text model "summaryExchanges")

[<Fact>]
let ``a refusal from the host is said plainly and loads nothing`` () =
    let model, (id, _, _) = opened (gm ())
    let refused = Codec.encode ({ Code = RejectionCode.notAuthorized; Message = "Only a game master can see the session summary." }: ProblemBody)
    let model = answer model id 403 refused
    Assert.False(flag model "summaryLoaded")
    Assert.Equal("Only a game master can see the session summary.", text model "summaryNote")
    Assert.True(model.Sync.Connected)

[<Fact>]
let ``hiding the summary drops it from the page`` () =
    let model, (id, _, _) = opened (gm ())
    let model = answer model id 200 (Codec.encode body)
    let model, _ = event model "closeSummary"
    Assert.False(flag model "summaryLoaded")
    Assert.Equal(NotAsked, model.Summary)

[<Fact>]
let ``losing the seat removes a held summary from the view`` () =
    let model, (id, _, _) = opened (gm ())
    let model = answer model id 200 (Codec.encode body)
    let gone = { model with Seat = None }
    Assert.False(flag gone "summaryLoaded")
    Assert.Empty(rows gone "summaryFlags")
