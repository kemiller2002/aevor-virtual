---
id: DF-AEVOR-2026-0013
title: A campaign is a room and its forks; ownership is the GameMaster role, archive is the ended state, and resumption reopens it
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
  - docs/architecture/authorization-and-visibility.md
tags: [campaign, access, archive]
provenance:
  contributions:
    EXE-20261130T235533328Z-e9321a36:
      operations: [created]
      at: 2026-12-01T01:41:22.080Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
---
# DF-AEVOR-2026-0013 — A campaign is a room and its forks; ownership is the GameMaster role, archive is the ended state, and resumption reopens it

- **Date:** 2026-12-01
- **Status:** accepted
- **Work item:** WI-0007 (EQ-087)
- **Requirements:** AV-007, AV-081, AV-149

## Context

AV-081 asks for campaign ownership transfer, session archive, authorized search, export and resumption, preserving historical character values. The model has rooms, seats with roles, and forks (DF-AEVOR-2026-0011); it has no separate campaign entity.

## Decision

1. **No new entity.** A campaign is a room and the rooms forked from it. Its owner is the seat holding `GameMaster`; a co-GM runs the table but cannot change roles or remove a game master.
2. **Transfer** is `POST /rooms/{room}/ownership`: grant `GameMaster` to the new owner, optionally grant `CoGameMaster` to the old one, then revoke the old `GameMaster`. Each step is an ordinary event, so it is recorded, and the new owner exists before the old one steps down (the last-GM guard holds throughout).
3. **Archive** is `EndSession`; the room stays readable, searchable and exportable. **Resumption** is `ReopenSession` (contract PR: `Ended -> Paused`, GM only), then `ResumeSession`. No earlier event is touched, so original character values stay in the log. A fork under a later rules revision records its migration as its own events.
4. **Search and export** run over the requesting seat's projection (`Reads.snapshot`), so they cannot reach beyond what the seat may read (AV-060). The GM's table list (`/api/resumable`) lists ended tables with their state and accepts a name query.
5. **Observers** act only as watchers: they may leave, request a break, keep private notes, flag friction and debrief.

## Consequences

Nothing new is stored beyond one union case. Cost: a campaign has no identity apart from its rooms, so a cross-room campaign view has to follow lineage; search is a substring match over the visible event bodies, not an index.

## Revisit when

A campaign needs its own members, settings or listing across unrelated rooms, or search volume needs an index.
