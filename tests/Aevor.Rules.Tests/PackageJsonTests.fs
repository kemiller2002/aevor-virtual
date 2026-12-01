module Aevor.Rules.Tests.PackageJsonTests

open System.IO
open Xunit
open Aevor.Contracts
open Aevor.Rules

let private root =
    let rec up (dir: DirectoryInfo) =
        if File.Exists(Path.Combine(dir.FullName, "App.slnx")) then dir.FullName else up dir.Parent

    up (DirectoryInfo(System.AppContext.BaseDirectory))

let private read name = File.ReadAllText(Path.Combine(root, "packages", name))

let private parsed json =
    match PackageJson.parse json with
    | Ok p -> p
    | Error e -> failwith e

[<Fact>]
let ``the preset round-trips through JSON unchanged (AV-010)`` () =
    Assert.Equal(Presets.starter, parsed (PackageJson.write Presets.starter))

[<Fact>]
let ``packages/aevor-starter.r1.json is the engine's own preset byte for byte (AV-009)`` () =
    Assert.Equal(PackageJson.write Presets.starter, read "aevor-starter.r1.json")
    Assert.Equal(Presets.starter, parsed (read "aevor-starter.r1.json"))

[<Fact>]
let ``the requirements examples load as a valid package and drive the planner`` () =
    let package = parsed (read "requirements-examples.r1.json")
    Assert.Equal(Fixtures.examplePackage, package)
    Assert.Empty(PackageValidation.validate package)
    let refill = package.DrawRules |> List.find (fun r -> r.Id = "refill")
    let cards = [ for i in 1..9 -> CardCopyId $"c{i}" ]
    let plan = DrawRules.plan (RandomSource.deterministic 1UL) refill (Some 5) cards [] [ for s, h in [ "a", 1; "b", 3; "c", 4 ] -> { Seat = SeatId s; Hand = h } : DrawRules.Recipient ]
    Assert.Equal<int list>([ 2; 0; 0 ], plan.Allocations |> List.map (fun a -> a.Cards.Length))

[<Fact>]
let ``the optional reward example keeps its offer policy`` () =
    let package = parsed (read "requirements-examples.r1.json")
    let reward = package.DrawRules |> List.find (fun r -> r.Id = "reward")
    Assert.Equal(Some { Keep = 1; Remainder = BottomOfSource }, reward.Offer)
    Assert.Equal(Fixed 3, reward.Quantity)

[<Fact>]
let ``every optional field round-trips`` () =
    let package =
        { Presets.starter with
            BasedOn = Some { Package = PackageId "base"; Revision = 1 }
            DicePresets = [ { Id = "x"; Label = "X"; Expression = { Groups = [ { Count = 2; Sides = 8 } ]; Modifier = -1; Operation = Some "keep" }; DegreeTable = Some "t" } ]
            Cards = [ { (Presets.starter.Cards.Head) with Timing = Some "after"; Cost = Some "1"; Flavor = Some "f" } ]
            Decks = [ { Id = "n"; Label = "N"; Kind = NamedPile "pile"; Custody = PhysicalCustody; Entries = [] } ]
            DrawRules =
              [ { Presets.starter.DrawRules.Head with
                    Uses = Some { Limit = 2; Scope = PerEncounter; CountZeroDraws = true }
                    Offer = Some { Keep = 2; Remainder = TopOfSource }
                    Visibility = Seats(set [ SeatId "a"; SeatId "b" ]) } ]
            Settings =
              { Seats = { LateJoin = NoOpeningDeal; Reclaim = RedealOpening; ControllerChange = RedealOpening }
                HandLimit = None
                PublicHandCounts = false
                PublicDiscardFaces = false
                ReactionPolicy = { WhoMayReact = "game-masters"; Priority = Some [ "play-card"; "spend" ] }
                Turns = TurnPolicy.conversational
                Groups = GroupPolicy.established } } 

    Assert.Equal(package, parsed (PackageJson.write package))

[<Fact>]
let ``an empty declared priority differs from none`` () =
    let with' p = { Presets.starter with Settings = { Presets.starter.Settings with ReactionPolicy = { WhoMayReact = "any-seat"; Priority = p } } }
    Assert.Equal(with' (Some []), parsed (PackageJson.write (with' (Some []))))
    Assert.Equal(with' None, parsed (PackageJson.write (with' None)))

