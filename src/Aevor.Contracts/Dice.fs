namespace Aevor.Contracts

/// One group of identical dice in a pool, e.g. 3d6 (AV-018, AV-023).
type DiceGroup = { Count: int; Sides: int }

/// A bounded dice expression: groups plus a flat modifier. Package-defined
/// operations (keep/drop, thresholds, exploding) are named by the package and
/// interpreted by the rules engine (AV-016, AV-023).
type DiceExpression =
    { Groups: DiceGroup list
      Modifier: int
      Operation: string option }

/// Where the faces came from: sampled once by the server, or entered by a
/// participant who rolled physical dice (AV-019, AV-020).
type RollSource =
    | ServerSampled
    | PlayerEntered of SeatId

type DieFace = { Sides: int; Face: int }

/// The named degree of success a package assigns to a roll's total (AV-024).
/// The label is copied from the pinned package when the roll is made, so the
/// stored roll replays as it was played whatever the package later says.
type RolledDegree = { Id: string; Label: string }

/// The preset a roll was made with, and what it was pinned to at that moment
/// (AV-024, DF-AEVOR-2026-0015): the preset's id, the package revision it was
/// read from and the degree table it named. Copied when the roll is made, so
/// the roll replays as it was played whatever any package later says. Absent
/// on a plain roll.
type RolledPreset =
    { Id: string
      Rules: PackageRevision
      DegreeTable: string option }

/// The stored outcome of a roll. Raw faces, modifier, total and the
/// interpreted outcome are kept separately (AV-020). A retry of the same
/// command returns this same value (AV-019).
type DiceResult =
    { Roll: RollId
      Expression: DiceExpression
      Faces: DieFace list
      Modifier: int
      Total: int
      Interpretation: string option
      /// The degree of success the total reached under the degree table of
      /// the preset the roll used (AV-024). Absent on a plain roll, on a
      /// preset without a table and while an opposed check is unresolved.
      Degree: RolledDegree option
      /// The preset the roll used, if any (DF-AEVOR-2026-0015). Absent
      /// properties are omitted from the JSON, so older rolls decode unchanged.
      Preset: RolledPreset option
      Source: RollSource
      /// A reroll or correction links the roll it replaces; both remain
      /// visible (AV-022, AV-093).
      Replaces: RollId option }

/// The settlement of a roll against a fixed difficulty (decision 15):
/// `Margin` is the roll's total minus the game master's target, and `Degree`
/// is copied from the preset's declared `TargetMargin` table.
type TargetResult =
    { Roll: RollId
      Target: int
      Margin: int
      Degree: RolledDegree option }

type RollRequest =
    { Expression: DiceExpression
      Audience: Audience
      /// Faces supplied when the participant rolled physical dice.
      ManualFaces: int list option
      /// The id of a dice preset of the room's pinned package. The expression
      /// must be that preset's; its degree table, if it names one, applies to
      /// this roll and to no other (AV-024, DF-AEVOR-2026-0015). `None` is a
      /// plain roll: faces, modifier and total, nothing more.
      Preset: string option }

/// The result of comparing two stored rolls for an opposed check (AV-023,
/// AV-024). `Margin` is the first total minus the second, so it is negative
/// when the second roll won. `Degree` is copied from the first roll's degree
/// table when that table's basis is the opposed margin.
type OpposedResult =
    { First: RollId
      Second: RollId
      Margin: int
      Degree: RolledDegree option }
