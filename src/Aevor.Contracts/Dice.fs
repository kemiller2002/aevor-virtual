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
      /// The package-defined degree of success the total reached, if the
      /// pinned package defines degrees (AV-024).
      Degree: RolledDegree option
      Source: RollSource
      /// A reroll or correction links the roll it replaces; both remain
      /// visible (AV-022, AV-093).
      Replaces: RollId option }

type RollRequest =
    { Expression: DiceExpression
      Audience: Audience
      /// Faces supplied when the participant rolled physical dice.
      ManualFaces: int list option }
