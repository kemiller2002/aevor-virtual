---
id: DF-AEVOR-2026-0004
title: Every command and read is authorized on the server; every event carries an audience; one projection function serves every read path
status: accepted
version: 1.0.0
created: 2026-11-30
updated: 2026-11-30
owners:
  - aevor-virtual
review_cycle: on-trigger
supersedes: []
superseded_by: []
related_documents:
  - docs/requirements.md
  - docs/architecture/README.md
tags: [security, visibility, privacy]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T22:59:06.129Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation architecture decision"
---

# DF-AEVOR-2026-0004 — Every command and read is authorized on the server; every event carries an audience; one projection function serves every read path

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0001 (EQ-084)
- **Requirements:** AV-003, AV-060, AV-061, AV-063, AV-136, AV-142, AV-160

## Context

Private hands, GM-only rolls, future deck order and partial handouts must never reach an unauthorized device, through live updates, reconnect snapshots, history, notifications, diagnostics or exports.

## Decision

1. **Seat credentials, not links.** A join link identifies the room; a seat credential (with a generation number) authorizes a seat. Recovery on a new device increments the generation and invalidates older credentials. Sign-in (Fides, later) grants no role or seat by itself.
2. **Authorize before deciding.** The pipeline verifies the credential before folding state; the table domain checks role and ownership (`requireGameMaster`, `CardLifecycle.authorize`).
3. **Audience on every event.** The rules choose an `Audience` (Table, GameMasters, Seats, SeatsAndGameMasters, ServerOnly) when producing each event; it is stored with the event.
4. **One projection.** `Projection.project` (and `Audience.admits`) is the only filter for live delivery, catch-up, snapshots, history and exports. An excluded viewer learns only that the sequence advanced. Reveals widen an audience by a new event; nothing is un-disclosed.
5. **Diagnostics carry no gameplay content** (DF-AEVOR-2026-0006). Requester identity of a private break is not in the event (AV-136); exports must drop the issuer of `BreakRequested`.

## Consequences

Visibility is decided once, server-side, and tested once. Cost: events whose content is partly public need separate public and private events (e.g. a draw notification and the private face).

## Revisit when

Revisit if a pilot finding requires GM visibility into private hands (see 'Decisions to validate').
