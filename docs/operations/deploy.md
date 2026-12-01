# Deploying Aevor Virtual

Covers AV-079 (repeatable deployment, schema migration, backup and restore) and
WI-0062 (the page and `/api` on one origin, no CORS). The definition is in
[`deploy/`](../../deploy/). **Nothing here has been run against a real host.**
It is exercised end to end, locally and in CI, by
[`deploy/e2e.sh`](../../deploy/e2e.sh) (workflow
[`deploy.yml`](../../.github/workflows/deploy.yml)). The owner's part is listed
under [What remains for the owner](#what-remains-for-the-owner).

## Shape

One process, one origin. The ASP.NET host serves the static client (set
`Aevor:Site:Root`) and `/api`, so the browser never makes a cross-origin call
and CORS stays off: credentials travel in the `Authorization` header, and a
cross-origin surface would add risk without need. State is PostgreSQL only,
the store the persistence architecture already specifies (events, checkpoints,
seat access); no other backend is introduced.

| Script | Does |
|---|---|
| `deploy/build.sh` | `dotnet publish` the host, publish the WebAssembly client engine, `npm ci`, assemble `deploy/out/{server,site,db}` and a `MANIFEST.sha256`. |
| `deploy/migrate.sh` | Applies pending schema files once each, in order, with a ledger. `--check` reports pending files (exit 3). |
| `deploy/backup.sh [label]` | `pg_dump` of the `aevor` and `aevor_deploy` schemas, sha256 sidecar, expiry by retention. |
| `deploy/restore.sh <dump>` | Verifies the sidecar, restores into an empty database, migrates, re-grants, checks integrity. |
| `deploy/start.sh` | Runs the built host. |
| `deploy/healthcheck.sh <url>` | `/health` is `ok` and `/health/ready` is `ready`; `AEVOR_HEALTH_WAIT=<s>` retries. |
| `deploy/e2e.sh` | The local end-to-end proof. |

Requirements on the machine that builds: the .NET SDK in `global.json`, Node 22
with npm. On the machine that runs: the .NET 10 runtime, and for the scripts
`psql`, `curl`, and `pg_dump`/`pg_restore` of **exactly the server's major version** (16): a newer client writes statements an older server rejects (`SET transaction_timeout` from 17), so `backup.sh` and `restore.sh` select `/usr/lib/postgresql/<major>/bin` when installed and otherwise refuse, naming both versions. PostgreSQL 16.

## Build (reproducible)

```sh
deploy/build.sh            # writes deploy/out; AEVOR_DEPLOY_OUT overrides
```

Inputs are pinned: SDK (`global.json`), NuGet (`Directory.Packages.props`),
npm (`package-lock.json`, installed with `npm ci`), and .NET builds are
deterministic. `deploy/out/MANIFEST.sha256` lists every file's hash; two builds
of one commit have identical manifests, which `e2e.sh` asserts.

## Configuration

Set as environment variables (`:` becomes `__`). Values are never printed by
any script or by the host.

| Setting | Variable | Required | Meaning |
|---|---|---|---|
| `Aevor:Database` | `AEVOR__DATABASE` | yes | Npgsql connection string of the **application** login. |
| `Aevor:PurgeDatabase` | `AEVOR__PURGEDATABASE` | no | Connection string of a login in `aevor_purger`; without it a purge is unavailable. |
| `Aevor:Research:ExportSalt` | `AEVOR__RESEARCH__EXPORTSALT` | when research export is on | At least 16 characters. |
| `Aevor:Research:Export` | `AEVOR__RESEARCH__EXPORT` | no | `on` switches research export on. Setting a salt also means on. |
| `Aevor:Limits:<Name>` | `AEVOR__LIMITS__<NAME>` | no | `DisplayName`, `RoomName`, `SeatsPerRoom`, `RequestBytes`, `RecoveryFileBytes`, `PageSize`; positive whole numbers. |
| `Aevor:Site:Root` | `AEVOR__SITE__ROOT` | no | Directory of the built client. `start.sh` defaults it to `deploy/out/site`. |
| `ASPNETCORE_URLS` | same | no | Listen address; `start.sh` defaults to `http://127.0.0.1:5088`. |

The host exits with status 78 before opening a port when configuration is
unusable, one line per problem, naming the key and its variable (for example
`Aevor:Database (AEVOR__DATABASE) is missing`, or the salt being shorter than
16 characters while research export is on). A malformed limit or a missing site
directory is named the same way. `Aevor:Store=memory` is the local practice
mode and bypasses the database requirement; never set it in a deployment.

Scripts address PostgreSQL through libpq's own variables so no credential is on
a command line: `PGHOST PGPORT PGUSER PGDATABASE` and `PGPASSWORD` or
`PGPASSFILE`. `backup.sh` additionally requires `AEVOR_BACKUP_DIR` and
`AEVOR_BACKUP_RETAIN_DAYS`.

## Roles

`migrate.sh` creates the `aevor` schema, the migration ledger and the NOLOGIN
`aevor_purger` role (needs `CREATEROLE`, or create the role first). It never
creates a login or a password. Create these yourself:

1. A **migration** login that owns the schema objects (used by the scripts).
2. An **application** login (`AEVOR_APP_ROLE`): `migrate.sh` and `restore.sh`
   grant it `SELECT, INSERT` everywhere in `aevor`, and `UPDATE` on four tables.
   It holds no `DELETE` (DF-AEVOR-2026-0012); `e2e.sh` runs the host as exactly
   such a role.
3. Optionally a **purge** login that is a member of `aevor_purger`.

## Deploy, upgrade

```sh
export PGHOST=... PGUSER=<migration login> PGDATABASE=aevor    # + PGPASSWORD or PGPASSFILE
export AEVOR_APP_ROLE=<application login>
export AEVOR_BACKUP_DIR=/var/backups/aevor AEVOR_BACKUP_RETAIN_DAYS=<days>
deploy/migrate.sh                          # fresh or upgrade; safe to repeat
AEVOR__DATABASE='...' deploy/start.sh &    # then:
AEVOR_HEALTH_WAIT=60 deploy/healthcheck.sh http://127.0.0.1:5088
```

Migration rules:

- Baseline: the files in `db/strata.json` (room table, tables, indexes,
  routines, triggers). Later changes: add `db/migrations/NNNN_name.sql`, applied
  after the baseline in name order. Each file runs in its own transaction with
  its ledger row (`aevor_deploy.schema_migration`): a failing file changes
  nothing, and a repeat run applies nothing twice.
- A baseline or migration file edited after it was applied is **refused**,
  naming the file. Because `db/` is a Strata project (desired state), a Strata
  change to an existing object must also ship as a `db/migrations` file.
- **A backup is taken before any migration of a database that holds data**; if
  the backup fails, nothing is migrated.
- A database with an `aevor` schema but no ledger (not made by this tool) is
  refused rather than guessed at.
- Event payloads are never rewritten; an event-shape change adds an upcaster
  (AV-080, `Schema.EventSchemaVersion`).

Rolling back an upgrade is a restore (below); migrations have no down step.

## Backup and restore

`backup.sh` writes `aevor-<utc>-<pid>-<label>.dump` plus `.sha256` into
`AEVOR_BACKUP_DIR` (mode 0700) and deletes backups older than
`AEVOR_BACKUP_RETAIN_DAYS`. That setting is **the retention period the
participant statement promises** (AV-064, "kept for the retention period the
operator sets, and then expire"); the owner chooses the number. A backup holds
every room in full, credential hashes included: store it as carefully as the
database. Copying backups off the host is not scripted (see below).

```sh
# restore into a new, empty database (preferred):
createdb aevor_restored
PGDATABASE=aevor_restored deploy/restore.sh /var/backups/aevor/aevor-...dump
# then point AEVOR__DATABASE at it and start the host.

# replace in place (host stopped; a pre-restore backup is taken first):
AEVOR_RESTORE_REPLACE=yes deploy/restore.sh <dump>
```

`restore.sh` refuses a dump whose sidecar is missing or does not match, refuses
a target that already holds data, migrates an older backup forward, re-applies
the grants, and checks that every room's sequence allocator equals its last
event. Participants return with their existing credentials (AV-122); the
per-room resume of an outstanding action is proven by `RecoveryTests`.

## What is proven, and by what

CI workflow **Deployment** runs `deploy/e2e.sh` on every pull request and push
to `main`, against PostgreSQL 16 and Chromium, and fails on any miss:

- two builds of one commit have identical manifests;
- the host refuses to start with no database, with a short salt (export on, or
  a salt set without the switch), and with a malformed limit; each names the
  setting, none prints a connection string or salt;
- a fresh database migrates (18 files), a second run applies nothing, and no
  backup is taken of an empty database;
- the host answers `/health` and `/health/ready`, serves the page, the
  WebAssembly runtime and `/api` from one origin, sends no CORS headers, and
  the real page, driven in Chromium, creates a room that reaches PostgreSQL
  without calling any other origin;
- a room created through the API; an upgrade to a rebuilt artifact with a
  pending migration takes a backup first, applies it once, rolls a failing file
  back completely, refuses an edited applied file; the room's events are
  byte-identical after the upgrade;
- backup writes and expires old files; a damaged dump is refused; a restore
  into an empty database verifies, refuses to overwrite data, and the restored
  instance serves the same room with the same credential, byte-identical
  events, accepts a new player, and is healthy.

`SettingsTests` (unit, in the normal build) pins the configuration refusals.

## What remains for the owner

None of this is decided or done by this definition:

1. **Choose a host.** A VM, container platform or PaaS with .NET 10 and a
   PostgreSQL 16 (managed or self-run). No Dockerfile is provided: Docker was
   not available where this was built, and an unrun image would be unproven.
   A process supervisor (systemd or the platform's) to run `deploy/start.sh`
   and restart it is the owner's.
2. **Create the secrets** and keep them out of the repository: the migration,
   application and purge logins and passwords, `AEVOR__DATABASE`, the research
   export salt (if research export is wanted; 16+ characters, kept stable or
   exports stop being comparable), and where the host reads them from.
3. **TLS and DNS.** The host listens on plain HTTP. Put a TLS-terminating
   reverse proxy or the platform's load balancer in front, choose the name,
   point DNS at it, and keep one origin (do not add CORS). Credentials are
   bearer tokens in a header: serve only over HTTPS. Consider restricting
   `/api/metrics` (unauthenticated, counts only) to the operator.
4. **Choose `AEVOR_BACKUP_RETAIN_DAYS`**, schedule `backup.sh` (cron or the
   platform), copy backups off the host and encrypt them, and rehearse a
   restore on the real database. State the chosen period in the participant
   statement.
5. **The first real deployment**: run the sequence above on the host, then
   `healthcheck.sh` against the public URL. Record the date and commit.
6. **Observability.** Faults go to Aegis's no-op sink (`Program.fs`), so
   nothing leaves the process; choose where logs and faults go, and alert on
   `/health/ready`.
7. **AV-044 on real devices**: the one-GM, six-player latency measurement
   needs this deployment and real networks (WI-0074).
8. Tagging a release commit stays with the owner (agent sessions cannot push
   tags).

Not proven here: any real host, TLS, DNS, a managed PostgreSQL, a process
supervisor, scheduled and off-host backups, load, and PostgreSQL versions
other than 16.
