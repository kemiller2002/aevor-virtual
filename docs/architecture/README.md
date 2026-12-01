# Aevor Virtual architecture

Aevor Virtual is one F# component-oriented monolith (AV-074): a server-authoritative
session host with a durable append-only event log in PostgreSQL, and a browser client
whose F# engine sits behind the Limen boundary. Material choices are Praxis decision
records in `research/decisions/` (DF-AEVOR-2026-0001..0009); this directory describes
the resulting design. `docs/requirements.md` is the requirement authority.

| Document | Covers | Decisions |
|---|---|---|
| [command-event-model.md](command-event-model.md) | Command ids, per-room sequence, acknowledgement after durable commit, cursor catch-up, persistence | DF-AEVOR-2026-0002, 0007 |
| [authorization-and-visibility.md](authorization-and-visibility.md) | Seat credentials, roles, audience model, per-seat projection (AV-060/061) | DF-AEVOR-2026-0004 |
| [delivery-and-sync.md](delivery-and-sync.md) | Pilot delivery mode (incremental polling against the cursor) and the push upgrade path | DF-AEVOR-2026-0003 |
| [offline-boundary.md](offline-boundary.md) | IndexedDB snapshots through Limen, reconnect and reconciliation | DF-AEVOR-2026-0005 |
| [fault-boundaries.md](fault-boundaries.md) | Aegis at operational faults; typed domain outcomes | DF-AEVOR-2026-0006 |
| [capability-inventory.md](capability-inventory.md) | Echelon capability inventory (AV-152), pins and deferrals | DF-AEVOR-2026-0009 |
| [database-lifecycle.md](database-lifecycle.md) | Declare, plan, review, apply, check, data steps and release for the PostgreSQL schema (Strata 0.1.1) | DF-AEVOR-2026-0022 |

## Components

```text
 browser                                     server (one process)
┌──────────────────────────────┐            ┌───────────────────────────────────────────────┐
│ src/kernel  Limen kernel (TS) │  HTTP      │ Aevor.Session   session host                   │
│   DOM, fetch, IndexedDB,      │ ─────────▶ │   credentials ▸ fold ▸ decide ▸ append ▸ ack   │
│   navigation, lifecycle       │  commands, │   Projection (per seat), Aegis Faults          │
│ src/engine  Aevor.Engine (F#) │  catch-up  │        │ decide/evolve        │ EventStore port│
│   ClientSync, Routes, view    │ ◀───────── │ Aevor.Table  table domain     Aevor.Persistence │
└──────────────┬───────────────┘ projected  │   (pure lifecycles)            PostgreSQL ◀─ db/ │
               │                  events    │ Aevor.Rules  rules engine (pure)   (Strata)    │
               └──────── Aevor.Contracts (shared, pure) ─────────────────────────────────────┘
```

| Component | Path | Kind | Owner |
|---|---|---|---|
| Shared contracts | `src/Aevor.Contracts` | pure F# library | contract PRs only |
| Rules engine | `src/Aevor.Rules` | pure F# library (AV-075) | Package A, EQ-085 |
| Table domain | `src/Aevor.Table` | pure F# library | Package A, EQ-086 |
| Session host | `src/Aevor.Session` | F# library | Package B, EQ-087 |
| HTTP host | `src/Aevor.Server` | ASP.NET Core minimal host (DF-AEVOR-2026-0010) | Package B, EQ-087 |
| Persistence | `src/Aevor.Persistence`, `db/` | PostgreSQL adapter; Strata project | Package B, EQ-087 |
| Client engine | `src/engine` (`Aevor.Engine`) | F# compiled to WebAssembly behind Limen | Package C, EQ-088 |
| Browser kernel | `src/kernel` | Limen TypeScript kernel and pages | Package C, EQ-088 |

## Dependency directions

`tests/Aevor.Foundation.Tests/ArchitectureTests.fs` enforces these; a new project
fails until it is added there and to `docs/OWNERSHIP.md`.

| Project | May reference |
|---|---|
| Aevor.Contracts | nothing (FSharp.Core only) |
| Aevor.Rules | Contracts |
| Aevor.Table | Contracts, Rules |
| Aevor.Session | Contracts, Rules, Table; Aegis, FSharp.SystemTextJson (the codec, DF-AEVOR-2026-0010) |
| Aevor.Persistence | Contracts, Session; Aegis, Npgsql |
| Aevor.Server | Contracts, Rules, Table, Session, Persistence; Aegis (ASP.NET Core shared framework) |
| Aevor.Engine (client) | Contracts; Aegis, Limen F# packages |

Rules, Table and Contracts use no I/O, clock, GUID generation or ambient randomness: the
session host injects them through `DecisionContext` and `RandomSource` (AV-077). The client
references only the contracts, so it can never hold hidden state or rule internals.

## The rules engine without transport (AV-075)

`Aevor.Rules` and `Aevor.Table` are exercised by `tests/Aevor.Rules.Tests` and
`tests/Aevor.Table.Tests` with no browser, network, database or host. The table domain is a
pure `decide : DecisionContext -> TableState -> CommandEnvelope -> Result<Decided list, Refusal>`
and `evolve : TableState -> EventEnvelope -> TableState`; the Ordo state model
(`.echelon/state-model.json`) specifies its room, seat, card and reaction transitions and
`StateModelTests` sweeps accepted and rejected commands (AV-153).

## Mechanics are data (AV-010, AV-016)

A room pins an immutable `PackageRevision` (`RulesPackage` schema in the contracts). Labels,
ranges, dice presets, decks, draw rules and reaction policy are package data; new calculated
mechanics are new versioned operations in the rules engine, so older packages keep their
behaviour (DF-AEVOR-2026-0008).

## What the foundation does not do yet

These are owned by the package work items (`docs/OWNERSHIP.md`), not missing by accident:

- The HTTP host, the Npgsql adapter, the JSON event codec and checkpoints (EQ-087).
- Publishing `Aevor.Engine` to WebAssembly and the Limen message wiring; the Aevor theme (EQ-088).
- Most table commands: the decider implements the room lifecycle, seat claims and dice;
  everything else returns `AEVOR.NOT_IMPLEMENTED` (EQ-086).
