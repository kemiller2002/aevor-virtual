# Playtest evidence (Package D, WI-0010)

| Requirement | Where | Proof |
|---|---|---|
| AV-066 flag confusion or friction in one action, explain later, linked to exchange and rules revision | `FlagFriction`, `ExplainFlag` (contract); `src/Aevor.Table/ResearchDecisions.fs` | `tests/Aevor.Table.Tests/ResearchDecisionTests.fs`, `tests/Aevor.Research.Tests/SummaryTests.fs` |
| AV-067 GM end-of-session summary; optional player debrief | `SubmitDebrief`; `src/Aevor.Research/SessionSummary.fs` | same tests |
| AV-138 isolated practice, reset, no effect on live table or research counts | `src/Aevor.Research/Practice.fs`, `Evidence.fs` (the page-level scripted table is Package C) | `tests/Aevor.Research.Tests/PracticeTests.fs` |

## Experiments and campaign stage (WI-0011)

| Requirement | Where | Proof |
|---|---|---|
| AV-068 consent and its scope before optional research data; play continues on decline | `RecordConsent`; `ResearchDecisions.fs`; `Consent.fs` | `ExperimentTests.fs`, `ResearchDecisionTests.fs` |
| AV-069 versioned JSON, CSV summaries, pseudonyms, data dictionary | `Export.fs`; `GET /api/rooms/{room}/research-export` (refused with 503 until the host sets `Aevor:Research:ExportSalt`, a secret of at least 16 characters; there is no default) | `ExperimentTests.fs`, `SummaryPracticeTests.fs` |
| AV-070 counts, never drawn against held but unused | `Counts.fs` | `ExperimentTests.fs` |
| AV-071 latency, action gaps and observed decisions kept apart | `Timing.fs`, `ObserveDecision`; host `Monitor.CommandTimed`; `GET /api/rooms/{room}/timing` (GM only; latency is host-wide, numbers only) | `ExperimentTests.fs`, `Aevor.Persistence.Tests/OperationsTests.fs` |
| AV-072 comparison with sample sizes and denominators | `Compare.fs` | `ExperimentTests.fs` |
| AV-073 outcome to simulation input mapping | `Simulation.fs`, `research/playtest/simulation-inputs.json` | `ExperimentTests.fs` |
| AV-140 blind playtest and assisted run | `DeclareBlindPlaytest`, `RecordAuthorAssistance`; summary `Blind` | `ExperimentTests.fs` |
| AV-141 uncertainty flag with exact text, revision, ruling | `FlagUncertainty`; summary `Uncertainties` | `ExperimentTests.fs` |
| AV-151 one-action flags linked to action and package | `FrictionKind`, `FlagLinked` | `ResearchDecisionTests.fs`, `ExperimentTests.fs` |

Research recording needs the seat's consent: without it a flag, explanation, debrief or observation is declined with a plain explanation and play is unaffected; an uncertainty still records its ruling. The latest consent counts, so a withdrawal removes that seat from the summary, timing and export. Export, counts and comparison read the host's whole stream but publish only aggregates, pseudonyms and text the seat shared. Practice rooms (`practice-` ids) are never counted, summarised, exported or compared.

Gaps recorded: the simulation and its input catalogue do not exist in any Echelon system, so `simulation-inputs.json` is a provisional placeholder (WI-0160).

Rules: a flag or debrief reaches only its author's seat and game masters; the summary is built from events the viewer's audience admits and only a game master may ask; a room whose id starts `practice-` is never counted and has no summary.

The Research section of the table (`#section-research`, game master records in `#section-research-gm`) is the client for consent, flags, uncertainty, blind mode, assistance and observed decisions (WI-0162); a practice room has none. After the session ends the same section offers a debrief (`#debrief-form`, WI-0172): one per seat, gated on consent, text kept when declined. The consent screen also carries the optional experience choice (Newcomer, Familiar, Veteran or not said) that AV-072 compares by (WI-0170). Proof: `tests/browser/server-research.spec.js`, `tests/browser/server-experience.spec.js`, `tests/browser/server-debrief.spec.js`, `tests/browser/research.spec.js`, `tests/App.Engine.Tests/ResearchTests.fs`.

The summary has an HTTP read (`GET /api/rooms/{room}/summary`) and a screen: the game master's Session summary section (`#section-summary`, WI-0171) opens it on request. A player has no such control and the host refuses her; a practice table has none. Proof: `tests/browser/server-summary.spec.js`, `tests/App.Engine.Tests/SummaryTests.fs`.

Recruitment for the pilot (adults only, 18 or older): [docs/research/recruitment.md](../research/recruitment.md).
