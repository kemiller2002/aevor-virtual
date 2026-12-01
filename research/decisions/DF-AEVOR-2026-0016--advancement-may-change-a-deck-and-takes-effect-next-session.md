---
id: DF-AEVOR-2026-0016
title: An advancement may change a character's deck; the change commits with the advancement and takes effect next session unless the package says otherwise
status: accepted
version: 1.1.0
created: 2026-12-01
updated: 2026-12-01
owners:
  - aevor-virtual
review_cycle: on-trigger
supersedes: []
superseded_by: []
related_documents:
  - docs/requirements.md
  - docs/architecture/command-event-model.md
  - docs/architecture/authorization-and-visibility.md
tags: [advancement, decks, packages, replay]
provenance:
  contributions:
    EXE-20261201T131839109Z-f7d35e7f:
      operations: [created]
      at: 2026-12-01T13:33:21Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "WI-0202 owner decision 3"
    EXE-20261201T182239335Z-d27422a7:
      operations: [modified]
      at: 2026-12-01T18:31:35Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "WI-0232 owner decision 16"
---
# DF-AEVOR-2026-0016 — An advancement may change a character's deck; the change commits with the advancement and takes effect next session unless the package says otherwise

- **Date:** 2026-12-01
- **Status:** accepted (owner decision, 2026-12-01)
- **Work items:** WI-0202 (decision 3), WI-0232 (decision 16)
- **Requirements:** AV-148 (AV-147 shares the deck-list helper)

## Context

`AdvanceCharacter` applies a package `Advancement` (grants and resource changes) and records `CharacterAdvanced` and `DeckListSnapshotted`. The snapshot's `before` always equalled `after` because no advancement could change a deck. The owner's open question (sprint log, 2026-12-01) was "may an advancement change the deck".

## Decision (owner, verbatim)

Allow advancement to change a character's deck.

- The pinned package defines permitted additions, removals, swaps, prerequisites, and size limits.
- Validate and commit the character advancement and deck change together.
- Preserve the before-and-after deck lists and the effective session.
- By default, an advancement updates the deck for the next session.
- An active hand, draw pile, or outstanding offer changes only through an explicit in-session rule and a recorded action.
- Test: a legal swap; an illegal removal that leaves the entire build unchanged; replay of a session played before advancement.

## Decision 16 (owner, 2026-12-01, verbatim)

Advancement choices:
- Let players choose among legal advancement options for characters they control.
- The package defines eligibility, timing, and whether GM approval is required.
- Apply the advancement and deck change atomically at the configured boundary.
- Preserve GM administration and recorded overrides.
- Occupation is an optional prerequisite or source of an option. Experience, relationships, training, discoveries and supernatural consequences may also unlock advancement.
- Test: an occupational option, and an earned option available across occupations.

### Shapes added by decision 16

1. **Eligibility as package data.** `Advancement.Unlocks: AdvancementUnlock list` names what makes an option available: `OccupationUnlock`, `ResourceUnlock(resource, atLeast)` (experience, relationships), `AbilityUnlock` (training), `AdvancementTakenUnlock` and `PossessionUnlock` (discoveries), `ConditionUnlock` (supernatural consequences). A character may take an option when every `Requires` ability is held and it holds any unlock; an option with no unlocks stays open to every character meeting `Requires`, so earlier packages behave as before. Occupation is one source among others, never required.
2. **Approval as package data.** `Advancement.Approval: NoApproval | GameMasterApproval`. Both new fields are omitted from package JSON when default, so packages without them stay byte-identical.
3. **Timing.** The configured boundary is the deck rule's `Timing` (decision 3): the advancement and its deck change are one decision, and the deck change takes effect at that boundary. The character part of an advancement has no separate boundary.
4. **Player choice and approval.** A player sends `AdvanceCharacterWithDeck` for a character she controls. When the package requires approval the table records `AdvancementRequested` and changes nothing; a game master answers with `ApproveAdvancement` (applied exactly like the original command, re-checked against the table as it is now) or `RejectAdvancement` (reason recorded). Both answers are recorded as `AdvancementDecided`.
5. **GM administration and overrides.** A game master may advance a character past eligibility and approval with `OverrideAdvancement`, which records `AdvancementOverridden` with the reason and what was unmet.
6. **Visibility.** Requests, decisions and overrides reach the character's owner and game masters only. A player's rules package lists only the options one of her own characters can take or has taken (replacing the earlier prerequisite-only filter).

## Shapes (decision 3)

1. **Package data.** `Advancement.Deck: DeckChangeRule option` (absent for every shipped package, and then absent from the JSON, byte for byte). The rule lists the permitted `Additions`, `Removals` and `Swaps` (each with the most copies it may move), `RequiresCards` (copies the deck must already hold), `RequiresAdvancements` (earlier advancements the character took), `MinSize`/`MaxSize` (deck copies after the change) and `Timing`: `NextSession` (default) or `ApplyImmediately`, the package's explicit in-session rule.
2. **Command.** A new case, `AdvanceCharacterWithDeck(entity, advancement, DeckChoice)`. The player (or a game master) chooses within what the rule permits. `AdvanceCharacter` keeps its meaning: an advancement with no deck change.
3. **Events.** `DeckChangeScheduled` (the pending change and its effective session) and `DeckChangeApplied` (every copy created, every copy retired with the zone it left, the removals still outstanding, and whether it was the scheduled start of a session or the in-session rule). `DeckListSnapshotted` keeps its shape: `before` and `after` now really differ, `session` is the effective session, and a pending change counts in `after` and in a later advancement's `before`. All three reach the owner and game masters only.
4. **Atomicity.** The decider returns every event (resource changes, `CharacterAdvanced`, the snapshot and the deck events) or one refusal, so a refused change leaves character, deck and resources untouched.
5. **Next session by default.** `DeckChangeScheduled` moves nothing: hand, draw pile and offers are untouched. `SessionStarted` or `SessionReopened` applies it. At that boundary only copies resting in the owner's draw or discard pile are retired; a removal whose copies are in a hand, in play or in an offer stays pending and is reported as outstanding. Additions are created at the bottom of the owner's draw pile and the pile is reshuffled with a recorded `PileOrderSet`.
6. **Explicit in-session rule.** Under `ApplyImmediately` the change applies in the same decision as one `DeckChangeApplied` naming each copy moved and where it was; copies in a hand, in play or removed may be retired, copies in an outstanding offer may not (the change is refused).
7. **Retired copies are history.** A retired copy stays in `TableState.Cards` (zone `RemovedFromPlay`) and in a `Retired` record naming the advancement and session; it leaves its home pile's order and never returns to play. The log keeps every copy.
8. **Replay.** Every fact the fold needs is in the events, so replay from zero and from a checkpoint agree. `TableState` gains `PendingDeck`, `Retired` and `Character.Advancements`, so `Checkpoints.StateVersion` rises to 3 and older checkpoints are ignored in favour of a full replay.

## Consequences

Packages gain optional deck mechanics as data (DF-AEVOR-2026-0008). Physical-custody decks cannot change through an advancement (their order is unknown to the server): the change is refused with that explanation. A swap is an addition plus a removal and is validated as one.

## Revisit when

A package needs the deck change to depend on dice or a choice made later, per-deck-definition targets (today additions go to the character's starting deck), or retired copies that may be reinstated.
