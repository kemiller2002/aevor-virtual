---
id: JR-AEVOR-2026-0001
title: EQ-084 foundation bootstrap — findings, assumptions and difficulties
research_area: engineering-foundation
author_agent: anthropic/claude-code
created: 2026-11-30
related_mission:
related_package:
evidence_ids: [EV-AEVOR-2026-0001]
hypothesis_ids: []
theory_ids: []
tags: [conditor, praxis, bootstrap, EQ-084]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T23:02:46.818Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation evidence and journal"
---

# Research Journal Entry

## Objective

Bootstrap Aevor Virtual with Echelon tooling the way Chrona and Summa were bootstrapped, and
lay contracts, architecture and ownership so four packages can start in parallel (EQ-084, WI-0001).

## Starting state

`README.md` and `docs/requirements.md` only.

## Actions taken

1. Resolved echelon-current 1.43.0 for linux-x64 with `echelon-registry/tools/resolve-profile.fsx`
   at echelon-registry@328bfbf; the output is byte-identical to Chrona's and Summa's committed
   authority (sha256 4851c24d...).
2. Installed Conditor 0.10.30 (release installer, checksum verified) and the host tools through
   `conditor workstation plan/apply` (digest sha256:ef1f224e...).
3. `conditor init` with the `fsharp-limen-web` scaffold; later added Visual Engineering.
4. Built contracts, pure rules and table libraries, the session pipeline, Strata schema, Ordo
   state model, requirement catalogue and traceability tests.

## Observations (verified)

- `conditor verify` passes for every declared component (run locally).
- `./praxis validate` and `./praxis verify --strict` pass.
- The scaffold's `Aegis 2.0.2` reference fails restore with NU1605 on SDK 10.0.115 unless
  FSharp.Core 10.1.400 is pinned centrally (as Chrona does). Verified by building before and after.
- The scaffold's `src/kernel/print.html` references Folio paths even when Folio is not declared,
  and the browser smoke fails in CI (check run on the first push). Removed with Folio deferred.
- Conditor 0.10.30's generated `.claude/settings.json` lacks the "Claude defaults v1" `model` and
  read denies that `docs/claude-code-defaults.md` says it contains (verified by reading the file).
- Praxis 3.26.0's requirement catalogue compiler refuses `state-transition` and
  `validation-rule` entries whose only checks are `mapped`/`outcome` with "a validation check
  needs a value rule", although its source at HEAD would accept them. Verified by compiling.
- `conditor workstation apply` registration failed for every tool ("an environment target needs
  an explicit logical id") but the tools were installed and the command reported ready.

## Difficulties

- Communication Engineering could not be installed: Conditor fetches its pinned commit with git
  and the session's git proxy refused (`could not read Username`). Recorded as blocked in the
  capability inventory; not faked.
- Merging the Claude v1 defaults into `.claude/settings.json` by hand was refused by the session's
  permission classifier; the file stays as Conditor wrote it.

## Assumptions (not verified)

- GitHub's `setup-dotnet` with `global.json` 10.0.100 `latestFeature` resolves an SDK that
  restores FSharp.Core 10.1.400 (Chrona relies on the same).
- One-second polling fits the AV-044 budget (DF-AEVOR-2026-0003; to be measured by EQ-090).
