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

/// An optional effect, an unresolved outcome or a proposed fictional detail
/// awaiting a decision (AV-024, AV-033, AV-041).
type ChoiceKind =
    | OptionalEffect
    | UnresolvedOutcome
    | ProposedDetail

type ChoiceResolution =
    | ChoiceAccepted
    | ChoiceDeclined
    | ChoiceAmended of text: string
    | ChoiceRuled of RulingId

/// How long a condition or temporary modifier lasts (AV-040).
type ConditionExpiry =
    | Lasting
    | UntilEndOfExchange
    | UntilEndOfEncounter

type NotebookKind =
    | NoteEntry
    | TheoryEntry

type CarriedCharacter =
    { Name: string
      Resources: (string * int) list
      Conditions: string list
      Possessions: string list }

/// What carries into the next session (AV-042).
type CarryOver =
    { Characters: CarriedCharacter list
      Consequences: string list }
