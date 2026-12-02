---
id: DF-AEVOR-2026-0019
title: Research ethics: what the existing consent, retention and deletion decisions answer for seven open questions, and what stays with the owner
status: accepted
version: 2.0.0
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
    EXE-20261201T182422157Z-b50d3357:
      operations: [modified]
      at: 2026-12-01T18:28:07Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "WI-0220..WI-0225 owner decisions 3-9 recorded"
    EXE-20261201T185320078Z-f1e7b520:
      operations: [modified]
      at: 2026-12-01T20:52:11Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "item 3: a host without a reviewer starts; structured-only exports"
    EXE-20261201T183036112Z-ebbc9271:
      operations: [modified]
      at: 2026-12-01T22:04:26Z
      last: 2026-12-01T22:13:50Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "item 5 queued-export model stated as built; items 5-9 evidence"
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

## Owner decisions of 2026-12-01 (items 3 to 9) — version 2.0.0

The owner answered the open judgments above in a message to the coordinator session on 2026-12-01 (owner decisions, round 11). They are recorded here under their original item numbers. Where an item says "E-number" it settles the matching question above; the recommendation in that section is replaced by the decision below, and an owner judgment listed as open is now closed. **Enforced** means code or CI refuses or fails; **recorded policy** means a person must follow it and the repository cannot check it. Test names are those the feature PRs add; the status table in each feature PR's description says which are merged.

### Item 3 (E4) — recorded human review before exporting free text

> Default research exports to structured data. The consent text must name the designated reviewer and explain what they may read and why. Review only text its author consented to share for that purpose. If the text reveals another player's hidden card, private action or identifying detail, omit the passage or ask the author for a revised version. Never automatically redact and release text. Bind approval to the exact reviewed version, reviewer, time and export scope. An edit invalidates approval. Test: a consenting author who names a decliner's private card.

Decision and design. The default export carries structured data only, with no free text at all. A passage (an explanation of a flag, a debrief, the subject of an observed decision) reaches an export only when the designated reviewer has recorded `Approved` for its exact version and scope, and the author's consent for that kind of text still stands. The contract adds `TextRef` (which passage), `TextReview` (passage, version, reviewer, scope, outcome, time), `ReviewOutcome` (`Approved`, `Omitted`, `RevisionRequested`), the command `ReviewText` (host only, never a seat) and `ReviseText` (the author), and the events `TextReviewed` and `TextRevised`. A version is the lowercase SHA-256 of the passage text; a revision is a new version, so an earlier approval stops applying; a review of a version that is no longer current is refused with `AEVOR.RESEARCH.TEXT_VERSION_STALE`. The reviewer reads only passages whose author's effective consent covers the passage and only through the host's review endpoint; the reviewer is a configured identifier (`Aevor:Research:Reviewer`), not a seat, and the participant statement names them. Nothing is redacted automatically: the reviewer omits a passage or asks the author for a revision.

