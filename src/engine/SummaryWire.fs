namespace Aevor.Engine

open System
open Aevor.Contracts

/// The session summary the host serves a game master at
/// `GET /api/rooms/{room}/summary` (AV-067), as the client reads it. The
/// records mirror the server's field names (`Aevor.Research.SessionSummary`);
/// fields the screen does not show are left out and skipped on decode.
module SummaryWire =
    type FlagLine =
        { Flag: FlagId
          Name: string
          Kind: FrictionKind
          Encounter: string option
          Exchange: int option
          Rules: PackageRevision
          Explanation: string option }

    type UncertaintyLine =
        { Flag: FlagId
          Passage: Passage
          Interpretation: string
          Encounter: string option
          Exchange: int option }

    type BlindLine = { Packet: string; Assisted: bool; Assistance: string list }

    type EncounterLine = { Name: string; Exchanges: int; Outcome: string option }

    type CorrectionLine = { Explanation: string; AlreadyDisclosed: bool }

    type RulingLine = { Text: string; Corrections: CorrectionLine list }

    type DebriefLine = { Name: string; Text: string }

    type Body =
        { Name: string
          Started: DateTimeOffset option
          Ended: DateTimeOffset option
          Rules: PackageRevision list
          Exchanges: int
          Encounters: EncounterLine list
          Flags: FlagLine list
          Uncertainties: UncertaintyLine list
          Blind: BlindLine option
          Rulings: RulingLine list
          Corrections: CorrectionLine list
          Debriefs: DebriefLine list }

/// What the client holds of the game master's summary: nothing until asked,
/// and never for anyone but a game master (AV-067, AV-060).
type SummaryState =
    | NotAsked
    | Loading
    | Loaded of SummaryWire.Body
    | Unavailable of string
