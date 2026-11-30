---
id: DF-AEVOR-2026-0006
title: Aegis handles unexpected operational faults at persistence, synchronization and provider boundaries; game decisions stay typed outcomes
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
tags: [aegis, faults, diagnostics, privacy]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T22:59:06.818Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation architecture decision"
---

# DF-AEVOR-2026-0006 — Aegis handles unexpected operational faults at persistence, synchronization and provider boundaries; game decisions stay typed outcomes

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0001 (EQ-084)
- **Requirements:** AV-157, AV-078, AV-063

## Context

AV-157 asks for Aegis at unexpected .NET/F# operational fault boundaries, typed domain outcomes for expected decisions, recovery after an unknown commit outcome, and redacted diagnostics.

## Decision

1. Expected outcomes (illegal transition, wrong owner, paused room, invalid input) are `Refusal`/`Rejection` values with stable codes; never exceptions.
2. `Aevor.Session.Faults.capture` wraps store, notifier and external-provider calls. Codes: `AEVOR.PERSISTENCE.UNAVAILABLE`, `AEVOR.PERSISTENCE.OUTCOME_UNKNOWN`, `AEVOR.SESSION.UNEXPECTED` (declared in `aegis-boundaries.json`).
3. A fault records code, category and operation; the exception message is withheld because it can contain private gameplay content.
4. After `OUTCOME_UNKNOWN` the client keeps the submission `Unknown` and resolves it by the original command id.

## Consequences

Reuses the Chrona boundary pattern. Programming defects keep Aegis fail-loud semantics.

## Revisit when

Revisit when an external provider (Vigila, Vitium, Fides) is adopted: add its boundary.
