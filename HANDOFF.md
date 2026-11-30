# Aevor Virtual handoff

## Objective

Deliver Aevor Virtual's first playable milestone (`docs/acceptance/FIRST-PLAYABLE.md`) from
the requirements in `docs/requirements.md`.

## Current state (EQ-084 foundation, WI-0001)

- Conditor 0.10.30 bootstrap against echelon-current 1.43.0; pins and deferrals in
  `docs/architecture/capability-inventory.md`.
- Shared contracts, pure rules engine and table domain, session pipeline with per-seat
  projection, Strata schema, Ordo state model, requirement catalogue and traceability.
- Decisions DF-AEVOR-2026-0001..0009; architecture in `docs/architecture/`.
- Pilot package items ready: WI-0002, WI-0004, WI-0006, WI-0008, WI-0010, WI-0012.

## Next actions

Each package starts from its ready work item and `docs/OWNERSHIP.md`. Change shared contracts
only through a contract PR. Known gaps are listed in
`research/journals/JR-AEVOR-2026-0001--eq-084-foundation-bootstrap.md`.

## Validation

```bash
dotnet build App.slnx -c Release && dotnet test App.slnx -c Release --no-build
./praxis registry check && ./praxis validate
conditor verify --manifest conditor.json
```
