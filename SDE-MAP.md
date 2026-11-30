# Repository Semantic Map

This initial routing map was established by Conditor from accepted governing inputs. It does not infer application semantics.

## Governing inputs

- Canonical execution contract: `none declared`
- Accepted requirement artifacts:
- none declared

## Semantic areas

| Semantic area / feature | Purpose | Location | Manifest | Notes |
|---|---|---|---|---|
| Shared contracts | Ids, commands, events, visibility, dice, cards, rules-package schema | `src/Aevor.Contracts/` | `docs/OWNERSHIP.md` (contract PRs) | Depends on nothing |
| Rules engine | Pure rule calculations from package data | `src/Aevor.Rules/` | DF-AEVOR-2026-0008 | No I/O (ArchitectureTests) |
| Table domain | Room, seat, card and reaction lifecycles; decide/evolve | `src/Aevor.Table/` | `.echelon/state-model.json` | StateModelTests sweep |
| Session host | Authorization, command pipeline, projection, Aegis | `src/Aevor.Session/` | DF-AEVOR-2026-0002, 0004, 0006 | Ports for store, credentials, notifier |
| Persistence | PostgreSQL event store | `src/Aevor.Persistence/`, `db/` | `db/strata.json`, DF-AEVOR-2026-0007 | Append-only trigger |
| Client | Limen client engine and kernel | `src/engine/`, `src/kernel/` | `limen.config.json`, `.echelon/routes.json` | Contracts only |

## Repository-wide composition

- Composition/root entry point: `src/kernel/bootstrap.ts`
- Shared contracts: `src/Aevor.Contracts/`, `.echelon/state-model.json`, `db/` (docs/OWNERSHIP.md).
- Architecture checks: installed Ordo/Praxis verification plus repository build/tests.
- Boundary checks: installed Limen and Aegis contracts where required.

## Areas without separate manifests

No feature manifest is generated merely to satisfy structure. Create one when the initial mission establishes a real semantic ownership boundary.
