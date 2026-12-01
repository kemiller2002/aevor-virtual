---
id: DF-AEVOR-2026-0018
title: A final debrief is accepted only once the session has ended; a premature one is refused with a typed code and leaves nothing behind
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
  - docs/privacy/participant-statement.md
  - docs/playtest/README.md
tags: [research, debrief, consent, lifecycle]
provenance:
  contributions:
    EXE-20261201T132112290Z-be72e1aa:
      operations: [created]
      at: 2026-12-01T13:24:16Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "WI-0205 decision 6"
---
# DF-AEVOR-2026-0018 — A final debrief is accepted only once the session has ended; a premature one is refused with a typed code and leaves nothing behind

- **Date:** 2026-12-01
- **Status:** accepted
- **Work item:** WI-0205
- **Requirements:** AV-019, AV-067, AV-068, AV-157

## Context

`SubmitDebrief` (AV-067) is consent-gated (the `ShareDebrief` scope, AV-068) and one per seat. The host accepted it in any room state, while the client showed the control only after the session ended (merged #65). The owner question of 2026-12-01 was: should the host refuse `SubmitDebrief` before the session ends.

## Decision (owner, 2026-12-01, verbatim)

> Accept final debrief submissions only after the session ends.
> Enforce this in the server command handler and expose the same rule in the client.
> Active and paused sessions may accept in-play flags and private drafts.
> Final submission requires a committed ended state.
> A premature submission returns a typed refusal, preserves the draft, and creates no final report or research export.
> Retrying an accepted submission returns its existing result.
> Ending a session never implies research consent.
> Test active, paused, and ended sessions, including a race between End Session and Submit Debrief. Use committed server order to determine the result.

Resolved as follows.

1. **The rule lives in the decider.** `ResearchDecisions.debrief` refuses unless the folded, committed room state is `Ended`. The check runs inside the pipeline's decide-then-append step, so the order of commits in the room's log decides every race: `End` committed first and the debrief is accepted; the debrief first and it is refused. If another command commits between a debrief's decision and its append (for example `ReopenSession` after `EndSession`), the append conflicts, the pipeline decides again against the new committed state and refuses. No client-side state is trusted.
2. **Typed refusals** (new `RejectionCode` cases, a contract change):
   - `AEVOR.RESEARCH.SESSION_NOT_ENDED`: the session is `Open`, `Active` or `Paused` (a reopened session is `Paused` again, so it also refuses). Explanation: "The debrief opens when the session has ended."
   - `AEVOR.RESEARCH.DEBRIEF_ALREADY_SUBMITTED`: the seat already has a recorded debrief and sent another with a new command id. Explanation: "Your debrief is already recorded; there is one for each seat." The first submission stands untouched; nothing is rewritten.
3. **Order of checks:** the seat is at the table; its debrief is not already recorded; the session has ended; the seat agreed to share a debrief (`ShareDebrief`); the text is valid. The already-recorded check precedes the others so a reopened session still tells the truth about the first submission.
4. **Premature means nothing is stored.** A refused command records only a rejection receipt (DF-AEVOR-2026-0002); no `DebriefSubmitted` event exists, so no summary line, no export event and no comparison note can contain it.
5. **Retry.** Resending the same command id returns the original outcome through the pipeline's receipt (AV-019): an accepted submission returns its acknowledgement and appends nothing; a refused one returns the same refusal. A new attempt after the session ended therefore uses a new command id, which the client already generates for every send.
6. **Ending never implies consent.** `EndSession` records no consent. A seat without `ShareDebrief` in an ended session is declined exactly as before, with the existing plain explanation that gameplay is not affected.
7. **Active and paused sessions keep their in-play research.** Friction flags, explanations and uncertainty flags are unchanged: consent-gated, accepted in any room state (a confusing pause is exactly what a participant may flag).
8. **Private drafts stay on the device.** The client already keeps the typed debrief when a send is declined or refused; that is the private draft. No server-side draft store is added. AV-067 asks only that a debrief be permitted; AV-068 forbids collecting optional research data before consent; a server-held draft of free text would be exactly that, collected before consent and before the session is final. The draft is held in memory for the page's lifetime; durable local drafts would be a separate, owner-approved decision.
9. **Client.** The control stays hidden until the committed room state is `Ended`. If a stale page still sends, its pre-check and the host's refusal use the same words, so the text the person reads matches the typed code. A test compares the two strings.

## Consequences

The research record of a session is final before any final debrief enters it, and a debrief can never be the artefact of a session that was still being played. Cost: two new rejection codes, and a participant who finishes writing before the GM ends the session must wait (their text is kept).

## Revisit when

Revisit if a pilot finding shows participants need to leave a debrief when the GM never ends a session, for example a durable local draft or a participant-requested close.
