# Fault boundaries (Aegis)

Decision: DF-AEVOR-2026-0006. Requirements: AV-157, AV-078, AV-063. Declared boundaries:
`aegis-boundaries.json`.

| Boundary | Code(s) | Where |
|---|---|---|
| Configuration and startup | `AEGIS.CONFIG.INVALID_CONFIGURATION` | `src/engine/Operational.fs`, `Faults.configure` |
| Persistence (event store, receipts, checkpoints) | `AEVOR.PERSISTENCE.UNAVAILABLE`, `AEVOR.PERSISTENCE.OUTCOME_UNKNOWN` | `Aevor.Session.Faults.capture` around `EventStore` calls |
| Synchronization (notifier, catch-up host) | `AEVOR.SESSION.UNEXPECTED` | `Faults.capture` |
| External providers (Fides, Vigila, Vitium when adopted) | added with the provider | provider adapter |
| Limen interop (client) | `AEGIS.LIMEN.INTEROP_FAILED` | client engine dispatch (EQ-088) |

Rules:

1. **Expected outcomes are not faults.** Illegal transitions, wrong owner, paused room, closed
   reaction window and invalid input are `Refusal`/`Rejection` values with stable
   `AEVOR.*` codes (`RejectionCode`), shown to the participant with an explanation.
2. **Redaction.** A fault keeps code, category and operation. The exception message is withheld
   (`Faults.withheld`) because it can contain private gameplay content;
   `tests/Aevor.Session.Tests/FaultTests.fs` checks a private card name does not reach the fault.
3. **Unknown commit outcome.** A timeout while committing is `OUTCOME_UNKNOWN`; the client keeps
   the submission Unknown and resolves it with the original command id (command-event-model.md).
4. **Missing optional providers** (AV-164) degrade to a recorded unavailable state; an active
   table can still draw, roll, pause and resume.
5. Programming defects keep Aegis fail-loud semantics.
6. **Where faults go** (OWNER-2026-12-01-01, DF-AEVOR-2026-0030). On PostgreSQL the Aegis sink is
   `FaultLog.sink` (`src/Aevor.Session/FaultLog.fs`), which writes `aevor.fault_log` through
   `PostgresFaultLog`. It reads only the fault's code, correlation id, time and exception type
   from the Aegis event, and the request middleware adds the route template, an opaque
   operational correlation id of the room (a keyed HMAC, never the room id) and the final status;
   an unhandled defect (which Aegis re-raises) is recorded by that middleware with its type and
   `AEVOR.SESSION.UNEXPECTED`. No message, stack trace, body, credential, card or free text reaches
   the table (`FaultLogTests`, `CorrelationTests`). Rows expire at 14 days or 10000 rows,
   whichever removes one first; a failed write is swallowed and counted; local practice mode keeps
   the no-op sink. See `docs/operations/deploy.md`.
