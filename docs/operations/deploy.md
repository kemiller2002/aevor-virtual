# Deploying Aevor Virtual

Covers AV-079 (repeatable deployment, schema migration, backup and restore) and
WI-0062 (the page and `/api` on one origin, no CORS). The definition is in
[`deploy/`](../../deploy/). **Nothing here has been run against a real host.**
It is exercised end to end, locally and in CI, by
[`deploy/e2e.sh`](../../deploy/e2e.sh) (workflow
[`deploy.yml`](../../.github/workflows/deploy.yml)). The owner's part is listed
under [What remains for the owner](#what-remains-for-the-owner).

The signed, promoted database release (staging, then production) is
[release.md](release.md).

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
| `deploy/migrate.sh` | Brings the database to the schema declared in `db/` through Strata 0.1.1 (plan, approval by plan id, one-transaction apply, empty second plan), then runs one-shot data steps once each, then grants. `--check` prints the plan (exit 3 when anything is pending). See [database.md](database.md). |
| `deploy/backup.sh [label]` | `pg_dump` of the `aevor` and `aevor_deploy` schemas, sha256 sidecar; for pre-migration backups and manual recovery. It trims its own directory (default 14 days). The hosting platform's policy governs real retention. |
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
| `Aevor:Operations:MetricsToken` | `AEVOR__OPERATIONS__METRICSTOKEN` | no | Operator bearer token for `/api/metrics`, at least 32 characters. Unset: the endpoint answers 404 (off). See [Operations endpoints](#operations-endpoints-and-the-fault-log). |
| `Aevor:Operations:CorrelationKey` | `AEVOR__OPERATIONS__CORRELATIONKEY` | no | Host-only key (32+ characters) of the room correlation id in the fault log. Unset: no room correlation is recorded. A shorter key is refused. |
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
`PGPASSFILE`. `backup.sh` additionally requires `AEVOR_BACKUP_DIR`;
`AEVOR_BACKUP_RETAIN_DAYS` is optional (a whole number of days, default 14).

## Roles

`migrate.sh` (Strata creates the `aevor` schema) creates the migration ledger and the NOLOGIN
`aevor_purger` role (needs `CREATEROLE`, or create the role first). It never
creates a login or a password. Create these yourself:

1. A **migration** login that owns the schema objects (used by the scripts).
2. An **application** login (`AEVOR_APP_ROLE`): `migrate.sh` and `restore.sh`
   grant it `SELECT, INSERT` everywhere in `aevor`, and `UPDATE` on four tables.
   It holds no `DELETE` (DF-AEVOR-2026-0012), and on `aevor.fault_log` it holds
   `INSERT` only; `e2e.sh` runs the host as exactly such a role.
3. Optionally a **purge** login that is a member of `aevor_purger`.

## Deploy, upgrade

```sh
export PGHOST=... PGUSER=<migration login> PGDATABASE=aevor    # + PGPASSWORD or PGPASSFILE
export AEVOR_APP_ROLE=<application login>
export AEVOR_BACKUP_DIR=/var/backups/aevor      # AEVOR_BACKUP_RETAIN_DAYS is optional (default 14)
deploy/migrate.sh                          # fresh or upgrade; safe to repeat
AEVOR__DATABASE='...' deploy/start.sh &    # then:
AEVOR_HEALTH_WAIT=60 deploy/healthcheck.sh http://127.0.0.1:5088
```

Migration rules (DF-AEVOR-2026-0022; procedures in [database.md](database.md)):

- The schema is whatever `db/schema/**` declares, and **Strata applies it**:
  `strata plan` is read-only; `strata apply --confirm` runs the whole plan in one
  transaction, so a failure changes nothing and a rerun is the retry. Evolve the
  schema by editing the declared file, not by adding SQL.
- A plan the gate marks requires-approval (a new database always is: the
  append-only trigger) is applied only when `AEVOR_STRATA_APPROVE` equals the plan
  id `migrate.sh --check` printed. `--allow-drops` is never used.
- Data transformations are `db/migrations/NNNN_name.sql`, retry-safe, run once
  after the Strata step in one transaction with their ledger row
  (`aevor_deploy.schema_migration`); one edited after it ran is **refused**.
- **A backup is taken before any migration of a database that holds data**; if
  the backup fails, nothing is migrated.
- Event payloads are never rewritten; an event-shape change adds an upcaster
  (AV-080, `Schema.EventSchemaVersion`).

Rolling back an upgrade is a restore (below); migrations have no down step.

## Backup and restore

**The hosting platform decides how long database backups are kept and whether
copies are held off the server** (owner decision OWNER-2026-12-01-01). Its
backup policy is the one that applies to the deployment; no retention period or
off-site arrangement is defined, promised or tested by this repository, and the
host has not been chosen yet, so none is known. `backup.sh` and `restore.sh`
remain for two things the platform does not do for us: the **backup taken
before every migration** (so a bad upgrade can be rolled back) and **manual
recovery** onto a new database.

`backup.sh` writes `aevor-<utc>-<pid>-<label>.dump` plus `.sha256` into
`AEVOR_BACKUP_DIR` (mode 0700). Those files are not the retention policy: it
only deletes dump files in its own directory older than
`AEVOR_BACKUP_RETAIN_DAYS` (optional, default 14) so that directory does not
fill the disk. A backup holds every room in full, credential hashes included:
store it as carefully as the database. The participant statement (AV-064) says
that the hosting platform's backup policy decides how long backups are kept and
whether copies exist elsewhere, and that it does not promise a number of days.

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
- a fresh database migrates through Strata (refused without approval of the plan, applied with it, with an INSERT-only application role), a second run applies nothing, and no
  backup is taken of an empty database;
- the host answers `/health` and `/health/ready`, serves the page, the
  WebAssembly runtime and `/api` from one origin, sends no CORS headers, and
  the real page, driven in Chromium, creates a room that reaches PostgreSQL
  without calling any other origin;
- a room created through the API; an upgrade to a rebuilt artifact with a
  pending data step takes a backup first, applies it once, rolls a failing step
  back completely, refuses an edited applied step, and evolves the schema by editing
  a declared file through Strata; the room's events are
  byte-identical after the upgrade;
- `/api/metrics` answers 401 without the operator token (or with a wrong one)
  and 200 with it; a metrics token shorter than 32 characters is refused at
  start, naming the key; `/health` and `/health/ready` need no token;
- backup writes and expires old files, and defaults its retention to 14 days
  when `AEVOR_BACKUP_RETAIN_DAYS` is unset; a damaged dump is refused; a restore
  into an empty database verifies, refuses to overwrite data, and the restored
  instance serves the same room with the same credential, byte-identical
  events, accepts a new player, and is healthy.

`SettingsTests` and `MetricsAccessTests` (unit, in the normal build) pin the
configuration refusals; `FaultLogTests` proves the fault log against PostgreSQL.

## Operations endpoints and the fault log

**`/api/metrics`** (counters by stable code, no room, seat or content: AV-078)
is restricted in the host itself, not only at a proxy. With
`Aevor:Operations:MetricsToken` unset it answers **404**, as an unknown route
does: off by default. With a token of at least 32 characters it requires
`Authorization: Bearer <token>`, compared in constant time, and answers **401
with an empty body** to a missing or wrong token (a seat credential is not
one). The token is never logged or echoed; a token shorter than 32 characters
stops the host from starting and the message names the key, never the value.
Generate one with, for example, `openssl rand -hex 24`. `/health` and
`/health/ready` stay public. Whoever scrapes the counters (a monitor, a
person with `curl`) holds the token. One read-only token is enough for the
pilot; see [Rotating the metrics token](#rotating-the-metrics-token).

**The fault log** is a table, `aevor.fault_log`, declared by
`db/schema/aevor/tables/fault_log.sql`. When the host runs on PostgreSQL
(`Aevor:Store` is not `memory`), Aegis's sink writes each fault to it (AV-157);
local practice mode stores nothing. A row holds only: `occurred_at`,
`fault_type` (the exception's .NET type name), `error_code` (an `AEVOR.*` code),
`route` (the route **template**, for example `/api/rooms/{room}/commands`,
never the raw path), `http_status` (what the request was finally answered with),
`correlation_id` (Aegis's id for the fault, or the request's trace id for an
unhandled one) and `room_correlation`. Exception messages, stack traces,
request bodies, credentials, card contents and free text are never stored
(AV-061, AV-078): the table has no column for them, the stored text is a type
name, a code, a route template and ids, each matched against a pattern and
bounded by a `CHECK`. `FaultLogTests` and `CorrelationTests` seed exceptions
whose messages carry a credential, a card name and free text, send a request
whose path is free text, and assert none of it is in the table.

**Room correlation** (DF-AEVOR-2026-0030). `room_correlation` is an opaque id:
the first 16 bytes, in hex, of HMAC-SHA256 under `Aevor:Operations:CorrelationKey`
over the room id. It is not the room id, it grants no access, nothing in the
database turns it back into a room, and it is never in research exports,
metric names, seat responses or logs. To find a room's faults, an operator who
holds the key computes it from the room id and queries by it:

```sh
AEVOR__OPERATIONS__CORRELATIONKEY=<the host's key> deploy/room-correlation.sh <room id>
```

```sql
SELECT occurred_at, error_code, route, http_status FROM aevor.fault_log
 WHERE room_correlation = '<id from the script>' AND occurred_at > now() - interval '14 days';
```

Without a key the host records no room correlation (`NULL`). Changing the key
severs correlation with earlier rows, which expire within 14 days anyway.
Purging a room (AV-065) deletes its fault-log rows in the same statement and the
purge report counts them as `fault_log`. The old `room_id` column is retired:
never written, cleared by the data step `db/migrations/0001_clear_fault_room_ids.sql`,
kept only because Strata never drops a column.

### Cap and expiry

A fault-log row is removed at **14 days** or when **10000 newer rows** exist
(counted among rows still within 14 days), whichever removes it first.
`aevor.fault_log_expire()` applies both; the insert trigger runs it after every
fault and the host runs it hourly, so the limit holds even when no fault arrives.
An operator can also run `SELECT aevor.fault_log_expire();` (it returns the rows
removed). To change either number, edit `db/schema/aevor/routines/fault_log_expire.sql`
and apply it with `deploy/migrate.sh` (the plan is a routine replacement). A fault
write that fails (database down, timeout of 3 s) is swallowed, never fails a
request, and is counted in `/api/metrics` as `fault log write failed`. The
application role may `INSERT` into the table, call `fault_log_expire()` and the
scope count; it cannot read or delete (`deploy/sql/grants.sql`). Read the log
with an operator login:

```sql
SELECT occurred_at, error_code, fault_type, route, http_status, correlation_id
  FROM aevor.fault_log WHERE occurred_at > now() - interval '14 days' ORDER BY fault_id DESC LIMIT 50;
```

### Rotating the metrics token

One read-only token (`Aevor:Operations:MetricsToken`) is enough for the pilot.
To rotate it:

1. Generate a new secret (`openssl rand -hex 24`) and store it where the host reads its settings.
2. Restart the host with the new value. Nothing else changes; there is no overlap window and no second token, and `/api/metrics` is unavailable for the seconds of the restart.
3. Give the new token to whoever scrapes the counters. The old token now gets `401` and the new one `200`; `CorrelationTests` proves both.
4. A token that leaks is rotated the same way. Never put the token in a URL, a log or this repository.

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
   bearer tokens in a header: serve only over HTTPS. `/api/metrics` is off
   until you set `Aevor:Operations:MetricsToken` (32+ characters, kept secret).
4. **Learn and confirm the host's backup policy.** The platform decides
   retention and off-site copies (OWNER-2026-12-01-01); find out what it does,
   turn it on, and rehearse a restore from it on the real database. The
   participant statement deliberately names no number of days: if the policy is
   one you want to promise, say so there. `backup.sh` still runs before every
   migration by itself.
5. **The first real deployment**: run the sequence above on the host, then
   `healthcheck.sh` against the public URL. Record the date and commit.
6. **Observability.** Faults are written to `aevor.fault_log` (see above); decide
   who reads it and how often, and alert on `/health/ready`. Nothing is shipped
   anywhere else; process logs (type and route of an unhandled error only) go to
   wherever the platform collects them.
7. **AV-044 on real devices**: the one-GM, six-player latency measurement
   needs this deployment and real networks (WI-0074).
8. Tagging a release commit stays with the owner (agent sessions cannot push
   tags).

Not proven here: any real host, TLS, DNS, a managed PostgreSQL, a process
supervisor, the platform's backup policy, load, and PostgreSQL versions
other than 16.
