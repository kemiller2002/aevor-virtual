---
id: DF-AEVOR-2026-0021
title: Mock mode is the real host over in-memory stores with a mock-only layer, enabled only by an explicit setting and refused beside PostgreSQL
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
  - docs/architecture/delivery-and-sync.md
  - docs/architecture/authorization-and-visibility.md
tags: [mock, local-development, testing, privacy, idempotency]
provenance:
  contributions:
    EXE-20261201T134710871Z-91d430d6:
      operations: [created, modified]
      at: 2026-12-01T14:04:44.861Z
      last: 2026-12-01T15:07:13.419Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "State that the mock carries its own seeded source (AV-077 guard)"
---
# DF-AEVOR-2026-0021 — Mock mode is the real host over in-memory stores with a mock-only layer, enabled only by an explicit setting and refused beside PostgreSQL

- **Date:** 2026-12-01
- **Status:** accepted
- **Work item:** WI-0210
- **Requirements:** AV-019, AV-046, AV-060, AV-061, AV-079, AV-126, AV-138

## Context

The owner asked for a mock mode of the real UI: the same Limen/Forma client, routes, inputs and accessibility behaviour as normal play, with the session transport substituted at its existing boundary; deterministic named scenarios that open directly and reset; fault injection (a delay, a rejection, a lost acknowledgement); and at least one browser test that runs the same short exchange against the mock and the real host with disposable PostgreSQL, so the mock stays honest.

The client already has two transports behind one boundary: Limen's `Http` effect against the host (`Remote.fs`), and the practice table, a scripted server in the page (`Scripted.fs`, AV-138). The practice server is not the real decider: it is a second implementation of the rules for the page's own rehearsal, so a contract or rule change does not break it, which is the property the owner wants a mock to have.

## Decision

1. **The mock is the real host.** `Aevor:Mock` (environment `AEVOR__MOCK`) switches on a mock-only layer in the one host process: the real decider, pipeline, projection and per-seat audiences, over the in-memory stores that already exist (`InMemoryEventStore`, `Checkpoints.inMemory`, `InMemoryAccessStore`). The client is unchanged apart from a banner; it speaks to `/api` exactly as against production. A loopback host process is "no network service": nothing outside the machine is involved. The practice table stays what it is, a rehearsal for players; it is not used as the mock.
2. **Scenarios are commands, not fixtures.** A scenario is a list of steps. Each step is an ordinary `RoomCommand` sent as a seat through `Pipeline`, with a fixed seed derived from the scenario name (`DF-AEVOR-2026-0008` rules are package data and are untouched). While a scenario is built, ids and time are deterministic too, so a rebuild gives the same hands, pile order and pending choices. A step the decider refuses fails the build, naming the step: a contract change that invalidates a scenario breaks the scenario, and the tests, rather than passing silently. `RandomSource.deterministic` was for tests and the draw-rule preview only. The mock table (`src/Aevor.Server/MockTable.fs`) is the one named exception, and it is enforced, not implied: the AV-077 architecture test scans `src/` for the contracts' name and for other predictable sources (a hand-written random-source record, a seeded `System.Random`, common generator constants) outside `Randomness.fs`, `DrawRules.fs` and `MockTable.fs`; a second test holds the ordinary composition to `HostRandom.cryptographic` with no reference to the mock, the mock table to one construction in `Program.fs` under `Settings.mockOn`, and `Settings.problems` refuses `Aevor:Mock` beside any database or non-memory store (`MockModeTests`).
3. **Reset discards and rebuilds.** The stores are swappable behind forwarding ports; reset swaps in empty ones and rebuilds the scenario. Credentials of a scenario are fixed strings (`mock-<scenario>-<gm|p1|p2>`) so an open page survives a reset; they authorize nothing outside the mock and the host holds no other room.
4. **Faults act at the transport boundary and around the real pipeline.** A middleware, registered only in mock mode, consults a per-room queue: `delay` holds a request, then serves it; `reject` answers the contract's own `Rejected` outcome (`AEVOR.MOCK.REJECTED`) and commits nothing; `drop-acknowledgement` lets a command run to its commit, discards the answer and cuts the connection, so the client's recovery by the same command id (AV-046, AV-126) and the host's idempotency (AV-019) are exercised for real.
5. **Never in a normal host.** The mock layer's address surface (`/api/mock/*`, and `/?mock=` on the site root) is registered only when `Aevor:Mock` is on; elsewhere it does not exist and answers 404 (or the static site). `Settings.problems` refuses `Aevor:Mock` unless `Aevor:Store=memory` and no `Aevor:Database` is set, naming the setting and never a value, so a host with a PostgreSQL store cannot start in mock mode. `GET /api/version` carries `Mock` (`"mock"` or null); the client reads it once at start and shows a banner from the view keys `mock` and `mockText`: "Mock table: scenario X, not a real session".
6. **The mock stays honest by parity.** A browser spec runs one short exchange (deal, play a card, reveal) against the mock and against the ordinary host over a disposable PostgreSQL database and compares the player-visible text and the delivered event kinds per seat. Mock specs also assert, per seat, that the data delivered (`/events`, `/snapshot`) never contains another seat's private card ids.

## Consequences

- No client logic and no kernel logic is added; the mock cannot diverge from the engine because it is not a second engine.
- The mock host needs the .NET host process, not just a static server: `./dev ui mock` starts it. A pure-static mock is deliberately not offered.
- Scenario build commands break when a command's rules change; that is intended, and the failure names the scenario and step.
- Reset rebuilds every mock room: the stores are shared. Randomness after a build continues the stream of the scenario built last, so dice after play are reproducible only when one scenario is in use, which the specs ensure by resetting first.
- Alternative rejected: driving the scripted practice server as the mock. It would be cheaper (no host process) and offline in the page, but it is not the real decider, pipeline or audience filter, so it cannot prove privacy, idempotency or contract fidelity.
