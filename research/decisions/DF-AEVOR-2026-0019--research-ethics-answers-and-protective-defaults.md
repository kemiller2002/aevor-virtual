---
id: DF-AEVOR-2026-0019
title: Research ethics: what the existing consent, retention and deletion decisions answer for seven open questions, and what stays with the owner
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
  - research/decisions/DF-AEVOR-2026-0004--authorization-and-per-seat-visibility-projection.md
  - research/decisions/DF-AEVOR-2026-0011--forked-rooms-share-parent-history-through-a-lineage-record.md
  - research/decisions/DF-AEVOR-2026-0012--room-deletion-by-a-privileged-purge-path.md
  - research/decisions/DF-AEVOR-2026-0018--final-debrief-only-after-the-session-ends.md
tags: [research, ethics, privacy, consent, export]
provenance:
  contributions:
    EXE-20261201T132116260Z-212b4df0:
      operations: [created, modified]
      at: 2026-12-01T13:24:17Z
      last: 2026-12-01T14:01:09Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "WI-0206 research ethics"
---
# DF-AEVOR-2026-0019 — Research ethics: what the existing consent, retention and deletion decisions answer for seven open questions, and what stays with the owner

- **Date:** 2026-12-01
- **Status:** accepted
- **Work item:** WI-0206
- **Requirements:** AV-060, AV-061, AV-064, AV-065, AV-066, AV-067, AV-068, AV-069, AV-070, AV-071, AV-072, AV-136, AV-149, AV-150

## Context

