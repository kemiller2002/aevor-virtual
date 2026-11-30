---
id: EV-AEVOR-2026-0001
title: Strata 0.1.1 compiles, plans and applies the Aevor event-store schema on PostgreSQL 16
research_area: persistence
evidence_type: primary
source_title: Local execution of strata 0.1.1 against PostgreSQL 16.15 in the EQ-084 session
source_author: anthropic/claude-code
source_uri: db/strata.json
source_date: 2026-11-30
retrieved: 2026-11-30
created_by_agent: anthropic/claude-code
confidence: high
supports: [DF-AEVOR-2026-0007]
contradicts: []
related_theories: []
tags: [strata, postgresql, AV-158]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T23:02:46.388Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation evidence and journal"
---

# Evidence Record

## Evidence summary

The Strata project in `db/` (four tables, one index, one routine, one trigger; invariants
everyTableHasAPrimaryKey, noGrantsToPublic, everyForeignKeyIsIndexed) was compiled, planned and
applied with strata 0.1.1 (installed by `conditor workstation apply` from the resolved release
set) against a local PostgreSQL 16.15 cluster.

## Exact claim supported or contradicted

The schema is valid for Strata and PostgreSQL 16, and the event log rejects UPDATE and DELETE.

## Source provenance

Commands run in this session (connection to a throwaway local database `aevor_compile`):

- `strata init --project db` wrote `db/strata.json` listing the seven object files.
- `strata compile --project db --out <tmp>`: "Compiled 5 object(s)" (exit 0).
- `strata plan --project db`: six ALLOW creates and one REQUIRES-APPROVAL for the trigger
  ("No dependency found, but the analysed scope does NOT support concluding that none exists"), exit 2.
- `strata apply --project db --confirm --approve`: "Applied 8 statement(s)" (exit 0).
- `strata plan` afterwards: "Database already matches desired state; nothing to apply" (exit 0).
- `UPDATE aevor.room_event ...` and `DELETE FROM aevor.room_event`: both failed with
  "aevor.room_event is append-only"; the row count stayed 1.

## Interpretation

Strata manages the schema as intended for AV-158; the append-only rule holds in the database.

## Limitations

Local only. CI does not yet run Strata against a PostgreSQL service (EQ-087). The compile
counted 5 objects for 7 files; the count semantics were not investigated.

## Counterevidence

None observed.

## Reproduction or verification notes

Start PostgreSQL 16, create a database, then run the commands above with `STRATA_PG` set.