[<Fact>]
let ``bad input is an error naming the field, never an exception (AV-012)`` () =
    let json = read "aevor-starter.r1.json"
    let expectError (changed: string) (fragment: string) =
        match PackageJson.parse changed with
        | Error e -> Assert.Contains(fragment, e)
        | Ok _ -> failwith "accepted"

    expectError "{ not json" "not valid JSON"
    expectError "{}" "is missing"
    expectError (json.Replace("\"occasion\": \"openingDeal\"", "\"occasion\": \"whenever\"")) "drawRules[0].occasion"
    expectError (json.Replace("\"minimum\": 0", "\"minimum\": \"zero\"")) "resources[0].minimum"
    expectError (json.Replace("\"custody\": \"digital\"", "\"custody\": \"magic\"")) "custody"
    expectError (json.Replace("\"name\": \"Aevor starter (provisional)\"", "\"name\": 5")) "$.name"
    expectError "[]" "wrong kind"

[<Fact>]
let ``turn policy and capabilities round-trip; the default writes nothing new (AV-037, AV-038)`` () =
    let package =
        { Presets.starter with
            Capabilities = [ { Id = "bite"; Label = "Bite"; Summary = "2 harm"; SuppressedBy = [ "muzzled" ] }; { Id = "nose"; Label = "Nose"; Summary = "Tracks"; SuppressedBy = [] } ]
            Settings =
                { Presets.starter.Settings with
                    Turns = { Order = Initiative; TimerSeconds = Some 45; NarrativePrompt = Some "What do you do?" }
                    Groups = GroupPolicy.established } } 

    let json = PackageJson.write package
    Assert.Equal(package, parsed json)
    Assert.Contains("\"order\":\"initiative\"", json.Replace(" ", ""))
    let untimed = { package with Settings = { package.Settings with Turns = { Order = Initiative; TimerSeconds = None; NarrativePrompt = None } } }
    Assert.Equal(untimed, parsed (PackageJson.write untimed))
    Assert.DoesNotContain("turns", PackageJson.write Presets.starter)
    Assert.DoesNotContain("capabilities", PackageJson.write Presets.starter)

[<Fact>]
let ``a group policy round-trips; a package that omits it keeps players from leaving (DF-AEVOR-2026-0020)`` () =
    let permitting = { Presets.starter with Settings = { Presets.starter.Settings with Groups = { PlayersMayLeave = true } } }
    let json = PackageJson.write permitting
    Assert.Equal(permitting, parsed json)
    Assert.Contains("\"playersMayLeave\":true", json.Replace(" ", ""))
    // The starter writes nothing new, and reads back as the established default.
    Assert.DoesNotContain("playersMayLeave", PackageJson.write Presets.starter)
    Assert.False((parsed (PackageJson.write Presets.starter)).Settings.Groups.PlayersMayLeave)
    Assert.Equal(GroupPolicy.established, (parsed (PackageJson.write Presets.starter)).Settings.Groups)

let private table basis =
    { Id = "t"
      Label = "T"
      Basis = basis
      Degrees =
        [ { Id = "failure"; Label = "Failure"; Summary = "It goes wrong."; AtLeast = None; AtMost = Some 6 }
          { Id = "partial"; Label = "Partial success"; Summary = "At a cost."; AtLeast = Some 7; AtMost = Some 9 }
          { Id = "success"; Label = "Success"; Summary = "Clean."; AtLeast = Some 10; AtMost = None } ] }

[<Fact>]
let ``item rules round-trip; a package without them writes nothing new (AV-042)`` () =
    let package =
        { Presets.starter with
            Items =
                [ { Card = CardDefinitionId "universal-1"; Restrictions = [ Undroppable; Untransferable ]; Conditions = [ "new"; "worn" ] }
                  { Card = CardDefinitionId "universal-2"; Restrictions = [ RecoverByGameMasterOnly ]; Conditions = [] } ] }

    Assert.Equal(package, parsed (PackageJson.write package))
    Assert.DoesNotContain("items", PackageJson.write Presets.starter)

[<Fact>]
let ``degree tables and the presets that reference them round-trip; a package without them writes nothing new (AV-024)`` () =
    let preset = { (Presets.starter.DicePresets.Head) with DegreeTable = Some "t" }

    for basis in [ RollTotal; OpposedMargin; TargetMargin ] do
        let package = { Presets.starter with DicePresets = [ preset ]; DegreeTables = [ table basis ] }
        Assert.Equal(package, parsed (PackageJson.write package))

    Assert.DoesNotContain("degree", PackageJson.write Presets.starter)
    Assert.DoesNotContain("degree", PackageJson.write { Presets.starter with Revision = Presets.starterRevision })

[<Fact>]
let ``revision 1 of the starter writes the same JSON as before degree tables existed (AV-024)`` () =
    // No `degreeTables` and no `degreeTable` property: the bytes of a package without tables do not change.
    let json = PackageJson.write Presets.starter
    Assert.DoesNotContain("degreeTable", json)
    Assert.DoesNotContain("degrees", json)
    Assert.Equal(Presets.starter, parsed json)