The WI-0011 research session (PR #60, 2026-12-01) reported seven research-ethics questions to the coordinator. The owner was shown them (echelon-organization-administration, `work-queue/reports/2026-11-29-completion-sprint-startup.md`, line 148). The owner's rule for this record: **do not infer permission to collect, retain or disclose more data.** Where an existing decision answers a question, implement and test that answer. Where a material policy choice stays open, give a recommendation and the consequence that needs the owner's judgment, and implement only the most protective behaviour the existing decisions already require.

Decisions applied: the participant statement (AV-064, `docs/privacy/participant-statement.md`, served at `/api/privacy`), DF-AEVOR-2026-0004 (audience on every event, one projection; exports drop the issuer of `BreakRequested`), DF-AEVOR-2026-0011 (a fork stores its own events and reads its parent's prefix, relabelled to the fork), DF-AEVOR-2026-0012 (deletion is a room purge; no research dataset exists apart from the event log), AV-068 (consent per seat and scope, the latest counts, a decline never blocks play), AV-069 (pseudonymous export), AV-136 (requester identity of a private break stays out of research exports).

## How data flows today (the trace every answer uses)

| Step | Who provides | Who can see it | Permitted purpose | On refusal or withdrawal |
|---|---|---|---|---|
| Play events (rolls, hands, cards, rulings, scene) | every seat, through play | per event audience (DF-0004): table, game masters, or one seat | play | not optional; leaves with the room (purge) |
| Consent (`ConsentRecorded`) | the participant, per seat and scope: flags, debrief, timing, export, plus optional experience | that seat and the game masters | to decide what research may use | none recorded means nothing is shared; the latest record counts |
| Flags, explanations, debrief text | the participant | author and game masters | evidence on rules and flow | a seat without the scope is declined with a plain explanation; play continues; withdrawal removes it from summary, timing, export and comparison, not from the stored log |
| Observed decisions, blind and assistance notes, uncertainty flags | a game master | game masters | playtest evidence (AV-071, AV-140, AV-141) | same, per the game master's own consent |
| Summary, timing | derived on request from the stream | game masters | review of the session | only consenting seats contribute |
| Research export, comparison | derived on request from the stream | the exporting game master, then whoever holds the file | analysis under pseudonyms (AV-069, AV-072) | only seats that share in export appear; free text only with its own scope |
| Replay, history | the same events, projected | per audience (DF-0004) | resuming and reviewing play | consent does not change a replay; the audience rules do |
| Fork (AV-149) | a game master, from a checkpoint | the fork's own seats | an experimental branch | the fork reads the parent's history up to its boundary; consents inside the fork count in the fork only |
| Deletion | a game master | n/a | removing a room (DF-0012) | the whole room, events included; a fork's parent only after its copies; backups expire on the deployment's schedule |

## Answers

### E1. "Should participant pseudonyms link across rooms for long-term study? That raises re-identification risk."

**Resolution: no linkage. This is already how the code works, and nothing in the existing decisions permits more.** A pseudonym is `P-` plus eight hex characters of SHA-256 over the export salt, the room id and the seat id. The room id is part of the input, so one person in two rooms carries two unrelated codes even under one salt, and a fork (whose inherited history is relabelled to the fork's room id, DF-0011) is a different room again. The host holds no identity that could link seats (Fides is not adopted; DF-0012 records there are no linked identities). The participant statement promises codes "never display names", not linkage.

**Owner judgment (open):** whether any long-term study is intended. Recommendation: do not link in the pilot. If a longitudinal design is later wanted, it needs its own consent scope ("link my sessions"), a code the participant chooses and holds (not derived from a seat or a device), a stated retention period, and a re-identification review, because small groups with distinctive play make linked records easy to re-identify. Consequence of the recommendation: no per-person trends across sessions, only per-session comparison (AV-072). Related finding: the export does not yet name a fork's lineage (DF-0011 point 3 intends it). Because a fork's prefix is exported under the fork's own codes, an analyst cannot tell the same person across parent and fork, and the shared prefix is exported twice. Naming lineage needs a schema change and must itself use room pseudonyms; left to the owner.

Tests: `pseudonyms differ between two rooms for the same seat under one salt`, `a fork relabels the shared history, so it exports under its own pseudonyms` (EthicsTests).

### E2. "Is it acceptable that aggregate counts are computed from all events, including private hands, when only aggregates and consented text leave the server?"

**Resolution: acceptable under the existing decisions, with one fix.** The statement already says export, counts and comparison read the host's whole stream and publish only aggregates, pseudonyms and text the seat shared. Verified: a count is a number; no card id, definition, deck order or hand content is carried (the export event rows carry the event's kind name, never its payload, except consented text and the consent scopes). Per-seat counts are published only for seats that share in export. The fix is E3: a total over everyone's hands could disclose a seat that declined.

**Owner judgment (open):** none for the principle. Recommendation: keep counts server-side from the whole stream only while the export's cell sizes stay meaningful; for groups of two or three, a per-seat count adds little to a session total and the pilot should state that small cells are shown.

Tests: `the export carries only aggregates and consented text, never private card content` (EthicsTests).

### E3. "Should a session count in statistics at all if any seat declined consent?"

**Resolution:** a seat that declines (or never answers) contributes **nothing seat-attributed**: its export rows, its flags and text, its timing, and now also its draws, plays, reaction opportunities and the held or never-drawn status of cards from its personal deck or that passed through its hand. The session still enters comparison when at least one seat shares in export (the existing rule, `Compare.record`), and its table-wide public facts (rulings, corrections, Resolve spent, injuries, exchanges) are counted, since they happen openly at the table (audience `Table`) and say nothing of any seat's consent. Previously the session aggregates summed every seat, so a total minus the shared per-seat rows revealed the decliner's activity. `Counts.buildFor` now takes the seats that share.

**Owner judgment (open):** (a) whether a session with any decliner should be excluded from statistics whole. Recommendation: no, because that punishes the group for one person's choice and biases samples toward consent-everyone tables; the seat-level exclusion discloses nothing about the decliner. Consequence: smaller samples are never created by a single decliner. (b) Group size (AV-072 compares by it) counts every player seat, so a reader can infer that some seat in a session did not share. Recommendation: accept; it is a roster fact, not a content fact, and AV-072 requires it. The more protective alternative is to compare by "sharing seats" instead, at the cost of a different denominator.

Tests: `a declining seat's draws, plays and held cards stay out of the session aggregates`, `a session enters comparison on one sharing seat without the decliner's counts` (EthicsTests).

### E4. "Consented free text (debriefs, flag explanations) may contain names or health details. There is no redaction or review step before export. Do you want one?"

**Resolution: not decided by the existing decisions, so not implemented; flagged for the owner.** The statement says an export "includes your own words only if you agreed to share that kind of text". No decision creates a review step, and a review step would be new retained state (a review event) and a new disclosure path (a reviewer reading text). Nothing here redacts: auto-redaction by guessing would silently alter participants' words and would miss what it did not guess.

**Answer to the owner's question, plainly: yes. If a consenting participant writes another player's private card (or a name, or a health detail) into a debrief or flag explanation, that text reaches the export verbatim.** Nothing in the host can stop a person writing it, and nothing in the export will hold it back or alter it. The test `free text that names a declining seat's private card DOES reach the export verbatim if a person writes it; the export adds nothing else` asserts exactly that residual risk, so it cannot be forgotten.

What the code does guarantee, and now tests with a mixed-consent fixture (one seat shares everything; another declines; the sharing seat's debrief and flag explanation name a card from the decliner's private hand): the export **adds nothing** to the author's words. It carries the text verbatim under the author's code only; the decliner's code, rows, counts, card ids and card definitions are absent; the decliner's own flags and text stay out; and the text reaches no other seat (audience: author and game masters). The export dictionary now says in its definition of `detail` that free text is the participant's own unreviewed words and may contain names or personal details.

**Owner judgment (open), with a recommendation:** hold free text out of the export until a game master or researcher marks each item reviewed, recorded as an auditable event (a new `RoomEvent` case, a contract change), with the author told at write time to leave out names and what other players hold. Consequence: slower exports and a reviewer who reads participants' words (so the reviewer is a recipient and must be named in the consent text); never redact automatically. Until decided, treat every export as containing unreviewed personal text, store it as in E7, and do not paste it into tickets or chat.

Tests: `free text that names a declining seat's private card DOES reach the export verbatim if a person writes it; the export adds nothing else` (EthicsTests).

### E5. "Consent is per seat, and a seat id is reused across a session. Do minors or guest seats need separate guardian or age handling?"

**Resolution: owner judgment; nothing is implemented.** Neither the participant statement nor the requirements say anything about age, minors, guardians or guest status; the host collects no age and must not start (collecting it would be new data). Consent is per seat, and a seat id belongs to one seat for the life of the room, so a guest or observer who takes a seat consents for that seat on the same terms as everyone.

**Recommendation:** run the pilot adults-only (the age of majority where the participants live), say so in the consent text, and enforce it where the host cannot: recruitment and the invitation the game master sends. Where a participant might be a minor, do not offer the research scopes at all until the owner has decided on guardian consent, which differs by jurisdiction and needs advice. Consequence: the pilot recruits fewer participants and the host cannot verify the claim; it only records choices.

Test: `the consent record and the export hold no age, birth date or guardian field` (EthicsTests), so a future change that begins collecting one fails a test and must come back to the owner.

### E6. "Withdrawal currently hides data from reports and exports. The events stay in the append-only store, so deletion still goes through room deletion (privacy statement point)."

**Resolution: confirmed and kept.** Withdrawal (the latest consent) removes the seat from the summary (flags, explanations, debriefs), timing (action gaps and observed decisions), the export (rows and events), and comparison (the session leaves it when no seat shares; notes disappear). Deletion stays the room purge (DF-0012): events are append-only for the application role, so a participant cannot remove one part of a room, and the game master deletes the room or removes the seat. Re-agreeing shows the same stored data again, because the choice is the latest one.

Replays and history are different from reports: they show a seat's own flags and debrief to that seat and the game masters whatever the consent says (DF-0004 audiences), and to no other seat before or after withdrawal. Withdrawing therefore does not hide a debrief from the room's game masters. The statement now says so plainly. Forks: a fork reads the parent's history up to its boundary, so a debrief or consent made before the boundary is part of the fork; a consent change made inside a fork counts in the fork's reports, and the fork's stream carries the parent's earlier choices. **Gap (open owner judgment):** consent is per room, so a withdrawal made in the parent after the boundary does not reach a fork's inherited copy, and a withdrawal in a fork does not reach the parent. Recommendation: apply the most restrictive latest choice across a room and every room that shares its history (an "effective consent" computed on the host for summary, timing and export), as the statement's promise ("the latest choice counts for every report and export") reads. Consequence: a read of one room also reads its family's consent events; the participant's one withdrawal then holds everywhere. Until then the statement says consent is per room and a copy starts with the choices at the copy point.

Tests: `withdrawal hides a seat from summary, timing, export and comparison`, `withdrawal leaves replays to the audience rules, and no other seat ever sees a debrief`, `a withdrawal made inside a fork hides the inherited text in the fork's reports` (EthicsTests); `the statement says what withdrawal and deletion do` (PrivacyStatementTests).

### E7. "The research export must go only to private storage, never public repos. Nothing here enforces that outside the host."

**Resolution: the host enforces what code can, and the rest is an operational control.** Enforced and tested: only a game master of the room may export (403 for players and observers); the export is refused with 503 `AEVOR.RESEARCH.EXPORT_UNCONFIGURED` until the host sets `Aevor:Research:ExportSalt`, a secret of at least 16 characters with no default (the start-up check refuses a host with export on and no usable salt); a practice room has none; the export response is sent with `Cache-Control: no-store`. Destination cannot be enforced in code once a game master holds the file.

**Operational control (recommended, documented in `docs/operations/research-export-handling.md`):** exports are taken only by a named game master over the host's own HTTPS, saved only to access-controlled private storage with a stated retention period, never committed to any repository (public or private), never pasted into chat or tickets, and deleted when the study ends; the salt lives only in the host's secret store; the file is treated as containing unreviewed personal text (E4). **Owner judgment (open):** who may hold exports, the storage location and the retention period; an optional repository guard (a CI check for export files and `P-xxxxxxxx` codes) is cheap but is a policy choice.

Tests: `only a game master exports research data` and `research export is refused until the host sets a secret salt` (SummaryPracticeTests, existing); `research reads are not cacheable` (SummaryPracticeTests).

## Cross-references

- **Decision 6 (DF-AEVOR-2026-0018):** a debrief only enters the record after the session ends and only with `ShareDebrief`; ending never implies consent. So E4's free text cannot exist for a seat that never agreed, and E6's withdrawal applies to a debrief the same as to any other shared text.
- **AV-136, found on the way:** the export and the timing report named the seat that requested a private break (the export row carried the issuer's code; timing action gaps were anchored on it), against DF-0004 point 5. Both now treat `BreakRequested` as a table event with no seat. Test: `the export and the timing report do not name who requested a break`. Reported separately: `Projection.project` still returns the envelope issuer for a visible `BreakRequested`.
- **Possessions (another session):** a possession or controller change is a table-visible fact. Any research count over it must go through the same seat-attribution rule as E3, and it must not enter the export's per-seat rows unless the seat shares.
- **Experimental branches (forks):** E1 (different codes in a fork), E6 (consent is per room; the cross-room gap) and the missing lineage naming above.

## Consequences

Seven questions have a recorded answer; three behaviours changed (session aggregates exclude non-sharing seats, requester identity leaves exports and timing, research reads are not cacheable) and the statement is clearer about withdrawal. Open for the owner: longitudinal linkage (E1), the small-cell and small-group stance (E2), whole-session exclusion and group-size disclosure (E3), the free-text review step (E4), age and guardian policy (E5), family-wide consent (E6), export holder, storage and retention (E7).

## Revisit when

Revisit when a pilot design needs linkage across sessions, when any participant under the age of majority is considered, when a research dataset beyond the event log exists (DF-0012 point 6), or when the owner decides the review step.
