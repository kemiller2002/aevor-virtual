# First playable milestone

The first playable milestone is the smallest pilot slice a GM and players can use end to end. Each step lists the requirements (from `docs/requirements.md`, which stays authoritative), the packages that deliver it, and the scenario that proves it. Steps that already have foundation tests name them; the rest are acceptance scenarios for EQ-090's multi-client integration suite (`tests/Aevor.Integration.Tests/`, to be created), run against the PostgreSQL store in polling mode.

Done means: every scenario below passes in CI against a real browser and PostgreSQL, the latency measurement is recorded, and Dokimos links the evidence to the release tested (AV-161).

| Step | Milestone behaviour | Requirements | Packages | Acceptance scenario (accepted and rejected) |
|---|---|---|---|---|
| M1 | A GM creates a room | AV-001, AV-008, AV-009, AV-006, AV-083, AV-087 | EQ-086, EQ-085, EQ-087, EQ-088 | From a phone, the GM creates a private room on the ready-to-play preset, names the session and copies a join link; the room shows the pinned package version. Rejected: a non-GM cannot start or pause the room (DeciderTests, Ordo `room`). |
| M2 | Multiple players join from separate devices | AV-002, AV-003, AV-004, AV-005, AV-060, AV-063, AV-154 | EQ-087, EQ-088 | Two players open the link on two phones, choose names (duplicates stay distinguishable) and take seats without accounts. The link cannot reclaim another seat; a stale credential is rejected (PipelineTests); the GM closes admission and a late join is refused. |
| M3 | Players roll dice | AV-018, AV-019, AV-020, AV-021, AV-062, AV-092, AV-093 | EQ-086, EQ-085, EQ-088 | A player previews and submits a preset roll; a GM makes a GM-only roll. Raw faces, modifier and total are shown separately; retrying the same command returns the same result (PipelineTests); players receive only the GM roll's sequence (ProjectionTests); out-of-bounds pools are rejected (DiceRulesTests). |
| M4 | Players draw and inspect private cards | AV-025, AV-026, AV-027, AV-028, AV-030, AV-090, AV-091, AV-107, AV-108, AV-114, AV-115 | EQ-086, EQ-087, EQ-088 | An opening deal and a start-of-exchange refill draw from personal decks; each player inspects only their hand; other seats see counts as the package allows. Concurrent last draw: exactly one seat receives the final copy. A repeated tap does not draw twice (AV-115). Rejected: drawing from another player's pile, moving a card from the wrong zone (Ordo `card-copy`). |
| M5 | Players play cards and reactions | AV-031, AV-035, AV-039, AV-131, AV-132, AV-133 | EQ-086, EQ-088 | After a roll the GM opens a reaction window; two phones submit a card and a Resolve spend against the same outcome; both intentions survive and the package priority or a GM ruling orders them; the GM closes the window; a late submission receives the current decision (`AEVOR.REACTION.WINDOW_CLOSED`, Ordo `reaction-window`). |
| M6 | The GM manages an encounter | AV-029, AV-036, AV-037, AV-038, AV-011, AV-050, AV-058, AV-089 | EQ-086, EQ-088 | The GM starts an encounter, reveals its card, advances exchanges, records a manual ruling and a correction linked to the original event, and ends the encounter with an outcome, all from one view. |
| M7 | Authorized participants receive synchronized updates | AV-043, AV-044, AV-045, AV-046, AV-047, AV-061, AV-076, AV-096 | EQ-087, EQ-090, EQ-088 | Every public event appears in the same order on all devices (MultiClientTests); acknowledgements follow durable commit; a client catches up from its cursor after a missed poll; p95 acceptance-to-render under 2 s with one GM and six players is measured in polling mode (EQ-090). Private traffic inspection shows only authorized content. |
| M8 | The session pauses, resumes and recovers without losing committed state | AV-048, AV-049, AV-119, AV-120, AV-121, AV-122, AV-123, AV-127, AV-136, AV-157, AV-158 | EQ-087, EQ-086, EQ-090 | The GM saves and pauses (ordered boundary, confirmation with name and time); all browsers close; the server restarts; the GM resumes on another device; hands, deck order, balances and the outstanding choice are restored exactly; a lost acknowledgement resolves by command id (MultiClientTests); a paused room refuses play (`AEVOR.ROOM.PAUSED`); a private break hides the requester. |

