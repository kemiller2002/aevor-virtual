# Work Queue

| ID | Work | Status | Tags | Priority |
|---|---|---|---|---|
| ROS-INSTALL-3-26-0 | ROS-INSTALL-3-26-0 | complete |  |  |
| WI-0001 | EQ-084 Foundation: Conditor bootstrap, shared contracts, architecture, ownership, CI | complete |  | high |
| WI-0002 | EQ-085 Rules engine and rules packages: pilot (P) requirements | complete | eq-085, package-a, stage-p, implementation-package | high |
| WI-0003 | EQ-085 Rules engine and rules packages: experiments and campaign (E, C) requirements | active | eq-085, package-a, stage-ec, implementation-package | medium |
| WI-0004 | EQ-086 Table gameplay domain: rooms, dice, decks, draws, characters, encounters, reactions, handouts: pilot (P) requirements | complete | eq-086, package-a, stage-p, implementation-package | high |
| WI-0005 | EQ-086 Table gameplay domain: rooms, dice, decks, draws, characters, encounters, reactions, handouts: experiments and campaign (E, C) requirements | complete | eq-086, package-a, stage-ec, implementation-package | medium |
| WI-0006 | EQ-087 Persistence, synchronization, offline storage and access control: pilot (P) requirements | complete | eq-087, package-b, stage-p, implementation-package | high |
| WI-0007 | EQ-087 Persistence, synchronization, offline storage and access control: experiments and campaign (E, C) requirements | complete | eq-087, package-b, stage-ec, implementation-package | medium |
| WI-0008 | EQ-088 User interface, accessibility and the Aevor theme: pilot (P) requirements | complete | eq-088, package-c, stage-p, implementation-package | high |
| WI-0009 | EQ-088 User interface, accessibility and the Aevor theme: experiments and campaign (E, C) requirements | complete | eq-088, package-c, stage-ec, implementation-package | medium |
| WI-0010 | EQ-089 Playtest evidence, practice and research: pilot (P) requirements | complete | eq-089, package-d, stage-p, implementation-package | high |
| WI-0011 | EQ-089 Playtest evidence, practice and research: experiments and campaign (E, C) requirements | complete | eq-089, package-d, stage-ec, implementation-package | medium |
| WI-0012 | EQ-090 Integration, quality, operations and Echelon conformance: pilot (P) requirements | complete | eq-090, package-e, stage-p, implementation-package | high |
| WI-0013 | EQ-090 Integration, quality, operations and Echelon conformance: experiments and campaign (E, C) requirements | captured | eq-090, package-e, stage-ec, implementation-package | medium |
| WI-0014 | contract: ProjectedEvent carries its audience (needed by WI-0008 for AV-092) | complete |  | medium |
| WI-0015 | contract: session host, codec, rejection receipts and receipt issuer (needed by WI-0006) | complete |  | high |
| WI-0016 | UI: reaction windows, card offers, handouts and scene view (AV-131..133, AV-116, AV-142..144) | complete |  | medium |
| WI-0017 | UI: real session transport for the Limen client, practice table kept (AV-154, AV-126, AV-124, AV-138) | complete |  | medium |
| WI-0040 | Pin Conditor 0.10.31 in CI (download retry for transient 618 release-asset errors) | complete |  | high |
| WI-0041 | Aevor: carry a scenario's encounter references through launch (AV-137 residual) | complete |  | medium |
| WI-0042 | Aevor: changing-controller opening-deal policy and command (AV-109 residual) | complete |  | medium |
| WI-0043 | contract: room lineage (forks) and privileged room purge (needed by WI-0007) | complete |  | high |
| WI-0060 | Rules-definitions endpoint: serve the room's pinned rules package so the client stops copying the starter package (Catalogue.fs) | complete | eq-087, eq-088, integration-limit | high |
| WI-0061 | contract: CreateRoom carries the GM's display name | complete | eq-087, eq-088, contract, integration-limit | medium |
| WI-0062 | Deployment: page and /api on one origin (deploy/), no CORS | complete | eq-090, package-e, deploy, integration-limit | high |
| WI-0063 | AV-024: degrees of success as rules-package data, not free text | complete | eq-085, package-a, stage-e, integration-limit | medium |
| WI-0064 | AV-148: deck-list snapshot | complete | eq-085, eq-087, package-a, stage-e, integration-limit | medium |
| WI-0065 | AV-042: character possessions are always empty | complete | eq-086, package-a, stage-c, integration-limit | low |
| WI-0066 | AV-159: Arca authoring records for publishable package definitions | captured | eq-085, package-a, stage-e, echelon, integration-limit | medium |
| WI-0067 | contract: declare Percepta in conditor.json and wire its experience checks into CI and Dokimos | captured | eq-090, package-e, contract, echelon | medium |
| WI-0068 | Install communication-engineering through Conditor from a session with read access | captured | eq-090, package-e, echelon | low |
| WI-0069 | Run Strata's plan/apply gate in the PostgreSQL CI job | captured | eq-087, package-b, echelon | medium |
| WI-0070 | Handouts unreachable against the real host: the GM never receives HandoutPrepared | complete | eq-086, eq-088, package-a, package-c, integration-defect | high |
| WI-0071 | Offers fail against the real host: the starter preset has no GM offer rule | complete | eq-085, eq-088, package-a, package-c, integration-defect | high |
| WI-0072 | Resolve spend in a reaction fails against the real host: wrong entity and resource id | complete | eq-088, package-c, integration-defect | high |
| WI-0073 | EQ-090: Firefox and WebKit in CI and an end-to-end spec of reactions and the scene against the real host | complete | eq-090, package-e | high |
| WI-0074 | AV-044 residual: measure acceptance-to-render on real phones and networks (1 GM + 6 players) | captured | eq-090, package-e, residual | high |
| WI-0075 | AV-161 residual: browser and accessibility evidence in Dokimos; accept the first baseline | captured | eq-090, package-e, residual | medium |
| WI-0090 | contract: friction flags, flag explanations and debriefs (needed by WI-0010) | complete |  | high |
| WI-0091 | EQ-087: GM-only session summary endpoint over HTTP and practice rooms routed to in-memory stores (AV-138, AV-060; uses SessionSummary from WI-0010) | complete |  | medium |
| WI-0092 | contract: reopen an ended session (ReopenSession, SessionReopened, Ended to Paused) needed by WI-0007 for AV-081 | complete |  | medium |
| WI-0101 | CI: retry every transient download inside installers via ~/.curlrc (HTTP 618) | complete |  | medium |
| WI-0102 | CI: retry whole npm installs; npm treats HTTP 618 as final | complete |  | medium |
| WI-0103 | Theme-pack browser test: axe sampled mid-transition and images checked before loading | complete |  | medium |
| WI-0104 | Pin Conditor 0.10.32 in CI (install.sh retries transient downloads) | complete |  | medium |
| WI-0105 | CI: postgres-store prints test output when tests fail | complete |  | medium |
| WI-0110 | Named tests for AV-030, AV-031, AV-113 and closing a reaction window with a ruling (AV-132, AV-133) | complete |  | medium |
| WI-0111 | GM display name: host and domain record the name CreateRoom carries (AV-001) | complete |  | medium |
| WI-0112 | contract: optional turn order, creature capabilities and group pools (AV-037, AV-038) | complete |  | medium |
| WI-0113 | Optional initiative, turn timer and narrative prompt; compact creature reference and shared group pools (AV-037, AV-038) | complete |  | medium |
| WI-0114 | Participant statement: what is saved, who sees it, retention and deletion (AV-064) | complete |  | medium |
| WI-0130 | Readiness reflects PR 22, 32, 38 evidence (AV-109, AV-137, AV-116, AV-132, AV-142, AV-143, AV-144) | complete |  | medium |
| WI-0131 | Browser specs for AV-058, AV-086, AV-091; focus stays in place when a card is closed, played or discarded | complete |  | medium |
| WI-0132 | Scenario launch control for the GM (AV-137, WI-0070 scope) | complete |  | medium |
| WI-0133 | Close a reaction window with a GM ruling when intentions compete (AV-132) | active |  | medium |
| WI-0140 | Client: the GM's chosen display name at real tables (AV-001) | complete |  | medium |
| WI-0141 | Client: show the participant privacy statement before joining and at the table (AV-064) | complete |  | medium |
| WI-0142 | Client: turn order, advisory countdown, narrative prompt and out-of-turn refusals (AV-037) | complete |  | medium |
| WI-0143 | Client: compact creature reference with only active capabilities, groups and pooled balances (AV-038) | complete |  | medium |
| WI-0144 | Test: the Resolve spend assertions in server-table.spec.js prove the spend (AV-131, AV-132) | complete |  | medium |
| WI-0150 | Reveal its card sends the package's encounter deck | complete |  | medium |
| WI-0160 | Simulation input catalogue and consumer for outcome mapping (AV-073 gap; no Echelon system provides it yet) | captured | research | medium |
| WI-0161 | Record per-command server latency in the session host so research timing can report it (AV-071; Package B) | complete | research | medium |
| WI-0162 | Client screens for research consent, one-action flags, uncertainty flag, blind mode and observed decisions (AV-068, AV-140, AV-141, AV-151, AV-071; Package C) | complete | research | medium |
| WI-0163 | Simulation input catalogue and consumer for outcome mapping (AV-073 gap; no Echelon system provides it yet) | abandoned | research | medium |
| WI-0164 | Research export refuses until a secret salt is configured (no guessable default) | complete |  | medium |
| WI-0170 | Consent screen: optional experience choice (AV-068, AV-072) | complete |  | medium |
| WI-0171 | GM session summary screen (AV-067) | complete |  | medium |
| WI-0172 | Debrief control (AV-067) | complete |  | medium |
| WI-0180 | Game master possession and advancement controls (AV-042, AV-148) | complete |  | medium |
| WI-0181 | Split Scripted.fs under 500 lines | complete |  | medium |
| WI-0190 | Aevor r8 operations: host-governed backup retention, Aegis PostgreSQL fault sink, restricted /api/metrics | complete |  | medium |
| WI-0200 | Default new rooms to starter rules revision 2 (DF-AEVOR-2026-0014) | complete |  | medium |
| WI-0201 | Degrees of success opt-in per dice preset (DF-AEVOR-2026-0015) | complete |  | medium |
| WI-0202 | Advancement may change a character's deck (AV-148, DF-AEVOR-2026-0016) | complete |  | medium |
| WI-0203 | Possession handoff: restore carried possessions from a committed campaign handoff (owner decision 4) | complete |  | medium |
| WI-0204 | Player drop of possessions into the current scene (owner decision 5) | complete |  | medium |
| WI-0205 | Decision 6: accept final debriefs only after the session ends | complete |  | medium |
| WI-0206 | Research-ethics questions E1-E7: decisions, tests and protective fixes | complete |  | medium |
| WI-0207 | Resolve five gameplay questions: creature capability visibility, rules filter, group leaving, initiative subject, mid-encounter reveals (DF-AEVOR-2026-0020) | complete |  | medium |
| WI-0210 | Local developer entry point and mock mode for the real UI | complete |  | medium |
| WI-0211 | Strata-supported database update path and upgrade rehearsal | complete |  | medium |
| WI-0212 | Release path for the database artifact: build once, sign, promote to staging then production with Strata | complete |  | medium |
| WI-0213 | CI: make other-browsers OS dependency install robust (apt archive cache, bounded retries) | complete |  | medium |
| WI-0214 | CI: install-browser-deps.sh kills surviving apt-get and recovers dpkg lock between attempts | complete |  | medium |
| WI-0220 | Decision 3 (E4): recorded human review before exporting free text | complete |  | medium |
| WI-0221 | Decision 4 (E5): adults-only pilot, 18 or older | complete |  | medium |
| WI-0222 | Decisions 5 and 6 (E6, E1): family-scoped consent and research identity | complete |  | medium |
| WI-0223 | Decision 7 (E3): mixed-consent session metrics | complete |  | medium |
| WI-0224 | Decision 8 (E7): export custody, retention and the disable gate | complete |  | medium |
| WI-0225 | Decision 9: versioned export with fork lineage | complete |  | medium |
| WI-0226 | Item 10: creature capabilities stay GM-only until revealed; verify every read path | active |  | medium |
| WI-0227 | Item 11: players leave their own group when the pinned package permits it | active |  | medium |
| WI-0228 | Starter r1 offer rule: distinct immutable revision and manifest check (decision 12) | complete |  | medium |
| WI-0229 | Scenario compatibility declared and validated (decision 13) | complete |  | medium |
| WI-0230 | Default starter revision from version-controlled configuration (decision 14) | complete |  | medium |
| WI-0231 | Opposed comparisons and fixed difficulties (decision 15) | complete |  | medium |
| WI-0232 | Advancement choices: eligibility sources, approval, overrides (decision 16, DF-AEVOR-2026-0016 v2) | complete |  | medium |
| WI-0233 | Complete AV-042: carry injuries, resources and consequences with package policies; item quantity, recover and transfer controls (owner decision 17) | complete |  | medium |
| WI-0234 | Round 11 item 18: opaque operational correlation, 14-day fault-log expiry, metrics token rotation | active |  | medium |
| WI-0235 | Report Strata compile variability and NOT NULL classification upstream; staged-change rehearsal linked to the reports | complete |  | medium |
| WI-0240 | contract: fault-log correlation column, 14-day expiry and purge routines (decision 18, DF-AEVOR-2026-0030) | complete |  | medium |
| WI-0242 | Advancement demo package and GM override control (AV-148 browser proof, follow-up to WI-0232) | complete |  | medium |
| WI-0243 | server-summary: a completed request reported as ERR_ABORTED is not an app failure | active |  | medium |
| WI-0244 | server-summary: the GM history misses Ann's roll within 15 s | active |  | medium |
| WI-0245 | CI test step prints its output when tests fail | complete |  | medium |
| WI-0246 | Fix the intermittent false failure of the family identity test: compare parsed values, not substrings of hex codes | complete |  | medium |
| WI-0247 | Audit server and mock specs for clicks racing the client's catch-up gate | active |  | medium |
| WI-0248 | Ship aevor-starter revision 5: handoff policy (decision 17) and players may leave a group; handoff carry end to end | complete |  | medium |
| WI-0250 | End-to-end spec: a player leaves a group on starter r5; refused where the package does not permit | complete |  | medium |
