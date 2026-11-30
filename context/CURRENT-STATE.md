# Aevor Virtual current state

## Repository status

Foundation established by EQ-084 (WI-0001): Conditor 0.10.30 bootstrap against
echelon-current 1.43.0, shared F# contracts, pure rules engine and table domain
skeletons, session host pipeline with per-seat projection, Strata schema, Ordo
state model, requirement catalogue with traceability tests, architecture
decisions DF-AEVOR-2026-0001..0009, ownership map and first-playable plan.

## Observed facts

- `dotnet test App.slnx` passes locally (SDK 10.0.115) with the foundation suites.
- Strata 0.1.1 compiled, planned and applied `db/` on PostgreSQL 16 (EV-AEVOR-2026-0001).
- Communication Engineering could not be installed in the bootstrap session (git fetch refused).

## Active work

Pilot package items are ready for parallel specialists (docs/OWNERSHIP.md):
WI-0002 (EQ-085), WI-0004 (EQ-086), WI-0006 (EQ-087), WI-0008 (EQ-088),
WI-0010 (EQ-089), WI-0012 (EQ-090). Experiments and campaign items are captured.

## Largest decision-relevant unknown

Whether incremental polling meets the 2-second render target with one GM and six
players on real phones (AV-044, DF-AEVOR-2026-0003).

<!-- conditor:ordo-baseline:start -->
# Current State — Conditor Baseline

This is the initial greenfield baseline. It records what Conditor can prove before application implementation begins.

## Established facts

- The declared Echelon capabilities were planned and installed through their supported lifecycle contracts.
- Accepted requirement artifacts were materialized from immutable sources declared by `conditor.json`.
- Canonical execution contract: `none declared`.
- The generated `src/engine/Domain.fs` state is a scaffold placeholder, not a claim that the application domain has been modeled.

## Accepted requirement artifacts

- none declared

## Unknowns

- Application domain concepts have not yet been derived.
- Important legal state and illegal states have not yet been identified.
- Legal transitions, invariants, guards, capabilities, and effect obligations have not yet been established.
- Semantic feature boundaries and ownership are not yet known.

## Obligations before implementation expands

1. Read the canonical execution contract and its normative references.
2. Identify the smallest domain concepts and legal state required by the first meaningful vertical behavior.
3. Establish legal transitions, invariants, guards, capabilities, and explicit effects required by that behavior.
4. Update `SDE-MAP.md` and create feature manifests only when real semantic ownership is known.
5. Preserve unknowns explicitly rather than converting missing knowledge into assumptions.

## Next action

Execute the initial Praxis mission using the accepted governing inputs and establish the first evidence-backed Ordo semantic slice.
<!-- conditor:ordo-baseline:end -->
