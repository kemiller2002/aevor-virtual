# Echelon capability inventory

AV-152. The machine-readable inventory is
[`capability-inventory.json`](capability-inventory.json); this page summarizes it.
`tests/Aevor.Foundation.Tests/CapabilityInventoryTests.fs` holds its pins equal to
`conditor.json`, `package.json` and `Directory.Packages.props`, checks the registry authority's
SHA-256, and requires a reason and revisit condition for every system not adopted.

**Registry authority:** echelon-current 1.43.0, resolved for linux-x64 by
`echelon-registry/tools/resolve-profile.fsx` at kemiller2002/echelon-registry@328bfbf; the
result is byte-identical to the registry's `channels/echelon-current/linux-x64.json` and is
committed as `.conditor/authority/resolved-release-set.json`
(sha256 `4851c24d52cf3a7ef6dd2ccec26ef7a97c769dd06076b51dfede387c5a8cf8c9`, the same file
Chrona and Summa pin). Decision: DF-AEVOR-2026-0009.

## Adopted

| System | Pin | Serves | Entry point | Evidence | Status |
|---|---|---|---|---|---|
| conditor | 0.10.31 (native release) | bootstrap, clean-checkout verify | `conditor.json`, `.conditor/lock.json` | CI `Conditor verify` | pinned |
| praxis | 3.26.0 | work records, decisions, validation, requirement catalogue | `./praxis`, `requirements/av-catalog.json` | CI `Praxis validation`; manifest check; TraceabilityTests | verified |
| ordo | 1.20.0 | room, seat, card, reaction transitions | `.echelon/state-model.json`, `src/Aevor.Table/Lifecycles.fs` | StateModelTests; `ordo verify --integrity-only` | verified |
| limen | 0.9.1 | browser effects | `src/kernel/bootstrap.ts`, `limen.config.json` | type-check and browser smoke in CI | planned |
| limen-fsharp | 0.9.0 | typed routing, URL standard | `src/engine/Routes.fs`, `.echelon/routes.json` | RouteTests | verified |
| forma | 1.0.1 | interactive components | `package.json`, `src/kernel/index.html` | installed in CI | pinned |
| folio | 0.4.1 | printable rules references, cards and handouts (AV-059, AV-106, AV-156) | `package.json`, `src/kernel/index.html` (print view) | installed in CI | pinned |
| echelon-theme | 1.1.0 | Echelon Design System; base for the Aevor theme | `package.json` | installed in CI | pinned |
| aegis | 2.0.2 | operational fault boundaries | `src/Aevor.Session/Faults.fs`, `src/engine/Operational.fs` | FaultTests, EngineTests | verified |
| strata | 0.1.1 | PostgreSQL schema, migration review | `db/strata.json` | local compile/plan/apply on PostgreSQL 16 (EV-AEVOR-2026-0001); SchemaTests | pinned |
| dokimos | 0.11.1 | revision-linked quality evidence | `.github/workflows/dokimos.yml`, `.dokimos/policy.json` | CI `Dokimos` | verified |
| visual-engineering | 1.0.1 | UI design and review guidance | `.visual-engineering/`, AGENTS.md block | `conditor verify` | pinned |

## Not adopted

| System | Status | Reason | Revisit when |
|---|---|---|---|
| communication-engineering | blocked | Its pinned source commit is fetched by git; the sandbox git proxy refused the fetch. Not faked. | A session with read access runs `conditor init` with it declared (EQ-090) |
| percepta | deferred | No Aevor screen yet for experience checks | First Forma screen (EQ-088, WI-0008) |
| arca | deferred | Authoring records are experiments-stage (AV-159) | Package authoring enters scope (WI-0003) |
| fides | deferred | No staff/author sign-in in the pilot; guests use seat credentials (AV-160) | A staff or author workflow is scheduled |
| vigila | deferred | Registered, no release in echelon-current | A release enters echelon-current |
| vitium | inapplicable | Not in the Registry | The Registry records a compatible release |
| transitus | inapplicable | Not in the Registry; bulk import out of scope | Bulk import enters scope and a release exists |
| iter | deferred | Registered, no release; Limen.Routing covers typed routes (AV-154 assessment) | Iter publishes a release |
| tutela | inapplicable | Not called for by AV-152..AV-165 | A requirement names it |
| summa-contracts | inapplicable | Billing contract for Chrona | Aevor integrates with Summa |

## On upgrade (AV-165)

Run `conditor upgrade --current` against the new resolved set, update this inventory, rerun
`conditor verify`, and re-exercise each adopted system's entry point. The CI `Conditor verify`
job pins the workstation plan digest, so a changed release set fails until it is reviewed.
