namespace Aevor.Contracts

/// What a campaign handoff does with one kind of thing it could carry into the
/// next room (AV-042, DF-AEVOR-2026-0017 v1.1.0): the pinned package says,
/// explicitly, for injuries, each resource and outstanding consequences.
type CarryAction =
    /// Kept as it is: an injury keeps its identity and condition, a resource its value (within its bounds), a consequence its text and scope.
    | Carry
    /// Back to the package's own value: an injury is healed, a resource takes the package's starting value once, a consequence is settled.
    | Reset
    /// Lapses at the end of the session: an injury fades, a resource drops to its minimum, a consequence ends. Recorded, not carried.
    | Expire
    /// Becomes the named thing: an injury becomes another named condition (keeping its identity), a consequence is carried under that heading. Not valid for a resource.
    | Transform of into: string

type ResourceCarry = { Resource: string; Action: CarryAction }

/// The package's handoff policy. Absent from a package, only possessions and
/// characters are carried (the shipped revisions behave exactly so).
type HandoffPolicy =
    { Injuries: CarryAction
      Resources: ResourceCarry list
      Consequences: CarryAction }

/// A lasting condition with the identity it keeps from room to room: derived
/// from the character and the condition when the handoff is committed.
type CarriedInjury = { Id: string; Condition: string }

/// What the policy does to one injury.
type InjuryEffect =
    { Injury: CarriedInjury
      Action: CarryAction
      /// The condition it has in the next room, or `None` when it does not carry.
      Becomes: string option }

/// What the policy does to one resource value: `After` is what the next room
/// is given, once.
type ResourceEffect =
    { Resource: string
      Before: int
      After: int
      Action: CarryAction }

type CharacterEffects =
    { Character: EntityId
      Injuries: InjuryEffect list
      Resources: ResourceEffect list }

/// Who may read a carried consequence. It never widens: a private consequence
/// stays with the owners of the named characters and the game masters.
type ConsequenceScope =
    | ScopeTable
    | ScopeOwnersOf of EntityId list

type ConsequenceEffect =
    { Id: ChoiceId
      Text: string
      Scope: ConsequenceScope
      Action: CarryAction
      /// The text carried, or `None` when it does not carry.
      Becomes: string option }

/// The effective result of the package's policy on a set of characters: what
/// the preview shows before commitment, what `HandoffEffectsRecorded` stores
/// and what the next room applies.
type HandoffEffects =
    { Handoff: HandoffId
      Policy: HandoffPolicy
      Characters: CharacterEffects list
      Consequences: ConsequenceEffect list }

/// What a game master sees before confirming: the possessions and, when the
/// package has a policy, the effects.
type HandoffPreview =
    { Handoff: Handoff
      Effects: HandoffEffects option }
