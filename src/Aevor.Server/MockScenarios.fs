namespace Aevor.Server

open Aevor.Contracts
open Aevor.Rules
open Aevor.Table

/// The people of a mock table. Each scenario seats the same three.
type MockActor =
    | Gm
    | P1
    | P2

[<RequireQualifiedAccess>]
module MockActor =
    let all = [ Gm; P1; P2 ]

    /// The `seat=` value of a scenario address.
    let key =
        function
        | Gm -> "gm"
        | P1 -> "p1"
        | P2 -> "p2"

    let name =
        function
        | Gm -> "Marlowe"
        | P1 -> "Ann"
        | P2 -> "Bo"

    let ofKey (value: string) = all |> List.tryFind (fun a -> key a = value)

    let seat (actor: MockActor) = SeatId $"seat-mock-{key actor}"

/// One command of a scenario, chosen from the authoritative state it will
/// run against (it may need an id an earlier command created). None skips it.
type MockStep = TableState -> (MockActor * RoomCommand) option

/// A named, deterministic starting position (DF-AEVOR-2026-0021). Every
/// scenario is built by sending ordinary commands through the real pipeline.
type MockScenario =
    { Key: string
      Title: string
      Description: string
      Steps: MockStep list
      /// Faults armed whenever the scenario is built or reset.
      Faults: FaultPlan
      /// What a browser spec or a person should do with it.
      Viewport: string option }

[<RequireQualifiedAccess>]
module MockScenarios =
    let private always actor command : MockStep = fun _ -> Some(actor, command)

    /// Character names stay out of the ruleset: they only give each seat
    /// something to spend Resolve with.
    let private characters =
        [ always Gm (AddCharacter("Ann's investigator", Some(MockActor.seat P1)))
          always Gm (AddCharacter("Bo's investigator", Some(MockActor.seat P2))) ]

    /// A started session with the opening hands dealt.
    let private dealt =
        characters
        @ [ always Gm StartSession; always Gm (TriggerDraws(OpeningDeal, "mock-opening-1")) ]

    /// Starting an encounter reveals its shared card (rule `encounter-reveal`).
    let private encounter = [ always Gm (StartEncounter "The Collapsing Gallery") ]

    let private publicRoll: MockStep =
        always
            P1
            (RollDice
                { Expression = { Groups = [ { Count = 2; Sides = 6 } ]; Modifier = 0; Operation = None }
                  Audience = Table
                  ManualFaces = None
                  Preset = None })

    let private openWindow: MockStep =
        fun state -> state.Rolls |> Map.keys |> Seq.sort |> Seq.tryHead |> Option.map (fun roll -> Gm, OpenReactionWindow roll)

    let private offerToAnn = always Gm (OfferCards("mock-offer-1", "offer", MockActor.seat P1))

    /// Reject the first command, lose the second's acknowledgement, delay the third.
    let private flaky: FaultPlan = [ Commands, Reject; Commands, DropAcknowledgement; Commands, Delay 1500 ]

    let all: MockScenario list =
        [ { Key = "lobby"
            Title = "Parity table"
            Description =
              "A room with the game master, Ann and Bo seated and nothing started: the starting point of the mock-versus-PostgreSQL parity exchange."
            Steps = []
            Faults = []
            Viewport = None }
          { Key = "table"
            Title = "A game master and two players with an encounter card"
            Description =
              "Opening hands are dealt: Ann and Bo hold different private hands. The game master has revealed the shared encounter card."
            Steps = dealt @ encounter
            Faults = []
            Viewport = None }
          { Key = "reactions"
            Title = "A roll with a reaction window open"
            Description =
              "Ann has rolled in public and the game master has opened a reaction window. Ann can react with a card, Bo can spend Resolve, and the game master rules between them."
            Steps = dealt @ encounter @ [ publicRoll; openWindow ]
            Faults = []
            Viewport = None }
          { Key = "offer"
            Title = "A pending draw choice"
            Description =
              "The game master has offered Ann three cards to keep one from. The offer stays open across a pause, a lost connection and a reconnect."
            Steps = dealt @ [ offerToAnn ]
            Faults = []
            Viewport = None }
          { Key = "faults"
            Title = "A flaky network"
            Description =
              "The same table as the first scenario. Ann's next three commands meet a rejection, a lost acknowledgement and a delay, in that order; arm delayed updates at POST /api/mock/faults."
            Steps = dealt @ encounter
            Faults = flaky
            Viewport = None }
          { Key = "phone"
            Title = "A phone, large text and the keyboard"
            Description =
              "A reaction window is open on Ann's roll. Open it at 320 px width with text enlarged to 200% and play with the keyboard alone."
            Steps = dealt @ encounter @ [ publicRoll; openWindow ]
            Faults = []
            Viewport = Some "320x640, text 200%, keyboard only" } ]

    let find (key: string) = all |> List.tryFind (fun s -> s.Key = key)
