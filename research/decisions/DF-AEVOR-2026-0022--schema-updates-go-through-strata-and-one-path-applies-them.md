---
id: DF-AEVOR-2026-0022
title: Schema updates go through Strata, one reviewed path applies them, and data backfills are a separate, retry-safe step
status: accepted
version: 1.0.0
created: 2026-12-01
updated: 2026-12-01
owners:
  - aevor-virtual
review_cycle: on-trigger
supersedes: []
superseded_by: []
related_documents:
  - docs/requirements.md
  - docs/architecture/database-lifecycle.md
  - docs/architecture/command-event-model.md
tags: [persistence, strata, postgresql, deployment, migration]
provenance:
  contributions:
    EXE-20261201T134843435Z-4c37b3dd:
      operations: [created]
      at: 2026-12-01T14:30:00.000Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
---
# DF-AEVOR-2026-0022 — Schema updates go through Strata, one reviewed path applies them, and data backfills are a separate, retry-safe step

- **Date:** 2026-12-01
- **Status:** accepted
- **Work item:** WI-0211
- **Requirements:** AV-043, AV-049, AV-050, AV-079, AV-080, AV-121, AV-158
- **Evidence base:** Strata v0.1.1 (commit f650d91e2930dfcbe82a1d2c52d8c5245e0f9996, the release `conditor.json` pins), its README and `strata --help` at that tag, and commands run against PostgreSQL 16 (listed below). DF-AEVOR-2026-0007 (Strata-managed schema), EV-AEVOR-2026-0001.

## Context

The owner asked (2026-12-01) for the supported database-update path to be researched in `kemiller2002/strata` and implemented, and proved by an upgrade rehearsal.

What Aevor did before:

- `db/strata.json` declared the schema, but nothing in the build, CI or deployment ever ran Strata after EV-AEVOR-2026-0001. `deploy/migrate.sh` (WI-0062) read `strata.json` with sed and awk and applied each file with psql under its own ledger (`aevor_deploy.schema_migration`, sha256 per file) plus `db/migrations/*.sql`. That ledger was a second, home-grown migration mechanism, and it could only create: an edit to a declared file was refused ("add a migration instead"), so a column change had no path except a hand-written SQL file that duplicated the declaration.
- The test harness (`tests/Aevor.Persistence.Tests/Postgres.fs`) applies the same files itself: a third, test-only initialisation.
- The host never applies schema at start-up; `/health/ready` only checks that the schema is present. CI (`deploy.yml`, `postgres-store.yml`) used `migrate.sh` and the harness; no job ran `strata plan` or `strata apply`.

What Strata 0.1.1 supports (verified, not assumed): `compile` (declared side rendered by a server, artifact out), `plan` (read-only diff of the project or against a target; exit 0 allow or already matches, 1 block, 2 requires approval **or** no plan could be produced, so only a JSON plan with `"verdict":"requires-approval"` on stdout makes a 2 an approval), `apply --confirm [--approve] [--allow-drops]` (the whole plan in one transaction), `deploy --artifact` (same flags, plus `--public-key --require-signature`), `sign`/`keygen`, `drift --artifact` (0 matches, 1 differs, 2 could not tell), `check`/`validate` for proposed SQL, `verify --root` (exact release identity; source Lifecycle.fs at the tag: 0 healthy, 2 invalid invocation, 3 not the pinned release). `apply` exits 0 applied, 1 a statement failed and the transaction rolled back, 2 refused (gate, a change that cannot be written as DDL, or the schema changed while planning). Strata never returns 3 from `plan`, `apply`, `deploy` or `drift`. The exit code 3 that `deploy/migrate.sh --check` and `./dev db plan` return is those scripts' own (changes or data steps pending), kept from the previous `migrate.sh --check`. It models tables, columns, constraints, indexes, routines, triggers, grants, policies, enums, domains, extensions and reference rows. It has no data backfill, no down migration and no saved plan: `apply` re-plans.

Findings that bound the design:

