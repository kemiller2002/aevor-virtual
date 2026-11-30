---
id: DF-AEVOR-2026-0002
title: Commands carry client ids; each room has a gap-free sequence allocated at commit; acknowledgements follow the durable commit; clients catch up from a cursor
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
tags: [sync, events, persistence, idempotency]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T22:59:05.448Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation architecture decision"
---

# DF-AEVOR-2026-0002 — Commands carry client ids; each room has a gap-free sequence allocated at commit; acknowledgements follow the durable commit; clients catch up from a cursor

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0001 (EQ-084)
- **Requirements:** AV-019, AV-043, AV-045, AV-046, AV-047, AV-115, AV-119, AV-121, AV-126

## Context

The pilot needs every accepted action ordered identically on all devices, retries that never act twice, acknowledgements that cannot be rolled back and recovery from missed notifications.

## Decision

1. **Command id.** The device creates a `CommandId` (GUID) before the first attempt and reuses it on every retry (`CommandEnvelope`).
2. **Receipt.** The host records one receipt per decided command id in the same transaction as its events; a repeated id returns the original `CommandOutcome` (AV-019, AV-115). A client resolves an interrupted submission by asking for the outcome of that id (AV-046), never by resubmitting with a new id.
3. **Per-room sequence.** `aevor.room.last_sequence` is advanced inside the committing transaction, guarded by the sequence the decision was made against (optimistic concurrency). Sequences are gap-free per room and allocated only on commit. A conflict re-decides against the newer state a bounded number of times; distinct valid actions on different objects therefore both succeed, and a stale conflicting one is refused with the current sequence and an explanation (AV-047).
4. **Acknowledge after commit.** `Accepted` is returned only after `COMMIT` succeeds; then a notification carrying only the room and sequence is published (AV-045).
5. **Cursor catch-up.** A client's cursor is the last sequence it applied; catch-up returns that viewer's projection of every later event. Applying a page twice is harmless.
6. **Append-only.** Events are never updated or deleted (database trigger plus application rule); corrections are new linked events (AV-050). Checkpoint plus later events reconstruct state (AV-121).

## Consequences

Idempotency and ordering live in one place (the session host plus the store). The cost is one read of the room's events per command until EQ-087 adds checkpoints/snapshot caching.

## Revisit when

Revisit if command throughput per room makes optimistic retries frequent (measure under AV-044 load).
