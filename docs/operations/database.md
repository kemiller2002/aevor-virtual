# The database: declare, plan, apply, verify, recover

Decision: DF-AEVOR-2026-0022; model: [database-lifecycle](../architecture/database-lifecycle.md).
The signed staging-then-production release of the artifact is [release.md](release.md).
Covers AV-079, AV-080, AV-158. Strata is **0.1.1** (commit
`f650d91e2930dfcbe82a1d2c52d8c5245e0f9996`), the release `conditor.json` pins;
`strata verify --root .` must report `healthy: true` before any command here runs
(the scripts check it). The tools never print a connection string or password.

## Who owns what

| Thing | Owner |
|---|---|
| Tables, columns, constraints, indexes, routines, triggers | `db/schema/aevor/**`, listed in `db/strata.json`; applied by Strata only |
| The database, the `aevor_deploy` ledger schema, `aevor_purger`, login roles | cluster level: `deploy/sql/prepare.sql` (idempotent) or the owner |
| Application grants | `deploy/sql/grants.sql` (role names are per deployment) |
| One-shot data transformations | `db/migrations/*.sql`, once each, via the ledger |
| Start-up | the host only **checks** (`/health/ready`); it never creates or alters schema |

## Local: `./dev db`

Target: `aevor_dev` (`AEVOR_DEV_DB` to rename) on this machine; any other host or
database name is refused (disposable `aevor_rehearsal_*`/`aevor_e2e_*` are allowed).
Credentials: `PGUSER` plus `PGPASSWORD` or `PGPASSFILE`.

```sh
./dev db create             # CREATE DATABASE aevor_dev if absent
./dev db plan               # strata plan (read-only); exit 0 current, 3 changes pending, 1 blocked
./dev db apply              # a plan Strata marks requires-approval is refused...
./dev db apply --approve <plan id>   # ...until you pass the id `plan` printed (you reviewed that plan)
./dev db verify             # exit 0 only if the plan is empty and sequences match events
./dev db recover            # after a failure: state, backups, next step
./dev db recover --from <backup.dump>   # replace the target with a backup
```

`tools/dev/db.sh` is what `./dev db` calls. `apply` is `deploy/migrate.sh`, the same
code deployment uses: backup when the database holds data (`.dev/backups`), prepare,
`strata apply --confirm` (one transaction), a second plan that must propose 0
changes, then data steps, then grants. A fresh database always needs approval once:
creating the append-only trigger is requires-approval because Strata is given no SQL
corpus that could clear it.

## Deployment

`deploy/migrate.sh` with `PGHOST PGUSER PGDATABASE` (+ `PGPASSWORD`/`PGPASSFILE`),
`AEVOR_BACKUP_DIR`, optional `AEVOR_APP_ROLE`:

```sh
deploy/migrate.sh --check                  # read-only; prints the plan and its id
AEVOR_STRATA_APPROVE=<id> deploy/migrate.sh   # when the gate asked for approval
```

`--allow-drops` is never passed. An object the database has and `db/` lacks is reported by
Strata ("not proposed") and left alone; removing one is a manual owner decision.

## Exit codes (who returns what)

| Command | Code | Meaning |
|---|---|---|
| `strata plan` | 0 / 1 / 2 | allow or already matches / block / approval required, **or no plan produced** (cannot connect, unreadable project) |
| `strata apply`, `deploy` | 0 / 1 / 2 | applied / a statement failed, rolled back / refused (gate, cannot be written as DDL, schema changed while planning) |
| `strata drift` | 0 / 1 / 2 | matches / differs / could not tell |
| `strata verify --root` | 0 / 2 / 3 | pinned release / invalid invocation / not the pinned release |
| `deploy/migrate.sh --check`, `./dev db plan` | 0 / 3 / 1 | current / **3 = changes or data steps pending (these scripts' own code; Strata never returns 3 from plan)** / blocked, unusable, or no plan |

The scripts treat a plan exit 2 as an approval only when Strata printed a JSON plan with verdict `requires-approval`; otherwise they report "could not plan" and exit 1. Evidence: the rehearsal's exit-code cases (missing database, unreadable project, wrong release).

## Failure and recovery

A failed `strata apply` is one rolled-back transaction: exit non-zero, Strata prints
the PostgreSQL error and `ROLLED BACK. The database is unchanged`. Fix the cause
(the declared file or the data) and run the same command again: that is the retry.
Strata has no down migration; to return to an earlier state after a *successful*
apply, restore the pre-migration backup (`deploy/restore.sh`, `./dev db recover --from`).
A failed data step also rolls back with its ledger row.

What `plan` cannot see (Strata 0.1.1, observed): a NOT NULL column with no default
on a table that holds rows is classed ALLOW and fails at `apply` (23502); an unknown
column type likewise (42704). Both are safe failures. Avoid the first by staging.
Both observations were reported upstream (authorised by the owner, 2026-12-01; these are reports, not fixes):
[kemiller2002/strata#40](https://github.com/kemiller2002/strata/issues/40) (the ALLOW verdict, with an empty-table
control) and [#39](https://github.com/kemiller2002/strata/issues/39) (the compile order of a table's check
constraints, which is why two compiles of one source can differ in bytes). The staged change below is the
workaround for #40; `tools/dev/rehearse-upgrade.sh` case 3 exercises it (nullable column, a late write between
stages, a retry-safe backfill, row validation, then the requirement as a `CHECK`, because Strata cannot write
`SET NOT NULL`). When #40 is fixed, revisit the staging advice.

## Data changes (backfills)

Strata 0.1.1 changes structure and declared reference rows; it does not transform
existing rows. For that, add `db/migrations/NNNN_name.sql`: a reviewed, **retry-safe**
statement (for example `UPDATE ... WHERE new_col IS NULL`), run once after the Strata
step in one transaction with its ledger row, refused if edited afterwards. Never touch
`aevor.room_event` (append-only; a changed event meaning is an upcaster, AV-080).
To add a constraint existing rows may violate, stage it across releases:

1. declare the column nullable (Strata);
2. ship the backfill data step, check that no row is NULL;
3. declare NOT NULL (Strata).

## Upgrade rehearsal

`tools/dev/rehearse-upgrade.sh` (disposable databases only) proves: empty to current;
a database on baseline `9927ac7` (before `room_lineage`/`room_purge`; a real earlier
revision) holding a room played by the host at that commit upgraded and resumed by
the current host; a failing update and its retry; a backfill; and the
compile/sign/deploy/drift mechanics with a throwaway key. The baseline host has no
rule with an offer policy in its shipped starter package, so the script applies
`tools/dev/rehearsal/baseline-offer-rule.patch`, which adds the same `offer` rule the
current `aevor-starter` r1 carries, to a scratch worktree only.
```sh
PGHOST=localhost PGUSER=... PGPASSWORD=... tools/dev/rehearse-upgrade.sh
```
