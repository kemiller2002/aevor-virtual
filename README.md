# Aevor Virtual

Remote and hybrid play for the Aevor tabletop game: a GM runs a private room, players join
from their own phones, roll, draw and play private cards and reactions, and the table pauses
and resumes without losing anything that was committed.

- **Requirements:** [`docs/requirements.md`](docs/requirements.md) (AV-001..AV-165, staged
  P pilot, E experiments, C campaign) is authoritative. Its catalogue for Praxis is
  [`requirements/av-catalog.json`](requirements/av-catalog.json).
- **Architecture:** [`docs/architecture/`](docs/architecture/README.md) and decision records
  `research/decisions/DF-AEVOR-2026-*`.
- **Who owns what:** [`docs/OWNERSHIP.md`](docs/OWNERSHIP.md). Shared contracts change only by
  an explicit contract PR.
- **First playable milestone:** [`docs/acceptance/FIRST-PLAYABLE.md`](docs/acceptance/FIRST-PLAYABLE.md).
- **Releasing the database:** [`docs/operations/release.md`](docs/operations/release.md) (build once,
  sign, promote the same bytes to staging, then production, with Strata).
- **Echelon capabilities:** [`docs/architecture/capability-inventory.md`](docs/architecture/capability-inventory.md)
  (Conditor-pinned echelon-current 1.43.0).
- **Agents:** [`AGENTS.md`](AGENTS.md) (Praxis contract) and [`BOOTSTRAP.md`](BOOTSTRAP.md);
  work items are in Praxis (`./praxis work context`).

## Quick start

```bash
./dev doctor      # checks .NET 10, Node 22, git, curl, python3; says how to fix anything missing
./dev build       # restore + build as CI does; needs no database
./dev run         # the real application at http://127.0.0.1:5088/ (Ctrl-C stops it)
./dev ui mock     # the real UI over a mock table: http://127.0.0.1:5089/?mock=table&seat=p1
./dev test        # unit tests, requirements catalogue and the browser suite
```

Tested on Linux only; see [docs/development/local.md](docs/development/local.md) for the commands,
the mock scenarios and what has not been tested (macOS, Windows). The schema is an explicit step
(`./dev db plan|apply|verify`).

## Build and test

```bash
dotnet build App.slnx -c Release          # .NET SDK 10 (global.json), warnings are errors
dotnet test App.slnx -c Release --no-build
npm ci && npm run check                    # Limen kernel type-check
npx playwright test                        # browser smoke
python3 tools/requirements/generate-catalog.py --check
./praxis requirements manifest check --catalog requirements/av-catalog.json --manifest requirements/av-verification-manifest.json
conditor verify --manifest conditor.json   # pinned capabilities (CI: Conditor verify)
```

### Local database (optional: building and the mocked UI need none of it)

The schema in `db/` is a Strata 0.1.1 project (DF-AEVOR-2026-0022). With PostgreSQL 16 running and a
login that can create databases (`PGUSER`, and `PGPASSWORD` or `PGPASSFILE`; nothing is read from the repository):

```bash
./dev db create          # creates aevor_dev (local only)
./dev db plan            # read-only: Strata's plan and its plan id
./dev db apply [--approve <plan id>]   # backup if it holds data, apply, second plan must be empty, data steps
./dev db verify          # 0 changes proposed and every room's sequence matches its events
```

The same commands work on a fresh database and on one holding saved rooms; running `apply` twice changes
nothing. Procedures, failure recovery and the upgrade rehearsal: [docs/operations/database.md](docs/operations/database.md).

## Layout

| Path | What |
|---|---|
| `src/Aevor.Contracts` | shared contracts (ids, commands, events, visibility, dice, cards, rules-package schema) |
| `src/Aevor.Rules` | pure rules engine |
| `src/Aevor.Table` | pure table domain: Ordo lifecycles, decide/evolve |
| `src/Aevor.Session` | session host: authorization, command pipeline, projection, Aegis faults |
| `src/Aevor.Persistence`, `db/` | PostgreSQL adapter and Strata schema |
| `src/engine`, `src/kernel` | Limen client engine (F#) and browser kernel |
| `tests/` | one test project per component, plus foundation checks (traceability, architecture, inventory) |
