---
id: DF-AEVOR-2026-0016
title: An advancement may change a character's deck; the change commits with the advancement and takes effect next session unless the package says otherwise
status: accepted
version: 1.0.0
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
---
# DF-AEVOR-2026-0016 — An advancement may change a character's deck; the change commits with the advancement and takes effect next session unless the package says otherwise

- **Date:** 2026-12-01
- **Status:** accepted (owner decision, 2026-12-01)
- **Work item:** WI-0202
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

## Shapes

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
