---
id: DF-AEVOR-2026-0005
title: Offline storage holds only a seat's authorized snapshot and cursor in IndexedDB through Limen; shared actions require reconnection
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
tags: [offline, limen, indexeddb, privacy]
provenance:
  contributions:
    EXE-20261130T223809703Z-a29859a7:
      operations: [created]
      at: 2026-11-30T22:59:06.485Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-084 foundation architecture decision"
---

# DF-AEVOR-2026-0005 — Offline storage holds only a seat's authorized snapshot and cursor in IndexedDB through Limen; shared actions require reconnection

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0001 (EQ-084)
- **Requirements:** AV-124, AV-125, AV-126, AV-127, AV-128, AV-129

## Context

The pilot must reopen without a network and survive storage eviction, without caching hidden server state on a player device.

## Decision

1. The Limen client engine owns decisions; the Limen kernel performs IndexedDB effects (Limen store pack, `EchelonFoundry.Limen.Store` when EQ-087/EQ-088 adopt it). The engine never touches the browser directly.
2. Storage is opt-in, keyed by (device, room, seat), and holds one versioned record: `Snapshot<View>` (the viewer's projection) plus its cursor, written together in one transaction.
3. Never cached: other seats' hands, future deck order, GM-only material the seat cannot see, credentials in plain text.
4. Offline, the client shows the cached view labelled offline with the last sync time and lets the participant draft. Draws, reveals, spends and other shared actions are submitted only after reconnection, reauthorization and catch-up (`ClientSync.canSubmitSharedAction`).
5. Shared-device mode disables private storage; sign-out and revocation delete it; corrupt, full or incompatible storage is reported and the server is authoritative.

## Consequences

The durable server save is the source of truth; the device copy is a convenience. Cost: no offline commits.

## Revisit when

Revisit only with an explicit requirement for offline commits.