Cross-cutting for every step: keyboard and touch operation, accessible text for cards and dice, 320 CSS px reflow (AV-052..AV-057, AV-095, AV-098, AV-099) — EQ-088; Aegis redaction of diagnostics (AV-157) — EQ-087; Echelon conformance (AV-152..AV-165) — EQ-090.

## Mapping of every requirement to a package

Each AV ID is allocated to exactly one package work item (enforced by `tests/Aevor.Foundation.Tests/TraceabilityTests.fs`). Pilot (P) items are `ready`; experiments (E) and campaign (C) items are captured in the backlog.

### EQ-085 — package A: Rules engine and rules packages

**Pilot (P)** — WI-0002: AV-008, AV-009, AV-010, AV-012, AV-075, AV-137

**Experiments and campaign (E, C)** — WI-0003: AV-013 (E), AV-014 (E), AV-016 (E), AV-017 (C), AV-023 (E), AV-024 (E), AV-147 (E), AV-148 (E), AV-159 (E)

### EQ-086 — package A: Table gameplay domain: rooms, dice, decks, draws, characters, encounters, reactions, handouts

**Pilot (P)** — WI-0004: AV-001, AV-006, AV-011, AV-018, AV-019, AV-020, AV-021, AV-022, AV-025, AV-026, AV-027, AV-028, AV-029, AV-030, AV-031, AV-034, AV-035, AV-036, AV-037, AV-038, AV-039, AV-050, AV-107, AV-108, AV-109, AV-110, AV-111, AV-112, AV-113, AV-114, AV-115, AV-131, AV-132, AV-133, AV-134, AV-135, AV-136, AV-142, AV-143, AV-144

**Experiments and campaign (E, C)** — WI-0005: AV-015 (E), AV-032 (E), AV-033 (E), AV-040 (E), AV-041 (E), AV-042 (C), AV-116 (E), AV-117 (E), AV-118 (E), AV-145 (E), AV-146 (C)

### EQ-087 — package B: Persistence, synchronization, offline storage and access control

**Pilot (P)** — WI-0006: AV-002, AV-003, AV-004, AV-005, AV-043, AV-045, AV-046, AV-047, AV-048, AV-049, AV-060, AV-061, AV-062, AV-063, AV-064, AV-076, AV-079, AV-119, AV-120, AV-121, AV-122, AV-123, AV-124, AV-125, AV-126, AV-127, AV-128, AV-129, AV-157, AV-158, AV-160

**Experiments and campaign (E, C)** — WI-0007: AV-007 (E), AV-051 (E), AV-065 (E), AV-080 (E), AV-081 (C), AV-130 (E), AV-149 (E), AV-150 (E)

### EQ-088 — package C: User interface, accessibility and the Aevor theme

**Pilot (P)** — WI-0008: AV-052, AV-053, AV-054, AV-055, AV-056, AV-057, AV-058, AV-083, AV-084, AV-085, AV-086, AV-087, AV-088, AV-089, AV-090, AV-091, AV-092, AV-093, AV-094, AV-095, AV-096, AV-097, AV-098, AV-099, AV-100, AV-101, AV-102, AV-139, AV-154, AV-155

**Experiments and campaign (E, C)** — WI-0009: AV-059 (E), AV-103 (E), AV-104 (E), AV-105 (E), AV-106 (E), AV-156 (E)

### EQ-089 — package D: Playtest evidence, practice and research

**Pilot (P)** — WI-0010: AV-066, AV-067, AV-138

**Experiments and campaign (E, C)** — WI-0011: AV-068 (E), AV-069 (E), AV-070 (E), AV-071 (E), AV-072 (E), AV-073 (E), AV-140 (E), AV-141 (E), AV-151 (E)

### EQ-090 — package E: Integration, quality, operations and Echelon conformance

**Pilot (P)** — WI-0012: AV-044, AV-074, AV-077, AV-078, AV-152, AV-153, AV-161, AV-164, AV-165

**Experiments and campaign (E, C)** — WI-0013: AV-082 (C), AV-162 (E), AV-163 (E)

Totals: 165 requirements — 119 pilot, 41 experiments, 5 campaign.

Release status of every requirement, including what remains for the pilot release: [`docs/release/READINESS.md`](../release/READINESS.md) (generated by `tools/release/readiness.py`).
