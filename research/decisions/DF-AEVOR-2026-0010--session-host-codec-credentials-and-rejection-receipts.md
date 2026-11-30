---
id: DF-AEVOR-2026-0010
title: The session host is a minimal ASP.NET Core application; payloads use one FSharp.SystemTextJson codec; seats hold hashed bearer credentials; refusals are recorded as receipts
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
  - docs/architecture/command-event-model.md
  - docs/architecture/authorization-and-visibility.md
tags: [sync, persistence, security, codec, host]
provenance:
  contributions:
    EXE-20261130T232810202Z-81e2d6df:
      operations: [created]
      at: 2026-11-30T23:28:14.489Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "EQ-087 session host decision"
---
# DF-AEVOR-2026-0010 — The session host is a minimal ASP.NET Core application; payloads use one FSharp.SystemTextJson codec; seats hold hashed bearer credentials; refusals are recorded as receipts

- **Date:** 2026-11-30
- **Status:** accepted
- **Work item:** WI-0006 (EQ-087)
- **Requirements:** AV-002, AV-003, AV-004, AV-005, AV-019, AV-046, AV-060, AV-063, AV-080, AV-115, AV-158

## Context

DF-AEVOR-2026-0002 and 0007 left three choices to EQ-087: the JSON codec for stored payloads and
the wire, the HTTP host, and how seat credentials and invitations are held. The foundation
`EventStore` port also recorded only acceptances, so a refused command had no stable outcome and
anyone who learned a command id (every viewer sees `CausedBy`) could ask for its outcome.

## Decision

1. **Codec.** One `Aevor.Session.Codec` (FSharp.SystemTextJson 1.4.36): unions are adjacently
   tagged `{"kind": ..., "fields": {...}}` with named fields, field-less cases are bare strings and
   single-case ids are bare values. The same options encode stored `payload`/`audience`/`outcome`
   columns and the HTTP wire. A changed meaning is a new case plus an upcaster keyed by
   `schema_version` (AV-080); decoding never rewrites rows. The client engine uses the same options;
   a contract PR may move them into `Aevor.Contracts` when EQ-088 wires the client.
2. **Host.** `src/Aevor.Server` is an ASP.NET Core minimal-API application (shared framework, no
   further package): it composes the pipeline, the store and credentials and holds no gameplay logic.
   Tests drive it over real Kestrel on a loopback port, so no test-host package is added.
3. **Credentials.** A seat credential is a 256-bit random bearer token sent only in the
   `Authorization` header, never in a URL; the server stores its SHA-256 hash with the seat and
   credential generation (Package B tables after the baseline). A room invite is a separate secret,
   also hashed; it admits a *new* seat with a server-chosen id, so it can never reclaim an existing
   seat (AV-003). GM-authorized recovery issues a single-use recovery code for the next generation,
   which a replacement device redeems for a new credential; older generations are rejected
   (AV-005). Removal revokes the seat's credentials and every read path re-checks the seat
   (AV-004). Tokens, invite and recovery secrets never appear in events, logs or diagnostics (AV-063).
4. **Rejection receipts.** `EventStore.RecordRejection` records the refusal of an authenticated
   command against an existing room in `command_receipt` (sequences NULL), so a retry or an outcome
   query returns the same refusal (AV-019, AV-046, AV-115). `command_receipt.issuer_seat` and
   `EventStore.ReceiptOf` let the host disclose an outcome only to the seat that issued it (AV-060).
5. **Ordering.** Commands for one room are serialized in-process by a per-room gate in front of the
   optimistic sequence check, so concurrent commands in a single host do not exhaust conflict
   retries; the sequence check still orders commands across processes.
6. **Store tests.** The store contract runs against the in-memory store always and against
   PostgreSQL 16 when `AEVOR_TEST_DATABASE` is set; a dedicated CI job sets it with a PostgreSQL
   service container and requires the PostgreSQL cases to run.

## Consequences

The wire and the stored payload share one tested codec. Hashed bearer tokens keep a database leak
from yielding usable credentials. Cost: a lost join response cannot return the credential again
(only its hash exists); the participant asks the GM for recovery.

## Revisit when

Revisit the codec if replay of an older release's fixture (AV-080) needs more than upcasters, and
the credential scheme when Fides sign-in is adopted (AV-160).
