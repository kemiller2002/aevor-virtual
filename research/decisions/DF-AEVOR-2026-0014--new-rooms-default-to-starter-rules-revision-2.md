---
id: DF-AEVOR-2026-0014
title: New rooms default to starter rules revision 2; the server resolves the default, the client omits the revision, and every existing room keeps its pinned rules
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
  - research/decisions/DF-AEVOR-2026-0008--mechanics-as-package-data-and-injected-randomness.md
  - research/decisions/DF-AEVOR-2026-0015--degrees-of-success-are-opt-in-per-dice-preset.md
tags: [rules-package, room-creation, defaults]
provenance:
  contributions:
    EXE-20261201T132006208Z-0c35e802:
      operations: [created]
      at: 2026-12-01T13:40:50Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "Owner decision 2026-12-01"
    EXE-20261201T132116260Z-212b4df0:
      operations: [modified]
      at: 2026-12-01T15:42:38Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "Record the defects the decision uncovered"
    EXE-20261201T185320078Z-f1e7b520:
      operations: [modified]
      at: 2026-12-01T18:53:20Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "Record owner decisions 12 to 15"
---
# DF-AEVOR-2026-0014 — New rooms default to starter rules revision 2 (decision 1; decisions 12, 13 and 14 of round 11 below)

- **Date:** 2026-12-01
- **Status:** accepted
- **Work items:** WI-0200 (decision 1), WI-0201 (contract carrier), WI-0228 (decision 12), WI-0229 (decision 13), WI-0230 (decision 14)
- **Requirements:** AV-001, AV-008, AV-024

## Context

The owner question (sprint log, 2026-12-01): "should degree scales belong to a dice preset rather than every roll, and should new rooms default to starter r2 (the client pins r1)". The client's create-room call was hard-coded to revision 1, so a revision published for new play was reachable only by a hand-written API request. The server did not check that the revision named at creation exists.

## Decision (owner, verbatim)

"Default new rooms to starter rules revision 2."

1. **One authoritative setting.** `Presets.defaultStarter` in `Aevor.Rules` names the revision a room gets when its creator does not choose one. The server alone resolves it; no client, test fixture or document repeats the number.
2. **The client omits the revision** when the game master accepts the default. The create-room body's `Rules` becomes optional; a body that names a revision (every older client) is read as before.
3. **An explicit selection is honored** when the installation supports the revision. An unsupported one is refused with a 400 that lists the supported revisions; before this decision it was accepted and produced a room with no readable rules.
4. **The resolved revision is persisted at creation** in `RoomCreated`. Nothing re-resolves it afterwards: existing rooms, checkpoints, replays and resumed sessions keep their pinned rules, and the default can move again without touching them.
5. **Failure is actionable and early.** If the resolved revision cannot be loaded, creation returns 503 with a message that names the revision and says to choose another supported revision or ask the host operator; no command is admitted, so no room, seat, credential or invite exists.

## Consequences

New rooms play under revision 2: the three plain presets are unchanged and two preset rolls carry degrees (DF-AEVOR-2026-0015). Revision 1 is untouched and still selectable by an explicit request. A future default is a one-line change to the setting plus a new revision; it never edits a shipped revision.

## Defects the decision uncovered

- Before this decision the server accepted any rules revision at creation, including one it could not serve. `deploy/e2e.sh` had been creating its room with `"Package":"starter"`, which is not the starter package id (`aevor-starter`), and passed only because nothing checked it. The check now refuses it; the e2e creates a room without `Rules` and asserts it is pinned to revision 2, and keeps one explicit request with the real id.
- The starter scenario is written for revision 1, so a revision 2 room refused to launch it. A scenario now plays on its own revision or on a revision that declares it as its base.

## Round 11 owner decisions 12, 13 and 14 (2026-12-01)

### Decision 12: the offer rule needs a distinct immutable package revision (WI-0228)

- **Evidence.** Revision 1 as first published is commit a24e4e4 (2026-11-30), SHA-256 `bb789316bbbaf21d7bede2a52fcfd5b6bcbce649dafe54de6fae5ccf1d870455`; commit 6efd17e (2026-12-01) added the game master's `offer` draw rule to it in place, giving `ea8e1be9a3f8457593a2670b54de0904e3e3b209df3ae71ce7fbf00a971dfe8e`. Revision 2 (`a1945473...90c2`) was derived from the altered revision and carries the rule.
- **Resolution.** Revision 1 is restored byte for byte to the first published artifact. The altered content is the new revision 3 (revision 1 plus the offer rule); revision 2 and every other published revision are untouched. Both artifacts are preserved under `packages/` and pinned by digest in `packages/manifest.json`.
- **Which revision a room used.** A room records only its revision, not a digest. A revision 1 room whose events show an offer (`OfferMade`, or a `DrawRecorded` under the `offer` rule) demonstrably ran the altered artifact; any other revision 1 room cannot be told apart and is marked ambiguous. Neither is rewritten: pins and histories stay as saved (`RoomEvidence.classify`). A game master may move an affected room to revision 3 with the existing recorded `TransitionRules`.
- **Enforcement.** `PackageManifestTests` (run in CI) rejects different content under a published revision, a shipped package with no manifest entry, and an entry with no package. This is an enforced check, not a recorded policy.

### Decision 13: scenarios on later revisions (WI-0229)

- A scenario declares the revisions it is compatible with (`Scenario.Compatible`) and what it needs from the package (`Scenario.Requires`: resources, decks, draw rules, cards, capabilities). Launch refuses a room whose pinned revision is neither the scenario's own nor declared, and refuses a declared revision that lacks any required definition or behaviour, before any event is written. Ancestry (`BasedOn`) no longer decides anything: the ancestry rule added with the revision 2 default is replaced by this declared and validated one.
- Revision 2 runs the revision 1 starter scenario because the scenario declares it and it passes. A descendant that removes a required capability or draw rule is refused with the missing name.
- Pinning: the launched `ScenarioRef` and the room's pinned revision are both immutable, and decision 12's manifest pins each revision's digest, so the exact resolved scenario and package cannot change under a running room.

### Decision 14: the default starter revision is configuration (WI-0230)

- The default lives in `packages/manifest.json` (`defaultStarter`, revision 2), version-controlled and embedded in the host. `Presets.defaultStarter` is removed. The host validates it at start-up (`Settings.problems`) and before every room is created; an unreadable manifest or a drifted package yields 503 `rules-unavailable` before anything is committed. Changing it affects future rooms only. There is no runtime admin screen.

## Revisit when

Rooms need a per-installation default other than the shipped starter, or the create-room flow offers a revision picker.
