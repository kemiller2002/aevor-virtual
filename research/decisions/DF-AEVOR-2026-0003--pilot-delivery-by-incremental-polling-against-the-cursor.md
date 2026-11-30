---
id: DF-AEVOR-2026-0003
title: The pilot delivers events by incremental polling against the event cursor; push is a later, configurable optimisation over the same cursor
status: accepted
version: 1.0.0
created: 2026-11-30
updated: 2026-11-30
owners:
  - aevor-virtual
review_cycle: on-trigger
supersedes: []
superseded_by: []
related_documents:
  - docs/requirements.md
  - docs/architecture/README.md
tags: [sync, delivery, latency, pilot]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T22:59:05.794Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation architecture decision"
---

# DF-AEVOR-2026-0003 — The pilot delivers events by incremental polling against the event cursor; push is a later, configurable optimisation over the same cursor

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0001 (EQ-084)
- **Requirements:** AV-044, AV-076

## Context

AV-076 permits push or incremental polling against the same cursor and asks for the latency target to be verified in the mode chosen for the pilot. AV-044 targets 95% of public actions rendering on every foreground device within two seconds for one GM and six players. Phones lock and suspend tabs (AV-048), so any push channel still needs cursor catch-up.

## Decision

1. **Pilot mode: incremental polling** (`DeliveryMode.IncrementalPolling`). A foreground client polls `catch-up(cursor)` every 1 second (configurable per deployment, 0.5-5 s); a hidden tab backs off to 10 seconds and polls immediately on becoming visible or regaining the network.
2. The response is the viewer's projection of events after the cursor (paged); an empty response is cheap (indexed by `(room_id, sequence)`).
3. **Push stays possible without a new source of truth.** A later push channel (server-sent events from the same host) would carry only "room advanced to sequence N"; the client still fetches through catch-up. Switching is configuration, not a contract change.
4. EQ-090 measures acceptance-to-render delay in this mode under pilot load and records network conditions and worst delay (AV-044).

## Consequences

Polling is the most conservative choice: it works through proxies and suspended tabs, needs no connection state on the server and reuses the catch-up path that recovery needs anyway. Its cost is request volume (7 devices x 1 req/s per room) and up to one interval of added latency, inside the 2 s budget.

## Revisit when

Switch to push if measured p95 acceptance-to-render exceeds 2 s in the pilot or polling load limits hosting capacity (AV-082).
