---
id: DF-AEVOR-2026-0015
title: Degrees of success are opt-in per dice preset through named degree tables of the pinned rules package; a stored roll never re-interprets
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
  - research/decisions/DF-AEVOR-2026-0008--mechanics-as-package-data-and-injected-randomness.md
  - research/decisions/DF-AEVOR-2026-0014--new-rooms-default-to-starter-rules-revision-2.md
tags: [rules-package, dice, degrees, contract]
provenance:
  contributions:
    EXE-20261201T132006208Z-0c35e802:
      operations: [created]
      at: 2026-12-01T13:40:51Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "Owner decision 2026-12-01"
---
# DF-AEVOR-2026-0015 — Degrees of success are opt-in per dice preset

- **Date:** 2026-12-01
- **Status:** accepted
- **Work item:** WI-0201
- **Requirements:** AV-023, AV-024, AV-008, AV-010

## Context

The owner question (sprint log, 2026-12-01): "should degree scales belong to a dice preset rather than every roll, and should new rooms default to starter r2 (the client pins r1)". PR #68 added `RulesPackage.Degrees`, applied to every roll in a room whose package defines them.

## Decision (owner, verbatim)

"Make degrees of success opt-in per dice preset. A preset may reference a degree table from its pinned rules package. Apply that table only when the roll uses that preset. A plain roll produces its normal faces, modifiers, and total. For opposed or otherwise unresolved checks, calculate the degree when the required comparison is known. Preserve the original interpretation for replay."

## Contract

- `RulesPackage.Degrees` is replaced by `DegreeTables: DegreeTable list`. `DegreeTable = { Id; Label; Basis; Degrees }`; `DegreeBasis` is `RollTotal` (the roll's own total) or `OpposedMargin` (first total minus second total). Degrees keep their inclusive `AtLeast`/`AtMost` bounds.
- `DicePreset` gains `DegreeTable: string option`. Package JSON writes `degreeTables` and `degreeTable` only when present, so a package without tables is byte-identical to before. A package that still has the old top-level `degrees` key is refused by the reader rather than silently losing them.
- Validation refuses: a preset naming a missing table (`MissingReference`); an empty table, an inverted degree, an unlabelled table or degree, overlapping degrees, duplicate table or degree ids (`InvalidRange`, `DuplicateIdentifier`).
- `RollRequest` gains `Preset: string option`. The expression must equal the preset's own, so a table never judges dice it was not written for. Absent from the JSON when `None` (older clients' commands decode unchanged).
- `DiceResult` gains `Preset: RolledPreset option` (`{ Id; Rules; DegreeTable }`): the preset, the package revision it was read from and the table it named, copied at roll time. Absent from the JSON when `None`, so every stored roll decodes and re-encodes byte for byte.
- A plain roll (`Preset = None`) has no degree. A preset roll whose table has basis `RollTotal` gets its degree immediately. One whose table has basis `OpposedMargin` has none until the comparison is known.
- New command `ResolveOpposed of first * second` and new event `OpposedResolved of OpposedResult` (`{ First; Second; Margin; Degree }`) record the comparison and the degree it reaches in the first roll's table. They are new cases: no existing event changes meaning, so no upcaster is needed. `OpposedResolved` goes to the audience both rolls share; the issuer must be able to read both rolls.
- Unresolved outcomes (`ChoiceKind.UnresolvedOutcome`) are settled by a recorded ruling and carry no numeric comparison, so no degree is computed for them; inventing one would be an unsupported rule.

## Replay

A stored roll keeps the degree it was given. Rooms pin a package revision, revisions are immutable (DF-AEVOR-2026-0008), and a roll copies the revision and table it used. A newer table is a new revision, which an existing room reaches only by a recorded `TransitionRules`; later rolls use it, earlier rolls are not re-evaluated. The test proves both.

## Starter revision 2 reshaped in place

Revision 2 was released (PR #68) with package-wide degrees. Nothing is deployed, so its data is reshaped in place to the new form instead of publishing a revision 3: its three plain presets stay, two presets are added (`2d6-check` referencing the `check` table on the roll total, `2d6-contest` referencing the `contest` table on the opposed margin). Revision 1 is untouched. After any deployment this exception no longer applies.

## Consequences

Plain rolls are faces, modifier and total. Cost: one more field on the roll request and result, and an opposed check is an explicit second action.

## Revisit when

A degree should depend on a fixed difficulty rather than a roll, or on more than two rolls.
