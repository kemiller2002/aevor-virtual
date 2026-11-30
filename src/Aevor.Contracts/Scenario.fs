namespace Aevor.Contracts

/// Scenarios, handouts and the shared scene (AV-137, AV-142..AV-144).

/// A scenario names its own version; launching it pins rules, characters,
/// decks, handouts and notes together (AV-137).
type ScenarioRef = { Id: string; Revision: int }

/// One revealable portion of a handout. An image portion must carry a
/// description covering the same information (AV-143).
type HandoutPortion =
    { Id: string
      Text: string
      Image: string option
      Description: string option }

type Handout =
    { Id: HandoutId
      Title: string
      Portions: HandoutPortion list }

/// A pregenerated character for a seat slot of the scenario.
type ScenarioCharacter =
    { Slot: string
      Name: string
      Resources: (string * int) list }

type Scenario =
    { Ref: ScenarioRef
      Name: string
      Rules: PackageRevision
      Characters: ScenarioCharacter list
      /// Names of prepared encounters, shown to the game master.
      Encounters: string list
      Handouts: Handout list
      GmNotes: string }

/// The parts of the shared scene view (AV-144).
type SceneField =
    | Location
    | People
    | Pressure
    | EstablishedFact of key: string
