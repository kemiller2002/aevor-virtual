---
id: DF-AEVOR-2026-0007
title: Durable session records live in a Strata-managed PostgreSQL schema; the application owns transactional writes and sequence allocation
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
tags: [persistence, strata, postgresql]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T22:59:07.174Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation architecture decision"
---

# DF-AEVOR-2026-0007 — Durable session records live in a Strata-managed PostgreSQL schema; the application owns transactional writes and sequence allocation

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0001 (EQ-084)
- **Requirements:** AV-049, AV-079, AV-080, AV-121, AV-158

## Context

AV-158 asks for Strata to manage the schema, migration review and deployment checks, with the application owning transactional writes, permissions and sequence allocation.

## Decision

1. `db/` is a Strata project (`strata.json` lists every object file; invariants everyTableHasAPrimaryKey, noGrantsToPublic, everyForeignKeyIsIndexed). Tables: `room`, `room_event`, `command_receipt`, `room_checkpoint`; an append-only trigger on `room_event`.
2. Schema changes go through `strata check`/`plan`; deployments use a compiled (optionally signed) artifact with `strata deploy`. Data migrations never rewrite events; payload versions are upcast on read (AV-080).
3. The application writes rooms, events and receipts in one transaction (DF-AEVOR-2026-0002); Strata never writes gameplay data.
4. The event payload is JSON with `schema_version`. Its codec and the Npgsql driver are EQ-087's to add.

## Consequences

PostgreSQL gives transactional append, ordering and backup/restore. Strata 0.1.1 compiled, planned and applied this schema against PostgreSQL 16 in this session (EV-AEVOR-2026-0001); the trigger creation was classified requires-approval.

## Revisit when

Revisit the payload format if replay of an older release's fixture (AV-080) proves upcasting impractical.