- **Enforced (feature PR for WI-0220):** an unreviewed, omitted, revision-requested or stale passage is absent from the export; an approval binds version, reviewer, scope and time; an edit removes the passage again; a review is refused for an old version; a seat cannot issue `ReviewText`; the statement names the reviewer, or says no reviewer is designated. A host with no reviewer still starts (a deployment that does no research sets none): its exports are structured data only, the review endpoints answer 503 `AEVOR.RESEARCH.REVIEWER_UNCONFIGURED`, and no free text is exported even if an approval was recorded earlier. A reviewer set without a usable token (or a token without a name) refuses to start, so a half-set designation is not silently ignored. Required test: `a consenting author who names a decliner's private card: unreviewed and omitted text is absent, a revision is exported only once approved, and an edit removes it again`.
- **Recorded policy:** what the reviewer should look for (another player's hidden card, a private action, an identifying detail) and that they omit or ask for a revision rather than edit; the reviewer's choice of person.

### Item 4 (E5) — adults-only pilot

> State "18 or older" in recruitment and consent materials. The recruiter communicates and enforces eligibility before issuing a pilot invitation. Collect no birth date, age, ID image or age field. Record the recruitment procedure without creating individual age records. Research consent remains a separate choice.

Decision and design. Both the participant statement and the recruitment procedure (`docs/research/recruitment.md`) say "18 or older". Eligibility is a recruiter's act before an invitation is issued; the host verifies nothing and records nothing about age. The procedure is recorded as a procedure, not as a list of people.

- **Enforced (feature PR for WI-0221):** the statement and the recruitment document both contain "18 or older", and a test fails if any contract type, event, command, export field or dictionary entry carries an age, birth date, ID image or guardian field (extends `the consent record and the export hold no age, birth date or guardian field`).
- **Recorded policy:** the recruiter checks eligibility before the invitation; the research consent is asked separately and never required to play.

### Item 5 (E6) — withdrawal across a room family

> Apply withdrawal across the source room and every descendant fork, including existing siblings and future forks. Resolve consent separately for each purpose. A later withdrawal overrides stale grants everywhere in the family. Conflicting or indeterminate records use the more restrictive choice. A new opt-in must be explicit and prospective. Recheck effective consent at export time, including for queued exports and old checkpoints. Use a family-scoped participant identifier. Test: withdrawal from a child after a sibling has already queued an export.

Decision and design. A *family* is the root room and every descendant reached through lineage (DF-AEVOR-2026-0011), found at the moment of use, so a fork made later is covered. The family's consent events are gathered from every member, de-duplicated by event id (an inherited event keeps its id), and ordered by the time the host recorded them. For each participant and each purpose (flags, debrief, timing, export) the effective choice is the latest record; records with the same time that disagree, or an unreadable record, resolve to the more restrictive choice (no consent). A later grant after a withdrawal is an opt-in: it covers events recorded after it, never the earlier ones. Effective consent is computed when a report or export is produced, never stored, so an export recorded for later production and an export built from an old checkpoint both use the consent that stands when they are produced. The participant identity used to apply this is the **family-scoped participant id**: a salted hash of the family root, and the seat id the fork inherited (a seat id is the same in every room that shares the history).

Today's export is synchronous: a game master requests it and the host builds it in that request, so nothing waits in a queue and consent is read at production by construction. The pure model of a queued export is an `ExportRequest` that carries no consent, and `Export.produce`, which reads the family's consent when it runs; the test withdraws between the request and the production. A request that waits on the host (a stored request produced at the custodian's call) is not built; it would need no new consent rule, only storage.

- **Enforced (WI-0222, PR for family consent):** the effective-consent rules above, evaluated across the family on every summary, timing and export read (the research comparison record and the card counts included, per event); the family-scoped identity is the seat id inherited by a fork. Tests (`FamilyTests`, `FamilyResearchTests`): `a withdrawal in a child after a sibling's export was requested excludes that participant when the export is produced (item 5)`, `the latest withdrawal in any family member wins, a conflict is the more restrictive, an opt-in is prospective (item 5)`, `a fork made after a withdrawal inherits it, and an inherited consent event counts once (item 5)`, `a withdrawal recorded in a fork removes the participant from the parent's export, and each export names its lineage with opaque codes (items 5, 9)`. **Design limit, accepted by the owner's review:** the identity is the inherited seat only. A person who takes a new seat in a fork is a new participant, and the host has no path yet for a person to act as an inherited seat in a fork, so a withdrawal made in a child reaches the parent for seats the child inherited. Card counts, the comparison record, text eligibility and the export rows all use the family's consent per event.
- **Recorded policy:** the participant statement says the choice applies to the whole family of rooms.

### Item 6 (E1) — no longitudinal study

> Conduct no longitudinal player study in the pilot. Independent rooms receive independent research identifiers. The family-scoped identifier in item 5 exists to enforce consent and deduplicate related observations. Keep it out of general-purpose research exports unless a documented analysis requires it. Campaign identity needed for gameplay remains separate from research identity.

Decision and design. No identifier links independent rooms: two rooms that share no history share no code under one salt (already so, kept and tested). The family-scoped id is internal to consent enforcement and de-duplication and is not a field of the general export; the export's lineage fields (item 9) are room-family and event identifiers, not participant identifiers. A documented analysis that needs the family id must be added to this record and the dictionary first. Campaign identity (DF-AEVOR-2026-0017) is a gameplay record; it is not read by research code.

- **Enforced (WI-0222):** `the family-scoped participant identity is the inherited seat and never appears in an export (item 6)` (FamilyTests), with the existing `two rooms' exports share no participant code for the same seat (E1)`.
- **Recorded policy:** no longitudinal analysis in the pilot.

### Item 7 (E3) — mixed-consent sessions

> Retain eligible observations from mixed-consent sessions. Report actual table size and contributing participant count, and disclose during consent that these counts can reveal that someone declined. Never identify the decliner in the export. For each metric, define its unit and denominator. If a measure depends on a decliner's private action and cannot be computed from eligible inputs, omit that observation and record missing coverage. Do not treat missing observations as zero. Test: a three-player table with two contributors.

Decision and design. The export and the summary carry `table_size` (seats that played) and `contributing_participants` (seats whose observations are included). The consent text says these two numbers can reveal that someone declined. Each metric in the data dictionary gains a unit and a denominator. A metric that depends on a decliner's private action (a draw from their deck, a card in their hand, an unplayed card they held) is computed from eligible inputs only; the observations it cannot use are omitted and counted as `missing_coverage` for that metric, and the metric's value is null where nothing eligible remains, never zero.

- **Enforced (WI-0223):** `a three-player table with two contributors reports table size 3 and 2 contributors, the coverage, and never zero for what it could not see (item 7)` and `when nothing could be observed a card metric is missing, not zero (item 7)` (FamilyTests); every metric has a unit and a denominator in the dictionary.
- **Recorded policy:** the disclosure in the consent text; analysts treat the two counts as sensitive.

### Item 8 (E7) — bounded pilot export policy

> Custody: Kevin Miller is the initial export custodian. Any additional holder must be individually designated, have a stated purpose, and be disclosed in the consent materials before receiving access. Storage: Keep identifiable or pseudonymous exports in a designated encrypted, access-controlled project location. Exclude participant data from GitHub, issue attachments, email and ordinary CI artifacts. Retention and records: Use 90 days from export creation as the pilot working-copy retention limit. Record export ID, custodian, authorized holders, creation date, expiry, storage location and deletion confirmation. Track derived copies under the original expiry. Withdrawal: Identify affected controlled copies, delete or regenerate them, and record the outcome. Document backup expiry and the practical limits of recalling previously distributed results. Notes: The 90-day period is a project policy decision, not a legal requirement. If the actual storage destination or backup lifecycle is unknown, implement the controls and keep real participant export disabled until the custodian records those details. Synthetic-fixture testing can proceed.

Decision and design. The host keeps an **export register** (`docs/research/export-register.md`): one entry per export with its id, custodian (Kevin Miller; no other detail is recorded), authorised holders each with a purpose, creation time, expiry (creation plus 90 days), storage location, deletion confirmation and derived copies (each expiring with the original). Real participant export is **disabled** with `503 AEVOR.RESEARCH.EXPORT_DESTINATION_UNRECORDED` until the host is given the custodian's recorded storage destination and backup lifecycle (`Aevor:Research:ExportDestination`, `Aevor:Research:BackupLifecycle`). A withdrawal looks up the register for entries that included the participant and marks each one `withdrawal-pending` until the custodian records `deleted` or `regenerated`. A CI guard fails the build if a file shaped like a research export is committed. All fixtures are synthetic.

- **Enforced (WI-0224):** the 503 gate; the register's fields, the 90-day expiry and derived-copy expiry; withdrawal marking affected entries; the repository guard. Tests: `real export is refused with a clear code until the custodian records the destination, the backup lifecycle and the register (item 8)`, `an export is registered with its custodian and an expiry 90 days after creation, and the register is the custodian's only (item 8)`, `a withdrawal marks the exports that hold the participant and the outcome is recorded (item 8)` (CustodyTests); RegisterTests; `no tracked file in the repository is shaped like participant data (item 8)` (ExportGuardTests).
- **Recorded policy (cannot be checked by code):** the encrypted, access-controlled location; that no participant data goes to GitHub, issue attachments, email or ordinary CI artifacts; deletion by the custodian within 90 days; disclosure of any additional holder in the consent materials before access. **Limits, stated plainly:** a backup of the storage location is deleted on that location's own schedule, which the custodian records; a result already shared (a table in a report, a screenshot) cannot be recalled by this system. The 90 days is a project decision, not a legal requirement.
- **Still open (blocker):** the actual storage destination and backup lifecycle are not known to the repository. Until the custodian records them the real export stays disabled; synthetic fixtures run with test values.

### Item 9 — versioned export with fork lineage

> Version the export. Include opaque research identifiers for the family, source branch, parent branch, fork boundary and stable event origin, as needed for deduplication. Preserve provenance across nested forks. Identical outcomes produced independently after a fork count separately. An inherited event counts once in pooled analysis. Keep operational room IDs, credentials and private payloads outside the lineage fields. Mark legacy exports with unknown lineage explicitly. Test: a parent, two siblings and a grandchild.

Decision and design. Export `schemaVersion` becomes 2. Each export carries a `lineage` object: `family` (hash of salt and the family root), `branch` (this room), `parent` (its parent room, or null for a root), `boundary` (the sequence the fork shares, or null) and, per exported event, `origin` (an opaque hash of the salt, the family and the event's id, which an inherited event keeps in every descendant) and `inherited` (true when the event lies at or before the boundary). Pooled analysis counts one record per `origin`; an independent post-fork event has its own `origin`, so identical outcomes after a fork count separately. A nested fork's `parent` is its immediate parent and the family is the same root, so provenance survives any depth. No room id, seat id, credential or private payload appears in these fields. A version 1 export, or an export of a room whose lineage cannot be read, is marked `lineage: "unknown"`.

- **Enforced (WI-0225):** `a parent, two siblings and a grandchild: one family, opaque branch codes, inherited events counted once, independent events separately (item 9)` and `an export whose lineage cannot be read, and a version 1 export, say unknown lineage explicitly (item 9)` (FamilyTests).
- **Recorded policy:** analysts de-duplicate by `origin` in pooled analysis.

## Status at the contract PR

This contract PR adds only the types, commands and events (`TextRef`, `ReviewOutcome`, `ReviewScope`, `TextReview`, `ReviseText`, `ReviewText`, `TextRevised`, `TextReviewed`, the rejection code `textVersionStale`) and this record. The table refuses `ReviseText` and `ReviewText` until the item 3 feature PR. Items 4 to 9 need no further contract change: the family and lineage are derived from existing events and the lineage store, and the export register is host data, not a room event.
