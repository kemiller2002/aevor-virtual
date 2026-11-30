---
id: DF-AEVOR-2026-0009
title: Adopt the echelon-current 1.43.0 capabilities the pilot uses; defer or mark inapplicable the rest with revisit conditions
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
tags: [echelon, conditor, registry, capabilities]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T22:59:07.909Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation architecture decision"
---

# DF-AEVOR-2026-0009 — Adopt the echelon-current 1.43.0 capabilities the pilot uses; defer or mark inapplicable the rest with revisit conditions

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0001 (EQ-084)
- **Requirements:** AV-152, AV-153, AV-164, AV-165

## Context

AV-152 requires an Echelon capability inventory with reasons and revisit conditions for deferred systems; AV-153/164 require Conditor bootstrap and reproducible pins.

## Decision

Pinned through Conditor 0.10.30 against the resolved release set echelon-current 1.43.0 (linux-x64, sha256 4851c24d...): Praxis 3.26.0, Ordo 1.20.0, Visual Engineering 1.0.1, Aegis 2.0.2, Limen 0.9.1, limen-fsharp 0.9.0, Forma 1.0.1, Echelon theme 1.1.0, Strata 0.1.1, Dokimos 0.11.1. Deferred: Folio, Arca, Fides, Percepta, Vigila, Iter; inapplicable: Vitium, Transitus (not in the Registry), Tutela, Summa contracts; blocked here: Communication Engineering. Details, reasons and revisit conditions: `docs/architecture/capability-inventory.json`.

## Consequences

Only what the pilot uses is installed; every omission is explicit and tested for a reason.

## Revisit when

Review on every echelon-current release and whenever a capability enters scope.
