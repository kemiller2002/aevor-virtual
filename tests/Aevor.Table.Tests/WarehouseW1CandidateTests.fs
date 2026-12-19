/// Tabletop "The Warehouse That Remembered", W1 candidate (aevor PT-067,
/// docs/parity/warehouse-w1-parity.md). A parity check only: the candidate's
/// 60 cards as a versioned fixture, the part of W1 that today's package schema
/// can hold as data, and tripwires on the parts it cannot. Nothing here is
/// shipped: the package below exists only in this test, is in no manifest and
/// cannot be chosen for a room. The published starter revisions are untouched.
module Aevor.Table.Tests.WarehouseW1CandidateTests

open System.Text.Json
open Microsoft.FSharp.Reflection
open Xunit
open Aevor.Contracts
open Aevor.Rules
open Aevor.Table
open Aevor.Tests
open Aevor.Table.Tests.Harness

type private FixtureCard =
    { Id: string
      Deck: string
      Name: string
      /// World: its labelled lines. Agency: its category and effect.
      Lines: (string * string) list }

let private fixturePath = "tests/fixtures/candidate/warehouse-w1/cards.w1.v1.json"

let private document = lazy (JsonDocument.Parse(Repository.read fixturePath))

let private text (element: JsonElement) (name: string) = element.GetProperty(name).GetString()

let private cards =
    lazy
        (document.Value.RootElement.GetProperty("cards").EnumerateArray()
         |> Seq.map (fun card ->
             { Id = text card "id"
               Deck = text card "deck"
               Name = text card "name"
               Lines =
                 match text card "deck" with
                 | "World" -> card.GetProperty("lines").EnumerateArray() |> Seq.map (fun line -> text line "label", text line "text") |> List.ofSeq
                 | _ -> [ text card "category", text card "effect" ] })
         |> List.ofSeq)

let private ofDeck deck = cards.Value |> List.filter (fun c -> c.Deck = deck)

// ---- The fixture's own schema ---------------------------------------------------

[<Fact>]
let ``the W1 card fixture is version 1, marked candidate and names the source it was copied from`` () =
    let root = document.Value.RootElement
    Assert.Equal("warehouse-w1-cards", text root "fixture")
    Assert.Equal(1, root.GetProperty("version").GetInt32())
    Assert.Equal("candidate", text root "status")
    let source = root.GetProperty "source"
    Assert.Equal("design/playtest/candidate/cards.json", text source "path")
    Assert.Matches("^[0-9a-f]{64}$", text source "sha256")
    Assert.Matches("^[0-9a-f]{40}$", text source "worktreeCommit")

[<Fact>]
let ``the W1 card fixture holds 24 World and 36 Agency cards with distinct ids`` () =
    Assert.Equal(60, cards.Value.Length)
    Assert.Equal<string list>([ for n in 1..24 -> $"W%02d{n}" ], ofDeck "World" |> List.map _.Id)
    Assert.Equal<string list>([ for n in 1..36 -> $"A%02d{n}" ], ofDeck "Agency" |> List.map _.Id)
    Assert.Equal(60, cards.Value |> List.map _.Id |> List.distinct |> List.length)
    Assert.All(cards.Value, fun card -> Assert.False(System.String.IsNullOrWhiteSpace card.Name))

[<Fact>]
let ``every World card has Encounter, Reward, Resonance and Legacy lines, and every Agency card one of six categories`` () =
    for card in ofDeck "World" do
        Assert.Equal<string list>([ "Encounter"; "Reward"; "Resonance"; "Legacy" ], card.Lines |> List.map fst)
        Assert.All(card.Lines, fun (_, line) -> Assert.False(System.String.IsNullOrWhiteSpace line))

    let categories = ofDeck "Agency" |> List.countBy (fun card -> fst card.Lines.Head) |> List.sortBy fst

    Assert.Equal<(string * int) list>(
        [ "Cooperation", 6; "Knowledge", 6; "Narrative", 6; "Opportunity", 6; "Performance", 6; "Protection", 6 ],
        categories
    )

    Assert.All(ofDeck "Agency", fun card -> Assert.False(System.String.IsNullOrWhiteSpace(snd card.Lines.Head)))

[<Fact>]
let ``three W1 card names are used twice, so a name alone does not identify a card (AV-054)`` () =
    let repeated = cards.Value |> List.countBy _.Name |> List.filter (fun (_, n) -> n > 1) |> List.map fst |> List.sort
    Assert.Equal<string list>([ "A Debt Remembered"; "Familiar Ground"; "The Missing Piece" ], repeated)

// ---- What today's package schema can hold ---------------------------------------

let private definition (card: FixtureCard) : CardDefinition =
    { Id = CardDefinitionId card.Id
      Name = card.Name
      CardType = card.Deck.ToLowerInvariant()
      // The schema has one effect text: a World card's four lines and an
      // Agency card's category are flattened into it (a recorded mismatch).
      Effect = card.Lines |> List.map (fun (label, line) -> $"{label}: {line}") |> String.concat "\n"
      Timing = None
      Cost = None
      Flavor = None
      Art = None
      TextOnly = true }

