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

/// What a scenario needs from the rules package it plays under: the
/// definitions it refers to and the behaviour it depends on (decision 13,
/// DF-AEVOR-2026-0014). Launch checks every one against the room's pinned
/// package, so a revision that removed a card, a deck, a trigger or a
/// capability is refused even when it declares the scenario compatible.
type ScenarioRequirements =
    { Resources: string list
      Decks: string list
      /// Draw rules the scenario's play relies on (its triggers).
      DrawRules: string list
      Cards: CardDefinitionId list
      Capabilities: string list }

type Scenario =
    { Ref: ScenarioRef
      Name: string
      /// The revision the scenario was written for.
      Rules: PackageRevision
      /// Further revisions that declare themselves able to run it. Ancestry
      /// alone never suffices: a revision plays the scenario only if it is
      /// listed here (or is `Rules`) and passes `Requires`.
      Compatible: PackageRevision list
      Requires: ScenarioRequirements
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
