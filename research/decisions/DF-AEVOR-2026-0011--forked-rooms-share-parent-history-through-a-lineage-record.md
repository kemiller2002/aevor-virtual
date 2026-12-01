---
id: DF-AEVOR-2026-0011
title: A forked room records its parent and boundary in aevor.room_lineage and stores only its own events; its state is the parent history up to the boundary plus its own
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
  - docs/architecture/command-event-model.md
  - docs/architecture/authorization-and-visibility.md
tags: [persistence, experiments, forks]
provenance:
  contributions:
    EXE-20261201T003405095Z-7ea17ab5:
      operations: [created]
      at: 2026-12-01T00:34:11.220Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-087 WI-0007 decision"
---
# DF-AEVOR-2026-0011 — A forked room records its parent and boundary in aevor.room_lineage and stores only its own events; its state is the parent history up to the boundary plus its own

- **Date:** 2026-12-01
- **Status:** accepted
- **Work item:** WI-0007 (EQ-087)
- **Requirements:** AV-007, AV-081, AV-149, AV-150

## Context

AV-149 forks a saved checkpoint into an independently playable room that preserves hands, piles, the history boundary and unresolved choices, and records the parent, checkpoint, rules revision and experimental change. AV-150 isolates branch actions, grants and invitations, and counts shared history once. Event and command ids are globally unique, so copying the parent's events into a fork would need new ids and rewritten references.

## Decision

1. A fork is a new room plus one `aevor.room_lineage` row: `parent_room_id`, `parent_sequence` (the boundary), the rules revision it plays under, the experimental `change`, who created it and when. No `RoomEvent` or wire change.
2. The fork stores only its own events. Its `room.last_sequence` starts at `parent_sequence`, so its sequences continue the parent's without a gap. Its authoritative state is `fold(parent events <= boundary) + fold(own events)`. The session reads it through a store decorator that prepends the parent's events, recursively for a fork of a fork. A checkpoint at the boundary is written too, but it is a cache only, as in DF-AEVOR-2026-0002.
3. Shared history is stored once and counted once. An export names the lineage, so analysis can tell independent groups apart from repeated attempts at one situation (AV-150).
4. Access is the fork's own (AV-150). The forking GM receives a fresh credential for the same GM seat and a fresh invitation. Players return through GM-authorized recovery. No credential, invite or recovery code is copied.
5. A changed rules revision must exist in the server's catalogue, and the parent's state must fold under it (the existing migration check, AV-149). Otherwise the fork is refused.
6. A room whose history a fork still shares cannot be purged until its forks are purged (DF-AEVOR-2026-0012).

## Consequences

A fork costs one row plus a checkpoint, and replay needs no id rewriting. Cost: reading a fork also reads its parent's prefix, and the parent's history cannot be purged while forks depend on it.

## Revisit when

Revisit if forks of forks get deep enough for the prefix read to matter. Fix that with boundary checkpoints, not by copying events.
