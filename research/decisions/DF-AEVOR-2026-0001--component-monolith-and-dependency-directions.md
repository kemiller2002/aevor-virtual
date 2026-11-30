---
id: DF-AEVOR-2026-0001
title: Aevor Virtual is one F# component-oriented monolith with fixed dependency directions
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
tags: [architecture, fsharp, monolith, limen]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T22:59:05.113Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation architecture decision"
---

# DF-AEVOR-2026-0001 — Aevor Virtual is one F# component-oriented monolith with fixed dependency directions

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0001 (EQ-084)
- **Requirements:** AV-074, AV-075

## Context

AV-074 asks for an F# component monolith with a Limen WASM client, Forma controls, a server-authoritative session engine and durable append-only events. AV-075 asks that transport, permissions and persistence stay independent of rule calculations, with rules tests that need no browser or network. Four specialists start in parallel after this foundation (docs/OWNERSHIP.md) and must not collide.

## Decision

1. **One deployable server process and one browser client**, built from one solution (`App.slnx`). No microservices, no message broker, no additional application framework. The server host is plain ASP.NET Core from the .NET SDK when EQ-087 adds it.
2. **Components and directions** (enforced by `tests/Aevor.Foundation.Tests/ArchitectureTests.fs`):
   - `Aevor.Contracts` depends on nothing but FSharp.Core.
   - `Aevor.Rules` (pure rules engine) -> Contracts.
   - `Aevor.Table` (pure table domain: lifecycles, decide/evolve) -> Contracts, Rules.
   - `Aevor.Session` (session host: authorization, pipeline, projection, Aegis) -> Contracts, Rules, Table.
   - `Aevor.Persistence` (PostgreSQL adapter of the session's EventStore port) -> Contracts, Session.
   - `src/engine` (`Aevor.Engine`, the Limen client engine) -> Contracts only; `src/kernel` is the Limen browser kernel.
3. Rules, Table and Contracts may not use I/O, clocks, GUID generation or ambient randomness; time, ids and randomness are injected (`DecisionContext`).
4. A new project is added to the dependency table and the ownership map in a contract PR.

## Consequences

Reversible: a component can later be extracted behind its port without changing the contracts. The cost is one solution that every package builds; CI builds it once.

## Revisit when

Revisit if measured hosting capacity (AV-082) or team boundaries require a separately deployed component.
