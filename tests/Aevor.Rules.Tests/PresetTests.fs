module Aevor.Rules.Tests.PresetTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

let private kinds (problems: PackageProblem list) = problems |> List.map _.Kind

[<Fact>]
let ``the ready-to-play preset validates with no problems (AV-009, AV-012)`` () =
    Assert.Empty(PackageValidation.validate Presets.starter)
    Assert.Equal(Some Presets.starter, Presets.find Presets.starterRevision)

[<Fact>]
let ``an unknown revision finds no package`` () =
    Assert.True((Presets.find { Package = PackageId "nope"; Revision = 1 }).IsNone)

[<Fact>]
let ``two rooms can use different definitions at once (AV-010)`` () =
    let tuned =
        { Presets.starter with
            Revision = { Presets.starterRevision with Revision = 2 }
            BasedOn = Some Presets.starterRevision
            Resources = [ { Id = "resolve"; Label = "Grit"; Minimum = 0; Maximum = 9; Starting = 6 } ] }

    Assert.Empty(PackageValidation.validateWith [ Presets.starterRevision ] tuned)
    Assert.NotEqual<int>(Presets.starter.Resources.Head.Maximum, tuned.Resources.Head.Maximum)

[<Fact>]
let ``a base revision that is not available is a missing reference (AV-014)`` () =
    let house =
        { Presets.starter with
            Revision = { Presets.starterRevision with Revision = 2 }
            BasedOn = Some Presets.starterRevision }

    Assert.Equal<PackageProblemKind list>([ MissingReference ], kinds (PackageValidation.validateWith [] house))

[<Fact>]
let ``a revision cannot be based on itself or a later one`` () =
    let bad = { Presets.starter with BasedOn = Some Presets.starterRevision }
    Assert.Contains(IncompatibleVersion, kinds (PackageValidation.validate bad))
    Assert.Contains(IncompatibleVersion, kinds (PackageValidation.validate { Presets.starter with Revision = { Presets.starterRevision with Revision = 0 } }))

[<Fact>]
let ``an unsupported dice operation is reported with its field (AV-012)`` () =
    let preset =
        { Id = "keep"
          Label = "Keep"
          Expression = { Groups = [ { Count = 4; Sides = 6 } ]; Modifier = 0; Operation = Some "keep-highest-3" }
          DegreeTable = None }

    let problems = PackageValidation.validate { Presets.starter with DicePresets = [ preset ] }
    Assert.Contains({ Field = "dicePresets[keep]"; Kind = UnsupportedOperation; Detail = "Operation 'keep-highest-3' is not supported by this rules engine." }, problems)

[<Fact>]
let ``out-of-bounds dice presets, copies and hand limits are invalid ranges`` () =
    let huge =
        { Id = "huge"; Label = "Huge"; Expression = { Groups = [ { Count = 500; Sides = 6 } ]; Modifier = 0; Operation = None }; DegreeTable = None }

    let zeroCopies =
        { (Presets.starter.Decks.Head) with Entries = [ { Card = CardDefinitionId "universal-1"; Copies = 0 } ] }

    let package =
        { Presets.starter with
            DicePresets = [ huge ]
            Decks = zeroCopies :: Presets.starter.Decks.Tail
            Settings = { Presets.starter.Settings with HandLimit = Some 0 } }

    let fields = PackageValidation.validate package |> List.filter (fun p -> p.Kind = InvalidRange) |> List.map _.Field
    Assert.Contains("dicePresets[huge]", fields)
    Assert.Contains("decks[personal].entries", fields)
    Assert.Contains("settings.handLimit", fields)

[<Fact>]
let ``a refill target above the hand limit is rejected`` () =
    let rules = Presets.starter.DrawRules |> List.map (fun r -> if r.Id = "exchange-refill" then { r with Quantity = RefillTo 9 } else r)
    let problems = PackageValidation.validate { Presets.starter with DrawRules = rules }
    Assert.Contains("drawRules[exchange-refill].quantity", problems |> List.map _.Field)

[<Fact>]
let ``reaction policy values are checked`` () =
    let policy priority who = { WhoMayReact = who; Priority = priority }
    let check p = PackageValidation.validate { Presets.starter with Settings = { Presets.starter.Settings with ReactionPolicy = p } }
    Assert.Empty(check (policy (Some [ "play-card"; "spend:resolve" ]) "any-seat"))
    Assert.Contains(UnsupportedOperation, kinds (check (policy None "everyone")))
    Assert.Contains(MissingReference, kinds (check (policy (Some [ "spend:grit" ]) "any-seat")))
    Assert.Contains(InvalidRange, kinds (check (policy (Some []) "any-seat")))
    Assert.Contains(DuplicateIdentifier, kinds (check (policy (Some [ "play-card"; "play-card" ]) "any-seat")))

[<Fact>]
let ``a rule cannot draw from a discard pile`` () =
    let decks = { Id = "dump"; Label = "Dump"; Kind = DiscardPile; Custody = DigitalCustody; Entries = [] } :: Presets.starter.Decks
    let problems = PackageValidation.validate { Presets.starter with Decks = decks }
    Assert.Contains("decks[dump].kind", problems |> List.map _.Field)

[<Fact>]
let ``the starter scenario launches on revision 1 and on revision 2, which is based on it, and on no unrelated revision (AV-137, DF-AEVOR-2026-0014)`` () =
    let seats = set [ SeatId "a"; SeatId "b" ]
    let assignments = [ "first", SeatId "a"; "second", SeatId "b" ]
    let problems package = ScenarioRules.validate package seats assignments Scenarios.starter
    Assert.Empty(problems Presets.starter)
    Assert.Empty(problems Presets.starterR2)
    let unrelated = { Presets.starter with Revision = { Presets.starterRevision with Revision = 7 } }
    Assert.Contains("rules", problems unrelated |> List.map _.Field)