1. `plan` and `compile` do not execute table bodies. A NOT NULL column without a default on a populated table is classified ALLOW and then fails at `apply` with 23502; an unknown column type likewise (42704). The failure is safe (rolled back, exit 1, "The database is unchanged"), but the gate's ALLOW is not a data-safety verdict.
2. Creating the append-only trigger is always REQUIRES-APPROVAL, because Strata is given no SQL corpus that could clear it. A fresh database therefore needs an explicit approval.
3. `starter` package revision 1 gained a rule ("offer") in place after rooms on it could exist (between merge #23 and this record). Not a schema matter and not changed here; recorded as a defect for the owner (see "Open owner judgments").

## Decision

1. **Strata owns the schema.** `db/schema/**` and `db/strata.json` are the single declaration; every schema change is an edit to a declared file, never a hand-written migration that restates it. The home-grown baseline ledger is retired as a schema mechanism.
2. **One path applies it.** `deploy/migrate.sh` is the only code that changes a database: backup (when the database holds data) -> prepare (the `aevor_deploy` ledger schema and the `aevor_purger` role, which are cluster-level and outside Strata's contract) -> `strata plan` -> `strata apply` -> a second plan that must propose 0 changes -> data steps -> application grants. `./dev db plan|apply|verify|recover` (tools/dev/db.sh) wraps it, adding only the scope: the local development database or a disposable `aevor_rehearsal_*`/`aevor_e2e_*` database on this machine.
3. **Review is explicit.** `plan` is read-only and prints a plan id (sha256 of Strata's JSON plan). A plan Strata marks requires-approval is applied only when the operator supplies that id (`AEVOR_STRATA_APPROVE`, `./dev db apply --approve <id>`), which passes Strata's own `--approve`. A blocked plan stops with Strata's diagnostic. `--allow-drops` is never passed by any Aevor script: a removal is a separate, manual owner decision.
4. **The host never applies schema.** Start-up remains check-only (`/health/ready`). No application-startup DDL is permitted.
5. **Data changes are separate and bounded.** A transformation of existing rows is a reviewed SQL file in `db/migrations/`, run by the existing ledger once, in one transaction with its ledger row, after the Strata step. It must be safe to retry (a guarded UPDATE) and must not touch `aevor.room_event` (append-only; changes to an event's meaning are an upcaster, AV-080). The ledger therefore survives for data steps only; it is not a framework and gains no features. A constraint that existing rows could violate is introduced in stages across releases: nullable column (Strata), backfill (data step), verify, then tighten (Strata). Rows written by the application between stages follow the column's declared default or are covered by the guarded backfill.
6. **Releases ship the artifact.** The release path compiles `db/` to `aevor.strata` against PostgreSQL 16, signs it, deploys the same bytes to staging then production with `strata deploy --require-signature --public-key`, records the artifact sha256 per environment, and runs `strata drift` afterwards, reporting 1 (differs) and 2 (could not tell) distinctly. That workflow is a separate work item built on this decision; this record fixes its commands and its prohibition on `--approve`/`--allow-drops` in the default path.
7. **Pinned release.** Behaviour is that of Strata 0.1.1 as `conditor.json` pins it, checked by `strata verify --root` before any use. Where Strata main differs, the pinned release governs.

## Consequences

- A fresh database and an upgraded database converge by the same command; running it twice proposes zero changes.
- `db/migrations/0001_fault_log.sql` (WI-0190, #76) becomes declared files (`tables/fault_log.sql`, routine, trigger); the file is removed. Databases that applied it hold a ledger row for a file that no longer exists, which is ignored.
- The e2e check "ledger holds N schema files" is replaced by equivalent checks on the Strata plan (the capability it proved, a fresh database migrating idempotently, is unchanged).
- Strata is a deployment prerequisite on the machine that migrates; CI installs the pinned release with Conditor.
- The test harness remains a separate loader until a follow-up moves it onto `strata apply`; the rehearsal proves the declared project and the live schema agree.

## Open owner judgments

- Whether `starter` r1's in-place change (finding 3) needs a new revision.
- Who holds the production signing key and approves the production environment (the workflow is configured with secret names only).
- Whether the gate's ALLOW for a NOT NULL column on a populated table should be raised with the Strata maintainers.

## Revisit when

Strata gains a backfill or saved-plan capability, or the baseline moves to a Strata release that changes the exit codes recorded here.
