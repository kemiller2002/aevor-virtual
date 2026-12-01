module App.Engine.Tests.TurnTests

// Optional initiative order (AV-037) on the practice table: whose turn it is,
// the advisory countdown, the narrative prompt, ending a turn and the refusal
// of an out-of-turn action, from the model and its projection.

open System
open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = "?practice"; Hash = "" }
let private start hash = fst (Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Hash = hash }, None)))
let private send (model: Model) name value = fst (Update.step (Some model) (Event(name, None, Some value, None)))
let private click model name = send model name ""
let private keyed (model: Model) name key = fst (Update.step (Some model) (Event(name, Some key, None, None)))
let private value (model: Model) name = Project.view model |> List.find (fun (k, _) -> k = name) |> snd
let private text model name = match value model name with | View.Value(View.Text t) -> t | _ -> failwith name
let private flag model name = match value model name with | View.Value(View.Flag f) -> f | _ -> failwith name
let private rows model name = match value model name with | View.Items r -> r | _ -> failwith name

/// Bo at a practice table; the scripted GM sets the order Ada, then Bo.
let private ordered () =
    let bo = click (send (start "#/join/room-1") "joinName" "Bo") "claimSeat"
    click bo "rehearseGmSetsTurns"

[<Fact>]
let ``AV-037 conversational order shows no turn, and a real table offers no turn order to set`` () =
    let bo = click (send (start "#/join/room-1") "joinName" "Bo") "claimSeat"
    Assert.False(flag bo "hasTurns")
    Assert.False(flag bo "canEndTurnPlain" || flag bo "canEndTurnWithPrompt")
    // A real table's package is not known to the client yet: no order control, whatever the role.
    let real = { bo with Practice = false; Facts = { bo.Facts with Encounter = Some { Id = EncounterId "e"; Name = "E"; Exchange = 1; Card = None } } }
    Assert.Equal(None, Turns.policy real)
    Assert.False(flag real "canSetOrder")

[<Fact>]
let ``AV-037 the order, whose turn it is and the advisory countdown are shown`` () =
    let bo = ordered ()
    Assert.True(flag bo "hasTurns")
    Assert.Equal("It is Ada's turn.", text bo "turnNow")
    let order = rows bo "turnOrder" |> List.map (List.find (fst >> (=) "name") >> snd)
    Assert.Equal<View.Scalar list>([ View.Text "Ada"; View.Text "Bo" ], order)
    Assert.StartsWith("Advisory timer: ", text bo "countdown")
    Assert.Equal("Prompt: What does your character do, in a sentence?", text bo "turnPrompt")
    // Not Bo's turn: nothing for Bo to end.
    Assert.False(flag bo "canEndTurnWithPrompt")
    let deadline = bo.Facts.Turn.Value.Deadline.Value
    Assert.Equal("Advisory timer: 1 min 5 s left in this turn.", Turns.countdown (deadline.AddSeconds -65.0) deadline)
    Assert.Equal("Advisory timer: time is up. The game master may end this turn.", Turns.countdown (deadline.AddSeconds 1.0) deadline)

[<Fact>]
let ``AV-037 an out-of-turn roll is refused with the reason, and conversational play is not held`` () =
    let bo = click (ordered ()) "rollDice"
    match bo.Standing with
    | Declined why -> Assert.Contains("It is Ada's turn", why)
    | other -> failwithf "not declined: %A" other
    Assert.Empty bo.Facts.Rolls

[<Fact>]
let ``AV-037 the narrative prompt is answered before the turn ends, and the answer reaches the history`` () =
    let bo = click (ordered ()) "rehearseAdaEndsTurn"
    Assert.Equal("It is your turn (Bo).", text bo "turnNow")
    Assert.True(flag bo "canEndTurnWithPrompt")
    let refused = click bo "endTurn"
    match refused.Standing with
    | Declined why -> Assert.StartsWith("Answer the prompt before ending the turn", why)
    | other -> failwithf "not declined: %A" other
    let ended = click (send bo "turnNarration" "Bo lights the lamp.") "endTurn"
    Assert.Contains(ended.Facts.History, fun l -> l.Text = "Bo ended the turn: Bo lights the lamp.")
    Assert.Equal("It is Ada's turn.", text ended "turnNow")
    Assert.Equal("", ended.Draft.Narration)
    // Bo may roll in his own turn.
    Assert.NotEmpty (click (click ended "rehearseAdaEndsTurn") "rollDice").Facts.Rolls

[<Fact>]
let ``AV-037 a game master sets the order from the characters at the table`` () =
    let gm = click (send (send (start "#/create") "sessionName" "Night") "gmName" "Ann") "createRoom"
    let gm = click (click gm "rehearseJoin") "startEncounter"
    Assert.True(flag gm "canSetOrder")
    let ada = gm.Facts.Characters |> List.find (fun c -> c.Name = "Ada")
    let (EntityId key) = ada.Id
    let picked = keyed gm "pickTurn" key
    Assert.Equal<View.Scalar>(View.Text "Acts 1", rows picked "turnChoices" |> List.head |> List.find (fst >> (=) "position") |> snd)
    let set = click picked "setTurnOrder"
    Assert.Equal("It is Ada's turn.", text set "turnNow")
    Assert.False(flag set "canSetOrder")
    // The GM may end any turn; no answer is needed from the GM.
    Assert.True(flag set "canEndTurnWithPrompt")
    let ended = click set "endTurn"
    Assert.Contains(ended.Facts.History, fun l -> l.Text = "Ada's turn ended.")
