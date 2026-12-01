# Releasing the database artifact

Covers WI-0212 and DF-AEVOR-2026-0022 (decision 6). **Nothing here has been run
against a hosted environment.** The release path is exercised end to end, with
disposable databases and a temporary key, by the
[Release database self-test](../../.github/workflows/release-database-selftest.yml)
([`tools/release/selftest.sh`](../../tools/release/selftest.sh)). The first live
production deployment is an owner decision made through the normal release
process; no agent dispatches the release workflow.

How a database is migrated on a developer or single-host machine is a different
path (`deploy/migrate.sh`, [deploy.md](deploy.md)). This page is the signed,
promoted path: **build once, sign, deploy the same bytes to staging, then to
production.**

## Shape

| Stage | Workflow | What happens |
|---|---|---|
| Build | [`database-artifact.yml`](../../.github/workflows/database-artifact.yml), every PR and `main` | Conditor installs the pinned Strata; `strata verify --root` proves it is the release `conditor.json` pins; `strata compile --project db --out aevor.strata` against an empty PostgreSQL 16 service; sha256 recorded; `aevor.strata`, `aevor.strata.sha256`, `build.json` uploaded as `aevor-strata-<commit>`. |
| Sign | [`release-database.yml`](../../.github/workflows/release-database.yml) job `sign` | Fetches **that CI artifact** for the commit, checks it against the digest the operator typed, signs it with `AEVOR_STRATA_SIGNING_KEY`, uploads `aevor-strata-signed`. |
| Staging | job `deploy-staging` (environment `staging`) | `tools/release/db-target.sh`: digest check, preview against the real target, apply, `strata drift`. |
| Production | job `deploy-production` (environment `production`, `needs: deploy-staging`) | The same bytes, the same checks, after staging succeeded and the environment's reviewers approved. |

Both deployments verify the signature with the committed public key
(`strata deploy --public-key deploy/release/strata-release.pub --require-signature`).

### Why the release reuses CI's bytes and never recompiles

`strata compile` renders the declared side on a PostgreSQL server, and its
output **depends on the database it connects to**. Measured with Strata 0.1.1
against PostgreSQL 16.15, the same `db/`:

| Compile database | Result |
|---|---|
| empty, owned by the login | digest `7137ed79...` (every time, and identical across such databases) |
| unrelated schemas and tables present | the same `7137ed79...` |
| already holding the declared `aevor` tables | a different digest (9 tables normalised instead of 2) |
| a login without CREATE on the database (the `postgres` database) | a different digest, and the artifact carries the warning "could not normalise declared tables (42501)", so defaults and checks would be reported as not-compared |

The artifact also records the compiling server's full version (`compiledWith.full`), so the same `db/` compiled by two different PostgreSQL 16 builds (a developer's distribution package and CI's `postgres:16` image) has two digests. CI is the one canonical builder; a digest from a workstation is not comparable.

Strata 0.1.1 also does not emit a table's check constraints in a stable order: two compiles against the same empty database were seen to differ in bytes (different digests) with identical content. That alone rules out "rebuild and compare digests"; the content comparison in CI is a sanity check, and `build.json` records whether the two builds were byte-identical.

So "rebuild and compare" is only a proof when both builds use an equally empty,
owned database. The release does not rely on it: CI builds once (compiling twice against
the same empty service, the two must agree on content, and the artifact must carry no warnings, or CI fails),
records the sha256, and the release workflow downloads those bytes, verifies the
sha256 the operator named, signs them and promotes only them. Signing writes
the signature into the file, so the deployed digest is the **signed** sha256;
the unsigned (CI) digest and the signed digest are both recorded.

### Public key: a committed file

The trusted public key is `deploy/release/strata-release.pub`, committed. A
repository variable could be edited by anyone with admin rights without review
and is not tied to a commit; a file changes only through a reviewed pull request
and the release of a commit uses the key committed at that commit. The key is
public, so committing it discloses nothing. The workflow refuses to run if the
file is absent or is not a PEM public key. **The private key is never committed,
logged or written outside the signing step's temporary file, which is shredded.**

## Operator steps (owner)

### 1. Generate the real key pair, offline

On a machine you trust, with the pinned Strata (`strata keygen` needs no
database):

```sh
strata keygen --key aevor-release.pem --public-key aevor-strata.pub
```

Keep `aevor-release.pem` in your password manager or vault. Whoever can read it
can sign artifacts that production accepts. Commit **only** the public key, as
`deploy/release/strata-release.pub`, in a reviewed pull request.

### 2. Secrets and environments (names only)

Create these GitHub environments (Settings, Environments). The workflow
references them whether or not they exist; it does not create them.

| Environment | Protection | Secret |
|---|---|---|
| `release-signing` | required reviewers (the people allowed to sign); deployment branches: `main` | `AEVOR_STRATA_SIGNING_KEY`: the full PEM text of the private key |
| `staging` | optional reviewers | `AEVOR_STAGING_STRATA_PG`: Npgsql connection string for the staging database, e.g. `Host=...;Port=5432;Username=...;Password=...;Database=...;SSL Mode=Require` |
| `production` | **required reviewers**; deployment branches: `main` | `AEVOR_PRODUCTION_STRATA_PG`: the same, for production |

Use environment secrets (not repository secrets) so a job outside the
environment cannot read them. There are no repository variables. The deploying
login needs to create and alter objects in the `aevor` schema of its database.
Cluster-level preparation (the `aevor_deploy` schema, the `aevor_purger` role,
application grants) is outside Strata's contract and outside this release; see
[database.md](database.md) and [deploy.md](deploy.md).