let private d20 modifier : DiceExpression = { Groups = [ { Count = 1; Sides = 20 } ]; Modifier = modifier; Operation = None }

let private drawRule id occasion source quantity shortage hand visibility : DrawRule =
    { Id = id; Occasion = occasion; Source = source; Quantity = quantity; Mandatory = true
      Shortage = shortage; HandLimit = hand; DealOrder = OneCardPerRound; Uses = None; Offer = None
      Bonuses = []; Cost = None; Replacement = None; Visibility = visibility }

/// The part of W1 that is data today. Every value is the candidate's trial
/// choice, not an adopted Aevor rule. The Resolve maximum is this fixture's
/// bound only: W1 banks Resolve and names no cap.
let private candidate: RulesPackage =
    { Presets.starter with
        Revision = { Package = PackageId "test-only-warehouse-w1-candidate"; Revision = 1 }
        Name = "Warehouse W1 candidate (test fixture, not shipped)"
        Resources = [ { Id = "resolve"; Label = "Resolve"; Minimum = 0; Maximum = 99; Starting = 3 } ]
        DicePresets =
          [ { Id = "d20-specialty"; Label = "d20 +5, your specialty"; Expression = d20 5; DegreeTable = Some "margin-of-five" }
            { Id = "d20-within-reach"; Label = "d20 +2, another action within reach"; Expression = d20 2; DegreeTable = Some "margin-of-five" } ]
        DegreeTables =
          [ { Id = "margin-of-five"
              Label = "Against the target"
              Basis = TargetMargin
              Degrees =
                [ { Id = "short-by-five"; Label = "Missed by five or more"; Summary = "The worse risk agreed before the roll."; AtLeast = None; AtMost = Some -5 }
                  { Id = "short"; Label = "Missed"; Summary = "The ordinary stake."; AtLeast = Some -4; AtMost = Some -1 }
                  { Id = "met"; Label = "Met the target"; Summary = "The goal."; AtLeast = Some 0; AtMost = Some 4 }
                  { Id = "by-five"; Label = "Beat the target by five or more"; Summary = "The goal and the extra benefit agreed before the roll."; AtLeast = Some 5; AtMost = None } ] } ]
        Cards = cards.Value |> List.map definition
        Decks =
          [ { Id = "world"; Label = "World"; Kind = EncounterDeck; Custody = DigitalCustody; Entries = ofDeck "World" |> List.map (fun c -> { Card = CardDefinitionId c.Id; Copies = 1 }) }
            { Id = "agency"; Label = "Agency"; Kind = SharedDeck; Custody = DigitalCustody; Entries = ofDeck "Agency" |> List.map (fun c -> { Card = CardDefinitionId c.Id; Copies = 1 }) } ]
        DrawRules =
          [ drawRule "starting-hand" OpeningDeal "agency" (Fixed 2) PartialFulfilment DrawToCapacity (Seats Set.empty)
            drawRule "world-card" StartOfExchange "world" (Fixed 1) RecycleDiscards DrawToCapacity Table
            drawRule "earned-draw" GameMasterAward "agency" (Fixed 1) RecycleDiscards DrawThenDiscard (Seats Set.empty) ]
        Settings = { Presets.starter.Settings with HandLimit = Some 3 } }

let private catalog (revision: PackageRevision) =
    if revision = candidate.Revision then Some candidate else Presets.find revision

let private play (events: EventEnvelope list) (issuer: SeatId) (command: RoomCommand) =
    let env = envelope issuer command

    Decider.decideWith catalog (contextFor events) (Decider.fold events) env
    |> Result.map (append events issuer env.CommandId)

let private go events issuer command = play events issuer command |> ok

let private table () =
    let created = go [] gm (CreateRoom("The river door", candidate.Revision, None))
    let seated = [ ada; ben; cy ] |> List.fold (fun events seat -> go events seat (ClaimSeat $"{seat}")) created
    go (go seated gm StartSession) gm (TriggerDraws(OpeningDeal, "before-you-go-in"))

[<Fact>]
let ``the data part of W1 is a valid package, and it is not one of the published ones`` () =
    Assert.Empty(PackageValidation.validate candidate)
    Assert.DoesNotContain(candidate.Revision, Presets.builtIn |> List.map _.Revision)
    Assert.DoesNotContain("warehouse", Repository.read "packages/manifest.json")

