---
id: DF-AEVOR-2026-0030
title: Fault logs correlate rooms by an opaque keyed id, expire at 14 days or 10000 rows, and the metrics token rotates by restart
status: accepted
version: 1.0.0
created: 2026-12-01
updated: 2026-12-01
owners:
  - aevor-virtual
review_cycle: on-trigger
supersedes: []
superseded_by: []
related_documents:
  - docs/requirements.md
  - docs/operations/deploy.md
  - docs/architecture/fault-boundaries.md
  - research/decisions/DF-AEVOR-2026-0012--room-deletion-by-a-privileged-purge-path.md
  - research/decisions/DF-AEVOR-2026-0022--schema-updates-go-through-strata-and-one-path-applies-them.md
tags: [operations, privacy, fault-log, metrics, retention]
provenance:
  contributions:
    EXE-20261201T183445864Z-63829077:
      operations: [created]
      at: 2026-12-01T18:34:56.983Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "Round 11 item 18 decision record"
---
# DF-AEVOR-2026-0030 — Fault logs correlate rooms by an opaque keyed id, expire at 14 days or 10000 rows, and the metrics token rotates by restart

- **Date:** 2026-12-01
- **Status:** accepted
- **Work item:** WI-0234 (builds on WI-0190, PR #76)
- **Requirements:** AV-061, AV-063, AV-065, AV-078
- **Owner decision:** round 11, item 18 (2026-12-01), quoted in the Context

## Context

Owner decision 18: keep room-level correlation available for diagnosis; prefer an opaque, non-joinable operational correlation id, and reuse the room id only if it already meets that definition and cannot grant access; keep it in restricted operational logs and out of research exports and metric labels. Retain the 10,000-row cap and add a 14-day maximum age, whichever removes a row first. Redact credentials, card contents and free text. One read-only metrics token, rotated by restarting with a new secret, is sufficient for the pilot; test that the old token fails after rotation. Record the cap, expiry and rotation procedure in the runbook.

The fault log (WI-0190) stored the raw room id. The room id is the primary key of every room table, appears in URLs and in the tombstone, and is what research code and exports key rooms by. It grants no access by itself (a seat credential is needed), but it is joinable to all room data, so it does not meet "non-joinable".

## Decision

1. **The correlation id is an HMAC, not the room id.** `room_correlation` = the first 16 bytes, in hex, of HMAC-SHA256 under a host-only key (`Aevor:Operations:CorrelationKey`, 32+ characters, never in the database or any output) over `aevor.operational-correlation.room:<room id>`. Options weighed:
   - *Raw room id* (status quo): joinable, rejected.
   - *Random per-room id kept in a mapping table or on the room row*: needs a lookup per fault, a change to the shared room table, and a purge that must reach the mapping; the mapping is itself a join.
   - *Keyed HMAC* (chosen): no extra table or lookup; opaque and not reversible without the key; stable, so the rows of one room correlate; an operator holding the key recomputes the id from a room id (`deploy/room-correlation.sh`); rotating the key deliberately breaks old correlation.
   With no key configured no room correlation is recorded (`NULL`): it is off by default, like the metrics token. A key shorter than 32 characters stops the host (the message names the key, never the value).
2. **Exclusion.** The id is written only to `aevor.fault_log`, which the application role can insert into but not read. Exports, metrics (names are fixed words and codes), seat responses and logs never carry it; tests assert this.
3. **Purge.** A purge removes a room's fault-log rows: the host computes the id and the purger calls `aevor.purge_fault_log` in the same statement as `aevor.purge_room`, so both or neither. The purge scope counts them (`fault_log`).
4. **`room_id` is retired.** The column stays (Strata never drops a column, DF-AEVOR-2026-0022) and is never written; a data step clears old values.
5. **Retention.** `aevor.fault_log_expire()` removes rows older than 14 days and rows beyond the newest 10000 that are still within 14 days, whichever removes a row first. It runs after every insert (trigger) and hourly (host), and an operator can run it. It is declared in Strata's schema.
6. **Redaction (already enforced, now tested).** The table has no column for a message, trace, body, credential, card or free text. Stored text is a type name matched against an identifier pattern, a code matched against a code pattern, a route template, and ids matched against id patterns; `CHECK` constraints bound every column. A room "id" that does not look like one is not hashed.
7. **Metrics token rotation.** One token, set by `Aevor:Operations:MetricsToken`. Rotate by restarting the host with a new secret: the old token then gets 401 and the new one 200 (tested). No second token or overlap window; during the restart `/api/metrics` is unavailable.

## Consequences

- Operators correlate a room's faults only with the key. Without it, rows of one room still share an id but cannot be tied to a room.
- Rotating the correlation key severs correlation with earlier rows (they age out within 14 days).
- Expiry between faults depends on the host being up (the hourly call); the runbook's read query also filters by age.

## Open owner judgments

- Whether to drop `fault_log.room_id` with an explicit `--allow-drops` step (the scripts never pass it).
- Whether a second metrics token (overlap during rotation) is wanted after the pilot.

## Revisit when

A real host exists and its logging, backup and access arrangements are known.
