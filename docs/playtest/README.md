# Playtest evidence (Package D, WI-0010)

| Requirement | Where | Proof |
|---|---|---|
| AV-066 flag confusion or friction in one action, explain later, linked to exchange and rules revision | `FlagFriction`, `ExplainFlag` (contract); `src/Aevor.Table/ResearchDecisions.fs` | `tests/Aevor.Table.Tests/ResearchDecisionTests.fs`, `tests/Aevor.Research.Tests/SummaryTests.fs` |
| AV-067 GM end-of-session summary; optional player debrief | `SubmitDebrief`; `src/Aevor.Research/SessionSummary.fs` | same tests |
| AV-138 isolated practice, reset, no effect on live table or research counts | `src/Aevor.Research/Practice.fs`, `Evidence.fs` (the page-level scripted table is Package C) | `tests/Aevor.Research.Tests/PracticeTests.fs` |

Rules: a flag or debrief reaches only its author's seat and game masters; the summary is built from events the viewer's audience admits and only a game master may ask; a room whose id starts `practice-` is never counted and has no summary.

Not yet wired (other packages): an HTTP read of the summary (`Aevor.Server`, B) and its screen (C).
