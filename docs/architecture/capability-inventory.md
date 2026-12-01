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

Each adopted entry in the JSON also lists `uses`: the files of its normal entry point and the
text that proves the supported interface is used there (AV-165). `CapabilityInventoryTests`
fails when a use disappears, so a removed integration cannot stay listed as adopted.

| System | Pin | Serves | Entry point | Evidence | Status |
|---|---|---|---|---|---|
| conditor | 0.10.32 (native release) | bootstrap, clean-checkout verify | `conditor.json`, `.conditor/lock.json` | CI `Conditor verify` | verified |
| praxis | 3.26.0 | work records, decisions, validation, requirement catalogue | `./praxis`, `requirements/av-catalog.json` | CI `Praxis validation`; manifest check; TraceabilityTests | verified |
| ordo | 1.20.0 | room, seat, card, reaction transitions | `.echelon/state-model.json`, `src/Aevor.Table/Lifecycles.fs` | StateModelTests; `ordo verify --integrity-only` | verified |
| limen | 0.9.1 | browser effects | `src/kernel/host.js` (BrowserKernel), `src/engine/Runtime.fs` | Playwright specs in CI `Build and test` | verified |
| limen-fsharp | 0.9.0 | typed routing, URL standard | `src/engine/Routes.fs`, `.echelon/routes.json` | RouteTests | verified |
| forma | 1.0.1 | interactive components, brand compiler | `src/kernel/index.html`, `brand/compile.sh` | accessibility and theme specs in CI | verified |
| folio | 0.4.1 | printable rules references, cards and handouts (AV-059, AV-106, AV-156) | `package.json`, `src/kernel/index.html` (print view) | installed in CI | pinned |
| echelon-theme | 1.1.0 | Echelon Design System; base for the Aevor theme | `package.json` | installed in CI; no entry point consumes it (gap below) | pinned |
| aegis | 2.0.2 | operational fault boundaries | `src/Aevor.Session/Faults.fs`, `src/Aevor.Server/Program.fs`, `src/engine/Operational.fs` | FaultTests, PrivacyTests, EngineTests | verified |
| strata | 0.1.1 | PostgreSQL schema, migration review | `db/strata.json` | CI `PostgreSQL store` applies the object files; SchemaTests; Strata CLI once (EV-AEVOR-2026-0001) | pinned |
| dokimos | 0.11.1 | revision-linked quality evidence | `.github/workflows/dokimos.yml`, `.dokimos/policy.json` | CI `Dokimos`, bound to the pull request head | verified |
| visual-engineering | 1.0.1 | UI design and review guidance | `.visual-engineering/`, AGENTS.md block | `conditor verify` | pinned |

## Optional providers (AV-164)

Optional providers resolve against the Registry's capability contracts
(`registry/systems-v2.json` `provides`) and the pinned release set, to `available`,
`unavailable` or `misconfigured`, never to an error (Echelon integration standard §1, §8).

| Capability | Contract | Registry provider | Resolution here | Fallback |
|---|---|---|---|---|
| `followup.create` (AV-162) | v1 | vigila v1 | unavailable: vigila has no release in echelon-current 1.43.0 | none needed: the host composes no follow-up port; `OperationsTests` plays draw, roll, pause and resume without it |

`CapabilityInventoryTests` resolves each entry against `.conditor/authority/resolved-release-set.json`
and covers the available, unavailable and misconfigured cases.

## Recorded gaps (AV-165)

| Gap | Owning capability | Requirement | Temporary fallback |
|---|---|---|---|
| No shared resolver for optional providers; Aevor resolves in its conformance test | echelon-registry | AV-164 | `resolve` in `CapabilityInventoryTests.fs`; replace with the shared resolver when one ships |
| Dokimos 0.11.1 ingests TRX only: Playwright browser, accessibility and theme specs are not Dokimos evidence | dokimos | AV-161 | they gate CI `Build and test`; listed as unverified in Dokimos in `docs/release/READINESS.md` |
| `dokimos init` writes no `revision:` input, so evidence named GitHub's test merge commit; added by hand and lost on `dokimos upgrade` | dokimos | AV-161 | the `revision:` line in `.github/workflows/dokimos.yml` |
| Percepta not declared in `conditor.json` (contract PR) | percepta | AV-155, AV-161 | Playwright accessibility specs |
| `echelon-theme` installed but not consumed by an entry point | echelon-design-system | AV-155 | Forma design-system tokens via the BrandCompiler |
| Strata's plan/apply gate is not run in CI | strata | AV-158 | CI applies the object files to PostgreSQL 16 |

## Not adopted

| System | Status | Reason | Revisit when |
|---|---|---|---|
| communication-engineering | blocked | Its pinned source commit is fetched by git; the sandbox git proxy refused the fetch. Not faked. | A session with read access runs `conditor init` with it declared (EQ-090) |
| percepta | deferred | Revisit condition met (Forma screens shipped); adoption changes `conditor.json`, a contract PR | That contract PR merges |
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
