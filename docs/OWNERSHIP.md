# Ownership map

Five packages work in parallel after the EQ-084 foundation. Each owns the directories below
and changes only those; anything shared changes only through an explicit **contract PR**.
Work items: `.ros/work/queue.json` (each package has a pilot item and an experiments/campaign
item). Requirement allocation: `tools/requirements/allocation.py`, rendered in
`requirements/av-catalog.json` and `docs/acceptance/FIRST-PLAYABLE.md`.

| Package | Queue | Work items | Owns |
|---|---|---|---|
| **A** Gameplay domain and rules | EQ-085 | WI-0002 (P), WI-0003 (E/C) | `src/Aevor.Rules/`, `tests/Aevor.Rules.Tests/`, rules-package fixtures and presets (`packages/`, to be created) |
| **A** Gameplay domain and rules | EQ-086 | WI-0004 (P), WI-0005 (E/C) | `src/Aevor.Table/` (except `Lifecycles.fs`, shared), `tests/Aevor.Table.Tests/` (except `StateModelTests.fs`, shared) |
| **B** Persistence, sync, offline, access control | EQ-087 | WI-0006 (P), WI-0007 (E/C) | `src/Aevor.Session/`, `src/Aevor.Persistence/`, `src/Aevor.Server/` (to be created: ASP.NET Core host), `db/` migrations after the baseline, `tests/Aevor.Session.Tests/`, `tests/Aevor.Persistence.Tests/` (to be created) |
| **C** UI and theme | EQ-088 | WI-0008 (P), WI-0009 (E/C) | `src/engine/` (client engine; `ClientSync.fs` co-owned with B, see below), `src/kernel/`, `tests/App.Engine.Tests/`, `tests/browser/`, `brand/` and theme files (to be created), `package.json`, `playwright.config.js`, `.echelon/routes.json` |
| **D** Playtest and research | EQ-089 | WI-0010 (P), WI-0011 (E/C) | `src/Aevor.Research/` and `tests/Aevor.Research.Tests/` (to be created), `research/` playtest records, `docs/playtest/` (to be created) |
| **E** Integration and quality | EQ-090 | WI-0012 (P), WI-0013 (E/C) | `tests/Aevor.Foundation.Tests/`, `tests/Aevor.Integration.Tests/` (to be created: multi-client, PostgreSQL, latency), `.github/workflows/`, `.dokimos/`, `docs/architecture/capability-inventory.*`, `deploy/` (to be created), `docs/acceptance/` |

## Shared contracts (contract PR only)

| Path | What it fixes |
|---|---|
| `src/Aevor.Contracts/` | ids, roles, audience, dice, cards, rules-package schema, commands, events, outcomes, sync, `RandomSource` |
| `src/Aevor.Contracts.Json/` | the one JSON `Codec` of the contracts, written by the server and read by the browser engine |
| `.echelon/state-model.json` and `src/Aevor.Table/Lifecycles.fs` | legal room, seat, card and reaction transitions (Ordo, AV-153) |
| `tests/Aevor.Table.Tests/StateModelTests.fs` | the sweep that holds them together |
| `db/schema/` baseline tables and `src/Aevor.Persistence/Schema.fs` | durable record shape (AV-158) |
| `src/Aevor.Session/Ports.fs` | the EventStore, credential and notifier ports |
| `requirements/av-catalog.json`, `tools/requirements/` | requirement catalogue and allocation |
| `docs/architecture/` (except the capability inventory), `research/decisions/` | architecture and decision records |
| `App.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `conditor.json`, `.conditor/` | build and pinned capabilities |

A **contract PR**:

1. changes only shared paths (plus the mechanical fallout needed to compile);
2. names the contract change in its title (`contract: ...`) and the work item that needs it;
3. updates the state model, the dependency table (`ArchitectureTests.fs`) and this map
   when it adds a case, a project or a dependency;
4. is merged before the feature PRs that rely on it; feature PRs rebase on it.

Adding a union case to `RoomCommand` or `RoomEvent` is a contract change. Changing what an
existing event means is a new case plus an upcaster (AV-080), never an edit.

## Co-owned seams

- `src/engine/ClientSync.fs`: the client half of synchronization. B decides its semantics
  (cursor, Unknown resolution, offline rules); C integrates it into the view. Changes need both.
- `aegis-boundaries.json`: each package adds the boundary it guards.
- `docs/requirements.md` is the product authority and is changed only by the product owner.

## Package boundaries in one line each

- **A** decides *what is legal and what happens* (pure; no I/O).
- **B** decides *who may, in what order, durably, and who sees it*.
- **C** decides *how it is shown and operated*, from projections only.
- **D** decides *what is recorded for research, with consent*.
- **E** proves *the whole works together* and keeps Echelon conformance and CI honest.