[<Fact>]
let ``a package that still has package-wide degrees is refused rather than silently losing them (AV-024)`` () =
    let json = (PackageJson.write Presets.starter).TrimEnd().TrimEnd('}') + ",\"degrees\":[]}"

    match PackageJson.parse json with
    | Error problem -> Assert.Contains("degreeTables", problem)
    | Ok _ -> failwith "expected the old key to be refused"

[<Fact>]
let ``a malformed degree table is refused by the reader with the field named (AV-024)`` () =
    let json = PackageJson.write { Presets.starter with DegreeTables = [ table RollTotal ] }
    let swap (pattern: string) (replacement: string) = System.Text.RegularExpressions.Regex.Replace(json, pattern, replacement)

    let broken =
        [ swap "\"rollTotal\"" "\"nearly\""
          swap "\"atLeast\":\\s*7" "\"atLeast\": \"seven\""
          swap "\"summary\":\\s*\"It goes wrong.\"" "\"summary\": 3" ]

    for text in broken do
        Assert.NotEqual<string>(json, text)

    for broken in broken do
        match PackageJson.parse broken with
        | Error problem -> Assert.StartsWith("$.", problem)
        | Ok _ -> failwith "expected the malformed table to be refused"


[<Fact>]
let ``an advancement's deck rule round-trips; a package without one writes nothing new, byte for byte (AV-148)`` () =
    let bare = { Id = "sharpen"; Label = "Sharpen"; Requires = []; Grants = []; ResourceChanges = []; Deck = None; Unlocks = []; Approval = NoApproval }
    let withoutRule = { Presets.starter with Advancements = [ bare ] }
    let json = PackageJson.write withoutRule
    Assert.DoesNotContain("\"deck\"", json)
    Assert.Equal(withoutRule, parsed json)
    Assert.Equal(json, PackageJson.write (parsed json))

    let entry (card: string) copies : DeckEntry = { Card = CardDefinitionId card; Copies = copies }

    let rule: DeckChangeRule =
        { Additions = [ entry "lantern" 2 ]
          Removals = [ entry "rope" 1 ]
          Swaps = [ { Out = CardDefinitionId "rope"; In = CardDefinitionId "lantern"; Copies = 1 } ]
          RequiresCards = [ entry "rope" 1 ]
          RequiresAdvancements = [ "scout" ]
          MinSize = Some 4
          MaxSize = Some 12
          Timing = ApplyImmediately }

    for r in [ rule; { rule with Additions = []; Removals = []; Swaps = []; RequiresCards = []; RequiresAdvancements = []; MinSize = None; MaxSize = None; Timing = NextSession } ] do
        let package = { Presets.starter with Advancements = [ { bare with Deck = Some r } ] }
        let written = PackageJson.write package
        Assert.Equal(package, parsed written)
        Assert.Equal(written, PackageJson.write (parsed written))

[<Fact>]
let ``a handoff policy round-trips with every action; a package without one writes nothing new (AV-042)`` () =
    let policy =
        { Injuries = Transform "scar"
          Resources = [ { Resource = "resolve"; Action = Reset } ]
          Consequences = Carry }

    let package = { Presets.starter with Handoff = Some policy }
    Assert.Equal(package, parsed (PackageJson.write package))

    for action in [ Carry; Reset; Expire; Transform "healed" ] do
        let p = { Presets.starter with Handoff = Some { policy with Injuries = action; Consequences = action } }
        Assert.Equal(p, parsed (PackageJson.write p))

    Assert.DoesNotContain("handoff", PackageJson.write Presets.starter)

let ``advancement unlocks and approval round-trip; absent they write nothing, byte for byte (AV-148, decision 16)`` () =
    let bare = { Id = "earned"; Label = "Earned"; Requires = []; Grants = []; ResourceChanges = []; Deck = None; Unlocks = []; Approval = NoApproval }
    let plain = PackageJson.write { Presets.starter with Advancements = [ bare ] }
    Assert.DoesNotContain("\"unlocks\"", plain)
    Assert.DoesNotContain("\"approval\"", plain)

    let unlocks =
        [ OccupationUnlock "scout"; ResourceUnlock("resolve", 3); AbilityUnlock "tracking"; AdvancementTakenUnlock "keen-eye"
          PossessionUnlock(CardDefinitionId "lantern"); ConditionUnlock "marked" ]

    let package = { Presets.starter with Advancements = [ { bare with Unlocks = unlocks; Approval = GameMasterApproval } ] }
    let written = PackageJson.write package
    Assert.Equal(package, parsed written)
    Assert.Equal(written, PackageJson.write (parsed written))
