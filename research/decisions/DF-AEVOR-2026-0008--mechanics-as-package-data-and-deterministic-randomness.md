---
id: DF-AEVOR-2026-0008
title: Game mechanics are versioned package data interpreted by a pure rules engine; randomness is an injected seam sampled once on the server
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
tags: [rules, packages, randomness, testing]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T22:59:07.523Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation architecture decision"
---

# DF-AEVOR-2026-0008 — Game mechanics are versioned package data interpreted by a pure rules engine; randomness is an injected seam sampled once on the server

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0001 (EQ-084)
- **Requirements:** AV-008, AV-010, AV-012, AV-016, AV-019, AV-077

## Context

AV-010 and AV-016 require mechanics as data with bounded typed operations; AV-077 requires deterministic test randomness without exposing live deck order.

## Decision

1. A room pins an immutable `PackageRevision`; the schema is `RulesPackage` in Aevor.Contracts. Validation reports field and problem before activation.
2. Mechanics are never selected by code path names; new operations extend the rules engine with versioned operations so older packages keep their behaviour.
3. `RandomSource` is injected. Production composes `HostRandom.cryptographic` in the session host only; tests compose `RandomSource.deterministic seed`. Faces and deck order are stored as results; seeds and sources never leave the host or appear in events, snapshots, diagnostics or exports.

## Consequences

Deterministic tests without a predictable production source.

## Revisit when

Revisit if a package needs randomness the client must reproduce (it must not).