[<Fact>]
let ``W1 as data: three Resolve, two private Agency cards each from one shared deck, one World card per exchange`` () =
    let dealt = table ()
    let s = state dealt

    for seat in [ ada; ben; cy ] do
        Assert.Equal(2, (TableState.hand seat s).Length)

    Assert.Equal(30, (TableState.order (PileId "agency") s).Length)
    // A hand card reaches its holder and nobody else, the game master included.
    let moves = dealt |> List.filter (fun e -> match e.Event with CardMoved(_, _, InHand _) -> true | _ -> false)
    Assert.Equal(6, moves.Length)
    Assert.All(moves, fun e -> match e.Event, e.Audience with
                               | CardMoved(_, _, InHand seat), Seats seats -> Assert.Equal<Set<SeatId>>(set [ seat ], seats)
                               | _ -> failwith $"a hand card went to {e.Audience}")

    let character = go dealt gm (AddCharacter("The negotiator", Some ada))
    let negotiator = (state character).Characters.Keys |> Seq.head
    Assert.Equal(3, Entities.balance candidate (state character) negotiator "resolve")

    let started = go character gm (StartEncounter "On the floor")
    let encounter = (state started).ActiveEncounter.Value
    Assert.True((state started).Encounters[encounter].Card.IsNone)
    let first = go started gm (AdvanceExchange encounter)
    let second = go first gm (AdvanceExchange encounter)
    let shown events = (state events).Encounters[encounter].Card.Value
    Assert.NotEqual(shown first, shown second)
    Assert.StartsWith("W", (let (CardDefinitionId id) = (shown second).Definition in id))
    Assert.Equal(22, (TableState.order (PileId "world") (state second)).Length)
    Assert.Equal<CardCopyId list>([ (shown first).Id ], TableState.order (PileId "world/discard") (state second))

[<Fact>]
let ``W1 as data: 12, 18 and 25 are the game master's targets and a margin of five is a degree`` () =
    let dealt = table ()

    let settle faces modifier preset target =
        let rolled = go dealt ada (RollDice { Expression = d20 modifier; Audience = Table; ManualFaces = Some [ faces ]; Preset = Some preset })
        let roll = (state rolled).Rolls.Keys |> Seq.head
        let settled = go rolled gm (ResolveAgainstTarget(roll, target, Table))
        added rolled settled |> List.pick (fun e -> match e.Event with TargetResolved r -> Some(r.Margin, r.Degree |> Option.map _.Id) | _ -> None)

    // The witness at the gate, without the paid die: 9 + 5 against 18.
    Assert.Equal((-4, Some "short"), settle 9 5 "d20-specialty" 18)
    Assert.Equal((0, Some "met"), settle 7 5 "d20-specialty" 12)
    Assert.Equal((5, Some "by-five"), settle 16 2 "d20-within-reach" 13)
    Assert.Equal((-8, Some "short-by-five"), settle 12 5 "d20-specialty" 25)

// ---- Tripwires: what W1 needs and the table does not do yet ---------------------
// Each of these states today's behaviour. When one fails, the gap it names has
// closed or moved: update docs/parity/warehouse-w1-parity.md with it.

[<Fact>]
let ``tripwire: the dice operations are the seven the parity matrix lists, none of them a chained or paid extension`` () =
    let operations = FSharpType.GetUnionCases typeof<DiceRules.Operation> |> Array.map _.Name |> List.ofArray
    Assert.Equal<string list>([ "KeepHighest"; "KeepLowest"; "DropHighest"; "DropLowest"; "SuccessesAtLeast"; "TotalAtLeast"; "Explode" ], operations)

[<Fact>]
let ``tripwire: draw then discard to three draws the fourth card and asks for no discard (AV-111)`` () =
    let dealt = table ()
    let third = go dealt gm (AwardCards("earned-1", "earned-draw", ada, 1))
    Assert.Equal(3, (TableState.hand ada (state third)).Length)
    let fourth = go third gm (AwardCards("earned-2", "earned-draw", ada, 1))
    Assert.Equal(4, (TableState.hand ada (state fourth)).Length)
    // Nothing waits on a discard: the table goes on with four cards in a hand limited to three.
    Assert.Empty((state fourth).Choices |> Map.filter (fun _ c -> c.Resolution.IsNone))
    Assert.True((play fourth ada (PlayCard(TableState.hand ada (state fourth) |> List.head))).IsOk)

[<Fact>]
let ``tripwire: a card can be passed to another player in the middle of an exchange`` () =
    let dealt = table ()
    let started = go dealt gm (StartEncounter "On the floor")
    let exchange = go started gm (AdvanceExchange((state started).ActiveEncounter.Value))
    let card = TableState.hand ada (state exchange) |> List.head
    Assert.True((play exchange ada (TransferCard(card, ben))).IsOk)
    // A pause is not a section boundary on the table either: nothing moves while paused.
    Assert.Equal(RejectionCode.roomPaused, refusalCode (play (go exchange gm PauseSession) ada (TransferCard(card, ben))))

[<Fact>]
let ``tripwire: one seat can commit Resolve to a window more than twice and react more than once`` () =
    let dealt = table ()
    let character = go dealt gm (AddCharacter("The researcher", Some ada))
    let researcher = (state character).Characters.Keys |> Seq.head
    let rolled = go character ada (RollDice { Expression = d20 5; Audience = Table; ManualFaces = Some [ 9 ]; Preset = Some "d20-specialty" })
    let opened = go rolled gm (OpenReactionWindow((state rolled).Rolls.Keys |> Seq.head))
    let window = (state opened).ReactionWindows.Keys |> Seq.head

    let committed =
        [ 1; 2; 3 ] |> List.fold (fun events amount -> go events ada (SubmitReaction(window, SpendResource(researcher, "resolve", amount)))) opened

    Assert.Equal(3, (state committed).ReactionWindows[window].Intentions.Length)
