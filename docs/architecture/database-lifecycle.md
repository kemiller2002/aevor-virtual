# Database lifecycle

Decision: DF-AEVOR-2026-0022. Operator procedures: `docs/operations/database.md`.

| Stage | Who | Command (Strata 0.1.1) |
|---|---|---|
| Declare | `db/schema/aevor/**`, listed in `db/strata.json` | edit files; `strata compile --project db --out <file>` reads them |
| Plan (read-only) | `deploy/migrate.sh --check`, `./dev db plan` | `strata plan --project db --json --brief` |
| Review | a person | the plan id is the sha256 of that JSON; approval names it |
| Apply | `deploy/migrate.sh`, `./dev db apply` | `strata apply --project db --confirm [--approve]`, one transaction |
| Check | same script, then `./dev db verify` | a second `strata plan` must report `changeCount` 0 |
| Data step | `db/migrations/*.sql` through the ledger | after Strata, once, retry-safe |
| Release | artifact path (separate work item) | `compile`, `sign`, `deploy --artifact --require-signature`, `drift` |

Rules: the host never applies schema (`/health/ready` only checks); no script passes `--allow-drops`; `--approve` is reached only with a plan id; a failed `apply` rolls back and exits non-zero, and re-running is the retry; a data step never touches `aevor.room_event`; a constraint existing rows could violate is staged (nullable, backfill, verify, tighten) across releases.

Not owned by Strata: the database, the `aevor_deploy` ledger schema, the `aevor_purger` role and login roles (cluster-level, created by `deploy/sql/prepare.sql` or the owner), and application grants (`deploy/sql/grants.sql`, role names are deployment-specific).
