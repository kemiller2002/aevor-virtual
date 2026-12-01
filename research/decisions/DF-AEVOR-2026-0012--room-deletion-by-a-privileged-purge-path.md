---
id: DF-AEVOR-2026-0012
title: The event log stays append-only for the application role; a whole room is deleted only by a privileged purge function that leaves an audit tombstone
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
tags: [persistence, privacy, deletion]
provenance:
  contributions:
    EXE-20261201T003405095Z-7ea17ab5:
      operations: [created, modified]
      at: 2026-12-01T00:34:11.584Z
      last: 2026-12-01T00:40:06.936Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-087 WI-0007 decision"
---
# DF-AEVOR-2026-0012 — The event log stays append-only for the application role; a whole room is deleted only by a privileged purge function that leaves an audit tombstone

- **Date:** 2026-12-01
- **Status:** accepted
- **Work item:** WI-0007 (EQ-087)
- **Requirements:** AV-065, AV-050, AV-158

## Context

AV-065 asks for an authorized export and deletion workflow that shows its scope before execution. DF-AEVOR-2026-0002/0007 make `aevor.room_event` append-only through a trigger, so corrections never rewrite history (AV-050). Deletion of a whole room is a different act from a correction, and must not weaken the append-only rule for normal play.

## Decision

1. **The normal path stays append-only.** The trigger still refuses every UPDATE and every DELETE, with one exception: inside `aevor.purge_room`, the transaction-local setting `aevor.purge_room` names the one room being removed. The application role is granted no DELETE on `room_event`, so setting it from an ordinary session achieves nothing.
2. **Purge is a separate, privileged path.** `aevor.purge_room(room, requested_by)` is `SECURITY DEFINER`. It runs only for a session whose login role inherits `aevor_purger` (checked with `pg_has_role(session_user, ..., 'USAGE')`; a superuser passes any such check, so the application never connects as one). It removes the room's rows in every table in one transaction. It refuses a room that forks still depend on (DF-AEVOR-2026-0011).
3. **Scope before execution.** `aevor.room_scope(room)` returns the counts the purge would remove, plus the dependent forks. The host shows it to the GM, and the purge call must carry the scope the GM confirmed. A changed scope is refused.
4. **Audit tombstone.** `aevor.room_purge` records the room id, who asked (a seat id), when, and the counts removed. It holds no gameplay content and lives outside the room, so it survives the purge.
5. **Deployment roles.** The application connects as a role without DELETE on the event tables. Purges run on a separate connection, as a login in `aevor_purger`, which needs `USAGE` on schema `aevor`. Strata manages the objects; the roles and grants are deployment configuration.
6. **Backups.** A purge does not reach backups. The scope states that backups expire on the deployment's retention schedule. There are no linked identities or research datasets yet (Fides and Package D's research store are not adopted); the scope reports them as none until they exist.

## Consequences

Deletion is possible, audited and impossible by accident from the application. Cost: a second database role, and connection configuration for the purge.

## Revisit when

Revisit when research datasets (Package D) or linked identities (Fides) exist: the purge and the scope must then cover them.