Optionally add the `Database artifact` and `Release database self-test` checks
to the branch protection for `main` (`.github/branch-protection.json` is the
owner's file; this work does not change it).

### 3. Run a release (a person, from the Actions tab)

1. Merge to `main`; wait for `Database artifact` to pass. Copy the **sha256**
   from its run summary.
2. Dispatch `Release database` on `main` with `commit` (the full 40-character
   sha), `artifact_sha256` (the value just copied) and, by default, nothing
   else.
3. Approve the `release-signing` deployment if reviewers are required. The job
   signs, then `staging` deploys and checks drift.
4. Approve the `production` deployment. It deploys the same signed bytes.

### 4. Which digest reached each environment

Every environment job writes `deployment.json` and a job summary, and uploads
them as artifact `deployment-staging` / `deployment-production` (diagnostics
included, also when the job failed). `artifactSha256` is the sha256 of the
signed `aevor.strata` that Strata deployed; it must equal `signedSha256` in
`aevor-strata-signed/release.json`, and `unsignedSha256` there equals the
digest CI recorded. The `staging` and `production` environments' deployment
history in GitHub ties each job to its run. To audit later:

```sh
jq '{environment, artifactSha256, planId, approvalSupplied, applied, outcome, drift, finishedAt}' deployment.json
sha256sum -c aevor.strata.sha256
```

## When the job stops

`tools/release/db-target.sh` exit codes (Strata's own are 0, 1 and 2; Strata
exits 2 for a requires-approval plan, for a refusal and for an internal fault,
so the script reads Strata's output and never the number alone):

| Exit | Meaning | Changed? | What to do |
|---|---|---|---|
| 0 | deployed (or already matched) and no drift | yes / no | nothing |
| **1** | Strata **BLOCKED** the plan | no | Read `findings.md` / `diagnostic.txt`. A block is known breakage and is never overridden: fix the declared schema (a new commit, a new artifact) or the target's data. |
| **2** | the gate **REQUIRES APPROVAL** | no | See below. |
| 3 | refused before any change: digest differs, signature rejected, unreadable artifact, unreachable target, different PostgreSQL major | no | Read `diagnostic.txt`. Wrong or unsigned bytes mean something is wrong upstream: stop and find out. |
| 4 | the apply **failed and rolled back** (for example a NOT NULL column without a default on a populated table: the plan says ALLOW, the apply fails with 23502) | no | Strata's transaction rolled back; read `deploy.log`, fix, release a new commit. |
| 5 | drift: the target **differs** from the artifact | n/a | `diagnostic.txt` lists the differences. Do not promote; find out who changed the database. |
| 6 | drift: Strata **could not tell** | n/a | Not a difference and not a match. `diagnostic.txt` has Strata's reason (often an unreachable target or an unreadable catalog). Re-run once the cause is fixed. |

`not-compared.md` (and the job summary) always lists what Strata reported it
could not compare, even when drift is clean: check constraints whose
expressions exist on both sides, privileges held by PUBLIC, the plpgsql
extension. Treat that list as the limit of what "no drift" means.

### Exit 2: approving a plan

A fresh (empty) database **always** stops here: creating the append-only
trigger on `aevor.room_event` is a requires-approval change, because Strata is
given no corpus that could clear it (DF-AEVOR-2026-0022, finding 2). An
additive upgrade (a new nullable column, a new index) is ALLOW and needs no
approval.

1. Read the job summary: it lists each finding that needs a decision, with
   Strata's reasoning, and prints the **plan id** for that environment (the
   sha256 of Strata's preview of this artifact against this target).
2. If you accept the findings, dispatch the release again with the same
   `commit` and `artifact_sha256`, and put the id in `approve_staging_plan`
   (or `approve_production_plan`). The script passes Strata's own `--approve`
   only when the id equals the plan it just computed from the live target, so
   approving is tied to the exact plan you read; if the target changed, the id
   no longer matches and the job stops again.
3. Staging and production have different plan ids. Production's appears only
   after production is reached (so after its reviewers approve); dispatch
   again with both ids. Staging, already deployed, reports "already matches"
   and the run proceeds.

`--allow-drops` is never passed. A removal is an owner decision made outside
this workflow.

## Testing

`tools/release/selftest.sh` (workflow `Release database self-test`) makes a
temporary key pair with `strata keygen`, deploys to two disposable databases and
asserts, among others: the first deploy stops with exit 2 and changes nothing; a
wrong plan id does not approve; the named id does; an additive upgrade deploys
with no approval; staging and production receive the same digest; a tampered
artifact, an unsigned artifact, an artifact signed by another key, a good
signature checked against another public key, and bytes that differ from the
recorded digest are all refused (exit 3) with the target unchanged; a failing
apply exits 4, rolls back, and the chain does not reach production, whose
schema is untouched and which has no deployment record; drift reports exit 5
(differs) and exit 6 (indeterminate) distinctly and lists what could not be
compared. `tools/release/check-release-workflow.py` proves, and
`--self-check` proves the guard itself, that `deploy-production` needs
`deploy-staging`, has no `if:`, is bound to the `production` environment, and
that no `--approve` or `--allow-drops` is in the workflow.

Not exercised: a real hosted environment, GitHub's environment protection rules
(required reviewers), the real signing secret, and a Strata exit 1 (block) on a
preview, which needs `--allow-drops` and an indexed corpus to produce. Exit 1 is
handled and documented but only its apply-time counterpart (exit 4) is tested.

## Pinned release

Strata 0.1.1 (commit `f650d91e2930dfcbe82a1d2c52d8c5245e0f9996`), as
`conditor.json` pins it, installed by the same Conditor version and reviewed
workstation plan digest that `conditor-verify.yml` pins (the install action reads
them from that file, so there is one place to move). Before any use,
`tools/release/db-artifact.sh identity` runs `strata verify --root` and compares
the reported release with `conditor.json`.
