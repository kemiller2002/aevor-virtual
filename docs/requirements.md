# Aevor Virtual requirements

Draft for design and playtest review. P targets the first remote playtest, E targets repeatable experiments, and C covers longer-lived campaigns and publication. These are proposed release priorities. Package-specific examples describe capabilities available to authors. Each session uses only the mechanics enabled in its package.

## Room and seats

| ID | Stage | Requirement |
|---|---|---|
| AV-001 | P | A GM can create a private room, choose a ruleset, name the session, and copy a join link from a phone. |
| AV-002 | P | An invited guest can choose a display name and take a seat without a developer account or installation. Duplicate names must remain distinguishable. |
| AV-003 | P | Each seat has an independent credential. A shared invite admits a new participant but cannot reclaim another player's seat. |
| AV-004 | P | The GM can admit late arrivals, close admission, revoke an invite, and remove participants. Removal also ends live updates for that seat. |
| AV-005 | P | A returning participant can resume the same seat and hand. The GM can authorize recovery on a replacement device and invalidate the previous credential. |
| AV-006 | P | Support pause, resume and end. All devices show the room state and which actions are currently available. |
| AV-007 | E | Support observer, co-GM and temporary character control through explicit grants. Record transfers and prevent a room from losing its last GM accidentally. |

## Rules and content

| ID | Stage | Requirement |
|---|---|---|
| AV-008 | P | Pin each room to an immutable rules package, including deck lists, card text, dice presets, and resource definitions. Show its version during play. |
| AV-009 | P | Supply a ready-to-play preset. Starting a standard session requires no rules editing. |
| AV-010 | P | Let an author change labels, numeric ranges, starting values, dice presets, card composition and effect text as data. Two rooms can use different definitions concurrently. |
| AV-011 | P | Each mechanic can be handled manually. Record the ruling and its mechanical changes even when software cannot calculate the outcome. |
| AV-012 | P | Validate packages before activation. Report the field and problem for missing references, invalid ranges, duplicate identifiers, incompatible versions and unsupported operations. |
| AV-013 | E | Authors can clone a package, preview a sample exchange, compare changes, and publish a new immutable revision. |
| AV-014 | E | House rules declare their base version and overrides. A conflict requires explicit resolution before use. Preserve the resulting effective package for replay. |
| AV-015 | E | Permit an explicit mid-session rules transition at a recorded boundary. Preview hand and resource migrations and apply all changes together or retain the original state. |
| AV-016 | E | Define calculated mechanics using bounded, typed operations. A genuinely new operation can extend the F# rules engine while older packages retain their original behavior. |
| AV-017 | C | Track attribution and publication permission for imported text and art. Allow replacement art and text-only cards without changing card identity. |

## Dice and adjudication

| ID | Stage | Requirement |
|---|---|---|
| AV-018 | P | Players and GMs can roll a preset or a bounded custom pool with modifiers. Preview the expression and audience before submission. |
| AV-019 | P | The server samples virtual rolls once, stores individual faces and modifiers, and returns the same result when the original request is retried. |
| AV-020 | P | Show raw faces, total and any interpreted outcome separately. A manual physical roll is identified as player-entered. |
| AV-021 | P | Support table-visible and GM-only rolls. Revealing a hidden result publishes the original result to the chosen audience. |
| AV-022 | P | Link rerolls, corrections, card reactions and Resolve spending to the original action. Preserve both the original and final outcome. |
| AV-023 | E | Package-defined operations can support mixed dice, keep/drop, thresholds, success counts, opposed checks, ties, and capped exploding dice. |
| AV-024 | E | Outcomes can include degrees of success, costs, injuries or unresolved choices. A GM can settle an unresolved choice with a recorded ruling. |

## Decks and hands

| ID | Stage | Requirement |
|---|---|---|
| AV-025 | P | Maintain a shared encounter deck and private player decks assembled from universal and character-specific cards. Distinguish each physical copy from its definition. |
| AV-026 | P | Support shuffle, deal, draw, inspect own hand, play, discard and reveal. Keep the deck order server-side and persist it across restarts. |
| AV-027 | P | Each card copy occupies exactly one zone at a time. Validate ownership and the source zone before moving it. |
| AV-028 | P | Each player sees their hand and the public cards in play. The package defines whether hand counts, discard faces and draw notifications are public. |
| AV-029 | P | The GM can reveal the encounter card for an exchange. Keep its default effect visible until it expires or is replaced. Narrative inspiration is optional. |
| AV-030 | P | Package settings define hand limits, starting draws, empty-deck behavior and reshuffle policy. Explain an unavailable draw or play in the interface. |
| AV-031 | P | Allow a card to affect an unresolved action or a completed roll when the package permits. Record when it was played and what changed. |
| AV-032 | E | Support shared hands, named piles, face-down play, retrieval, temporary removal and transfers when enabled. A transfer changes ownership and visibility together. |
| AV-033 | E | Separate an automatic effect from optional player choices. Record acceptance, refusal or GM resolution so reconnecting cannot apply the effect twice. |

## Characters and encounters

| ID | Stage | Requirement |
|---|---|---|
| AV-034 | P | Provide a compact character view with editable package-defined traits, skills, abilities, conditions, injuries and Resolve. Players can operate their own sheet. |
| AV-035 | P | Show legal resource spends and the remaining balance before confirmation. Apply a spend and its effect together, including a GM-authorized exception. |
| AV-036 | P | A GM can start an encounter, advance exchanges, display the current card, record objectives and end the encounter with a free-text or structured outcome. |
| AV-037 | P | Participants can act in conversational order. Individual initiative, turn timers and mandatory narrative prompts are optional. |
| AV-038 | P | Display one compact creature reference with only its active capabilities. Support groups sharing one resource pool or condition. |
| AV-039 | P | Determine card and Resolve eligibility from the entity's capabilities and current conditions, including for nonplayer entities. |
| AV-040 | E | Support condition-based recovery, lasting injury, temporary modifiers, surrender, escape, negotiation and objective completion. |
| AV-041 | E | The GM can record a proposed fictional detail, accept it, amend it or decline it. Attribute the decision and make the ruling visible to affected participants. |
| AV-042 | C | Carry selected characters, injuries, possessions and outstanding consequences into the next session. Preview campaign changes before saving. |

## Synchronization and recovery

| ID | Stage | Requirement |
|---|---|---|
| AV-043 | P | Assign every accepted room action a persistent sequence and command identifier. Display accepted public events in the same order on all clients. |
| AV-044 | P | Under the proposed pilot load of one GM and six players, at least 95% of public actions should render on every connected foreground device within two seconds of server acceptance. Record network conditions and worst delay. |
| AV-045 | P | Issue acknowledgments only after durable commit. Notify clients after commit and allow catch-up from a cursor when a notification is missed. |
| AV-046 | P | Distinguish pending, confirmed, rejected and disconnected states. A participant can check the outcome of an interrupted submission. |
| AV-047 | P | Reject stale conflicting updates with the current state and a useful explanation. Distinct valid actions on different objects can both succeed. |
| AV-048 | P | Reconnect after phone lock, tab suspension or network change. Restore authorized state and missed events before enabling new actions. |
| AV-049 | P | Restore the current session after a server restart, including hands, deck order, balances, unresolved decisions and pinned rules. |
| AV-050 | P | GM corrections append a linked event. For a revealed secret, explain that participants may already have seen it. A correction cannot undo that disclosure. |
| AV-051 | E | Produce audience-specific replay and checkpoints. Replaying uses stored outcomes and effective definitions, including after a later rules release. |

## Interface and accessibility

| ID | Stage | Requirement |
|---|---|---|
| AV-052 | P | Put roll, draw, hand, play, Resolve and the latest table event within reach on a phone in portrait orientation. Preserve focus when another player acts. |
| AV-053 | P | All play and GM controls must work by keyboard and touch. Provide button alternatives for dragging cards or revealing hover content. |
| AV-054 | P | Expose card names, faces, effects, dice results, owners and selected state as accessible text. Color, animation and card artwork each have a text equivalent. |
| AV-055 | P | Support enlarged text, reflow at 320 CSS pixels, visible focus, reduced motion and high contrast. Avoid flashing effects and forced animation waits. |
| AV-056 | P | Announce relevant events to screen readers without interrupting hand inspection. Support muted announcements and an accessible history for catching up. |
| AV-057 | P | Show a meaningful loading state and actionable failure information. Preserve a drafted choice when unrelated updates arrive. |
| AV-058 | P | The GM can run an exchange from one view. Players can inspect rules text without losing their place or asking the GM to read their hand. |
| AV-059 | E | Test physical-table usability alongside digital play. Export readable rules references and printable cards for the pinned package. |

## Access and data handling

| ID | Stage | Requirement |
|---|---|---|
| AV-060 | P | Authorize every command and read against room, role, ownership and action visibility on the server. Apply the same checks to snapshots, reconnects and history. |
| AV-061 | P | Send each client only data it may see. Keep private faces, secret rolls and future encounters out of unrelated payloads, notifications and diagnostics. |
| AV-062 | P | Bound input lengths, room joins, roll sizes and package complexity. Render participant text as plain text. Provide clear recoverable errors. |
| AV-063 | P | Use encrypted transport and protected credentials. Prevent credentials and invitation secrets from appearing in operational logs. |
| AV-064 | P | Tell participants what is saved for gameplay, who can see it, how long it is retained and how deletion works. Keep research participation optional. |
| AV-065 | E | Provide an authorized export and deletion workflow covering sessions, linked identities, research datasets and backup expiry. Show the applicable scope before execution. |

## Playtest evidence

| ID | Stage | Requirement |
|---|---|---|
| AV-066 | P | Let a participant flag confusion or friction in one action and optionally explain later. Link the flag to the exchange and rules revision. |
| AV-067 | P | Give the GM an end-of-session summary covering exchanges, outcomes, flags and rulings. Permit an optional player debrief. |
| AV-068 | E | Record consent and its scope before collecting optional research data. Gameplay continues for participants who decline. |
| AV-069 | E | Export versioned JSON event data and CSV summaries using pseudonymous participant identifiers. Include a data dictionary, units, definitions and missing-value conventions. |
| AV-070 | E | Count cards drawn, opportunities to play, cards played, Resolve available and spent, injuries, rulings and corrections. Distinguish never drawn from held but unused. |
| AV-071 | E | Separate server latency, time between actions, and observed decision time. Mark pauses and missing observations. Avoid interpreting time between clicks as decision time. |
| AV-072 | E | Compare sessions by scenario, package, experience and group size. Show sample sizes and denominators and retain qualitative notes alongside counts. |
| AV-073 | E | Map selected observed outcomes to simulation inputs and definitions. Mark unmatched or manually decided cases so they can be reviewed separately. |

## Lifecycle, architecture and operations

| ID | Stage | Requirement |
|---|---|---|
| AV-074 | P | Build an F# component monolith with a Limen WASM client, Forma controls, a server-authoritative session engine and durable append-only gameplay events. |
| AV-075 | P | Keep session transport, permissions and persistence independent of Aevor rule calculations. The same rules tests must run without a browser or network. |
| AV-076 | P | Permit push delivery or incremental polling against the same event cursor. Verify the latency target using the delivery mode chosen for the pilot. |
| AV-077 | P | Cover rules with unit tests and room behavior with multi-client integration tests. Include deterministic test randomness without exposing live deck order. |
| AV-078 | P | Monitor room availability, rejected commands, delivery lag and reconnect failures using operational data that omits private gameplay content. |
| AV-079 | P | Provide repeatable deployment, schema migration, backup and restore. Verify restoration by resuming a saved encounter. |
| AV-080 | E | Version event and export schemas. Test replay of a previous release's fixture after each migration and clearly report an incompatible client. |
| AV-081 | C | Support campaign ownership transfer, session archive, authorized search, export and resumption. Preserve original historical character values. |
| AV-082 | C | Permit concurrent independent campaigns and measure practical hosting capacity with realistic session traffic before establishing service limits. |

## Visual identity and table styling

| ID | Stage | Requirement |
|---|---|---|
| AV-083 | P | Give Aevor Virtual its own wordmark and compact emblem. Use the wordmark on the landing and join pages and the emblem in the table header. Both must remain recognizable in one color. |
| AV-084 | P | Use Balanced Charcoal and Bronze as the default palette. Assign separate semantic colors to text, surfaces, borders, accents, focus and status. Bronze accents must meet the contrast target for their actual use. |
| AV-085 | P | Draw the period identity from 1920s print design, using restrained geometric rules, display lettering and illustrated card frames. Keep patterns and textures outside text and control surfaces. |
| AV-086 | P | Reserve display type for the wordmark and short headings. Use a readable body face for card effects, choices and history. Dice numerals must distinguish 1, 7, 6 and 9 at the smallest supported size. |
| AV-087 | P | Give the landing page a clear route to create or join a room. Render a branded, readable loading state before WASM initialization and retain the room name and recovery action if loading fails. |
| AV-088 | P | Establish a stable visual order on the player screen. Keep the current encounter, the player's hand and primary actions easy to locate as the history grows. Incoming events must preserve the inspected card and scroll position. |
| AV-089 | P | On the GM screen, group exchange controls with the active encounter and place seat administration and session-ending controls in visually distinct groups. At narrow widths the same grouping and reading order must survive reflow. |
| AV-090 | P | Use a consistent card anatomy with a name, type, actionable effect, timing and any applicable cost. Give optional flavor text lower visual emphasis. Long effects must be fully readable in the inspection view. |
| AV-091 | P | Distinguish encounter cards, personal cards, selected cards and cards in play with text and shape or border treatments. Face-down card backs must look identical within any pile whose contents are secret. |
| AV-092 | P | Show the audience beside roll and reveal controls and beside private results. Public, personal and GM-only states must remain distinguishable in grayscale. |
| AV-093 | P | Make the final dice outcome prominent, with individual faces, modifiers and any correction adjacent or available by a labeled disclosure. A reroll must leave the original result visually identifiable. |
| AV-094 | P | Render Resolve, injuries and conditions with names and values or descriptions. Show the direction and amount of a resource change in text so a player can understand it after a highlight fades. |
| AV-095 | P | Define default, pressed, selected, keyboard-focus, disabled, pending and error appearances for interactive components. Explain disabled game actions where a player can discover the reason using touch or keyboard. |
| AV-096 | P | Give persistent disconnection and unresolved actions a persistent visible status. Routine successful rolls belong in history and must not cover another player's controls with a notification. |
| AV-097 | P | Provide dark, light and high-contrast presentations. Respect system preferences on first use, allow a personal override and remember it across reconnects. One participant's preference must affect only that participant. |
| AV-098 | P | Use minimum contrast ratios of 4.5 to 1 for ordinary text and 3 to 1 for large text, meaningful icons, control boundaries needed for identification, and focus indicators against adjacent colors. Check each supported theme. |
| AV-099 | P | Target at least 44 by 44 CSS pixels for primary touch actions. At 320 CSS pixels wide and at 200% text size, essential controls, card effects and roll results must remain available without clipping or overlapping. |
| AV-100 | P | Keep the play surface readable with motion disabled. Respect reduced-motion preferences and provide an option to suppress all decorative movement. Show results immediately and avoid flash effects. |
| AV-101 | P | Supply readable fallback fonts and text equivalents for art and icons. A missing image or delayed font must leave the card effect, selected action and audience readable and operable. |
| AV-102 | P | Centralize color, type, spacing, border, focus and motion values in named design tokens consumed by Forma components. Changes to a theme must preserve event semantics and accessible names. |
| AV-103 | E | Allow versioned visual themes to supply approved token values, logos, frames and art. Validate contrast and required tokens before activation. Missing optional assets fall back to the base theme. |
| AV-104 | E | Offer compact and comfortable density settings per participant. Compact mode must preserve touch target size on touch layouts and access to complete rules text. |
| AV-105 | E | Provide a text-first hand view with the same card order, timing, costs, eligibility and play controls as the illustrated hand. Switching views preserves selection. |
| AV-106 | E | Produce a Folio print presentation for rules references and cards with legible grayscale categories, visible card boundaries and complete effects. Check a physical-size print preview for clipped text. |

## Configurable card draws

A draw rule belongs to the room's pinned package. An author chooses the occasion, eligible recipients, source pile, destination, quantity, limits, choice and visibility. The rule preview shows the effective settings together.

| ID | Stage | Requirement |
|---|---|---|
| AV-107 | P | Support opening deals, start of encounter, start or end of exchange, player-requested draws and explicit GM awards. Enabling one trigger leaves the others independently configurable. |
| AV-108 | P | Choose a fixed quantity or refill to a target hand size. Refill counts only cards in the configured hand and draws zero when the target is already met or exceeded. |
| AV-109 | P | Scope each rule to eligible seats, characters or groups. Support personal, shared and encounter piles. Joining late, changing controllers and reclaiming a seat must each have an explicit opening-deal policy; reclaiming defaults to retaining the existing hand. |
| AV-110 | P | Configure mandatory and optional draws, eligible timing windows and uses per character, group or exchange. State when declining consumes an opportunity and when counters reset. |
| AV-111 | P | For a draw that would exceed a hand limit, support drawing only to capacity, declining the whole draw, or drawing then choosing discards. Explain the applicable policy before a player commits. |
| AV-112 | P | For insufficient supply, support partial fulfillment, all-or-nothing, or recycling eligible discards and continuing. Keep cards in hands, reserved choices and removed cards out of recycling. Declare what happens when recycling still leaves too few. |
| AV-113 | P | Configure dealing one card per recipient in rounds or completing each hand in order. Define recipient order and how shortages are allocated; use stable seat IDs to break ties and resume unfinished deals. |
| AV-114 | P | Show the owner the rule, requested count, granted count and reason for a short draw. Other viewers receive only the information authorized by the visibility policy. |
| AV-115 | P | Treat each trigger occurrence and recipient award as uniquely identifiable. Retries, repeated device taps and restored sessions must not duplicate a deal or reset its allowance. |
| AV-116 | E | Allow a rule to offer N cards and let the recipient keep K. Reserve the offered copies, define who can inspect them and send the remainder to a configured destination in a stated order. Preserve the offer across pause and reconnect. |
| AV-117 | E | Support bounded conditional bonuses, replacement draws and draw costs. Specify stacking order, cost on partial fulfillment and effect priority. Reject ambiguous priorities and cycles without an explicit finite bound. |
| AV-118 | E | Provide a preview using sample deck and hand states, including shortages and competing triggers. The preview must leave the live deck order and random outcomes untouched. |

### Example package configurations

These are authoring fixtures for tests, not adopted Aevor mechanics.

| Occasion | Example settings | Expected outcome |
|---|---|---|
| First seat assignment | Deal three from each personal deck once per character | Rejoining with one card remaining restores that card. |
| Start of exchange | Refill eligible personal hands to three | Hand sizes one, three and four receive two, zero and zero cards respectively. |
| Optional reward | Offer three from the shared deck, keep one, place the other two on the bottom in displayed order | Pausing before the choice preserves the three offered copies and their order. |
| Shared encounter reveal | Draw one to the public encounter slot | Resolve the encounter reveal independently of personal-hand draws. |

## Offline storage and session resumption

The pilot supports stopping for the night, closing every browser, and resuming on another day or device. A durable server save holds the complete table. Optional device storage provides offline access to the seat's last synchronized view.

| ID | Stage | Requirement |
|---|---|---|
| AV-119 | P | Persist each accepted action while play is underway. A forgotten Save button, the last browser closing or a GM device losing power must not roll back an acknowledged action. |
| AV-120 | P | Provide a GM action to save and pause. Establish an ordered boundary, persist the pause, and confirm with session name and last saved time. Resolve a concurrent command either before the pause or with a visible rejection. |
| AV-121 | P | Save the pinned package, exchange, hands, exact pile order, revealed cards, unresolved rolls, reserved offers, draw counters, effects, resources, rulings, roles and current command sequence. A checkpoint plus subsequent events must reconstruct the same state. |
| AV-122 | P | List resumable tables for the authorized GM, with session name, pause status and last saved time. On resume, return eligible players to their original seats through existing credentials or authorized recovery. |
| AV-123 | P | Resume at the exact outstanding choice. Opening deals, exchange triggers and elapsed wall-clock time must not advance the game while paused unless an enabled rule explicitly defines that behavior. |
| AV-124 | P | Provide opt-in browser storage scoped to the device, room and seat, using IndexedDB or an equivalent transactional store. Save a versioned authorized snapshot and its confirmed cursor together. Never cache the server's full hidden state on a player device. |
| AV-125 | P | After offline storage is enabled and prepared, allow a cold reopen without network. Cache the required application shell and pinned display assets. Label the view offline and show the last successful sync time. |
| AV-126 | P | During disconnection, permit reading the cached view and drafting a choice. Require reconnection and fresh validation before a new draw, reveal, spend or other shared action is committed. Resolve previously submitted commands by original ID. |
| AV-127 | P | On reconnect, reauthorize the seat, fetch missed events or a fresh snapshot, and reconcile before enabling play. Discard a revoked seat's cached view when revocation becomes known. Explain that previously downloaded data can remain visible until the device reconnects or is cleared. |
| AV-128 | P | Offer a shared-device mode with private offline storage disabled, a clear-local-data control, and deletion on explicit seat sign-out. Switching seats must not display the prior seat's cached hand. |
| AV-129 | P | If storage is unavailable, evicted, full, incompatible or corrupt, report offline availability accurately. Recover from the durable server save when connected and preserve the last valid checkpoint if a new checkpoint fails. |
| AV-130 | E | Provide a GM-authorized portable recovery file containing the complete checkpoint, package dependencies and integrity metadata. Protect hidden contents with encryption and omit live credentials. Import validates compatibility and completeness before creating a recovered room with fresh invitations. |

### Draw and recovery acceptance scenarios

| Exercise | Passing observation |
|---|---|
| Competing draws | Two eligible players draw from one remaining copy. The configured ordering and shortage policies apply, and the copy appears in exactly one destination. |
| Stop during a choice | Pause after a three-card offer. Close all browsers, restart the service, and recover the GM seat on another device. The same player sees the same offer, chooses once, and the next draw matches the saved order. |
| Stop after a lost acknowledgment | Disconnect after the server accepts a draw but before the player sees it. Rejoin after a pause. Hand size, draw allowance and costs reflect one draw. |
| Offline cold start | Prepare an authorized offline view, close the browser, disable the network and reopen. The player sees the saved hand and timestamp. A drafted choice that became invalid is explained after reconnection. |
| Device loss | Clear all local storage, then recover the seat online. Compare hands, future draw order, exchange and pending choices with the saved fixture. |
| Portable recovery | Import a valid encrypted save into a clean environment. The next deal matches the fixture. A truncated file or incorrect key produces an error and leaves existing rooms intact. |

## Remote and independent playtesting

### Reactions, physical components and participant pauses

| ID | Stage | Requirement |
|---|---|---|
| AV-131 | P | Show whether an outcome is open for reactions or final. The pinned rules define who may react, when the window closes and how costs are treated if eligibility changes. Allow an ordinary outcome to close without collecting a pass from every seat. |
| AV-132 | P | Collect competing intentions against the same outcome revision. Apply declared rules priority or default to a GM ruling when priority is unspecified. Preserve each intention, recheck eligibility before spending, and show the affected players the decision. Network arrival alone cannot decide an in-window conflict. |
| AV-133 | P | A GM can close or reopen a window with a linked ruling. A late submission receives the current decision and a way to request review. Reopening preserves earlier costs and outcomes until explicitly corrected. |
| AV-134 | P | Configure physical or digital custody per pile. For a physical pile, its designated operator records actual draws, reveals and discards at the permitted visibility. Disable digital dealing from that pile and record each physical action once even on retry. |
| AV-135 | P | A save or checkpoint marks unknown physical deck order explicitly. On resumption prompt the operator to confirm the physical pile. Reproducing unknown future draws requires the physical pile or an explicitly recorded substitute. |
| AV-136 | P | Any participant can privately request a break in one action without giving a reason. A received request pauses play at a durable boundary and preserves outstanding choices. Everyone sees the pause while requester identity stays out of shared views, replay and research exports. The GM resumes when the group is ready. |

### Scenario preparation, rehearsal and independent playtests

| ID | Stage | Requirement |
|---|---|---|
| AV-137 | P | Launch a versioned scenario containing its pinned rules, pregenerated characters, starting decks, encounter references, handouts and GM notes. Validate dependencies, seat assignments and visibility before launch. Reusing the package gives each group a fresh starting state. |
| AV-138 | P | Offer an isolated practice room by link. On a phone a player can inspect a sample hand, roll, react and spend Resolve, then reset and try again. Practice changes neither the live table nor its research counts. |
| AV-139 | P | Give the GM a preview from a sample player's perspective, using the same visibility and accessibility rules as the player interface. The preview must work before real participants join. |
| AV-140 | E | Provide a blind-playtest mode in which an outside GM receives the versioned customer-facing packet, launches the room, invites players, runs the scenario and completes a debrief independently. Record any author assistance so an assisted run can be identified. |
| AV-141 | E | From a rule, card or scenario passage, let the GM flag uncertainty, record the interpretation used and keep playing. The consent-aware report links the exact text revision, encounter and ruling even after the packet is revised. |

### Handouts, scene information and player knowledge

| ID | Stage | Requirement |
|---|---|---|
| AV-142 | P | Deliver a handout to selected seats or the table. Let an authorized recipient share the revealed portion with a wider audience. Apply the same permissions to transcripts, images, previews, notifications and offline copies. |
| AV-143 | P | Support staged reveals within a handout. Revealing or forwarding the front of a telegram grants only that portion. Each revealed image has an accessible description or transcript covering the same information. |
| AV-144 | P | Show the current location, visible people, immediate pressure and established facts in a shared scene view. Let the GM update a prepared fact in one action. Reconnecting seats receive the current authorized scene and can review what changed. |
| AV-145 | E | Give players private notebooks with explicit entry-level sharing and links to accessible evidence. Label theories with their author and distinguish them from GM-established facts. Sharing a theory confers no access to a private source. |
| AV-146 | C | At resumption show the last scene, open questions, promises and lasting consequences visible to that seat. Let the GM edit the shared recap and each player keep private reminders. Preserve the audience of each source when assembling recaps. |

### Character creation and advancement

| ID | Stage | Requirement |
|---|---|---|
| AV-147 | E | Use the pinned package to guide occupation selection, abilities, resource allocations and starting deck construction. Explain prerequisites and conflicts beside each choice and validate the complete build before seating it. |
| AV-148 | E | Support package-defined advancement, including new horizontal options. Preserve the before-and-after sheet and deck list, effective session and rules revision. Historical playtest comparisons use the build active at the time. |

### Checkpoint experiments and tabletop workload

| ID | Stage | Requirement |
|---|---|---|
| AV-149 | E | Fork a saved digital checkpoint into an independently playable room. Preserve the original hands, piles, action history boundary and unresolved choices. Record the parent session, checkpoint, rules revision and experimental change. Apply existing migration checks to changed rules. |
| AV-150 | E | Isolate branch actions, access grants and invitations from the original room. Identify related runs in exports and analysis, count shared history once and distinguish independent groups from repeated attempts at one situation. |
| AV-151 | E | Offer one-action GM flags for a rule lookup, an automated operation and a step cumbersome on paper. Link flags to the action and package and allow optional later notes. Include them in the consent-aware debrief so digital timing can be interpreted alongside physical-table effort. |

### Acceptance scenarios for remote and independent playtesting

| Exercise | Passing observation |
|---|---|
| Simultaneous reactions | Two phones submit a card and a Resolve spend against the same failure. Deliver them in either order. Both intentions survive, the same explicit priority or GM decision governs both trials, and each cost matches the eligibility ruling. |
| Mixed table and private break | A GM records a physical encounter reveal while players use digital hands. A player requests a break during a pending choice. The shared history shows one reveal and a pause without attribution. Resume restores the choice and confirms physical custody. |
| Independent investigation | An outside GM launches the packet without coaching. A new player rehearses on an iPhone, joins the live table, privately receives and shares the front of a telegram, then records a theory. Other seats can read the shared transcript without seeing the unrevealed reverse. Practice actions stay out of the live report. |
| Resume the investigation | Change the witness's location while one seat is disconnected. At return the seat sees the updated scene. Next session its recap includes its known promises and private reminder. A different seat receives only its own authorized material. |
| Character change | Build a character under a package with a deck prerequisite, correct an invalid selection, then advance after one session. Comparing sessions retrieves the correct deck and abilities for each. |
| Compare rulings | Fork a checkpoint before an unresolved action and settle it differently in each room. The original remains playable, the export identifies the common starting point, and the shared exchange is counted once. |
| Identify publication revisions | An outside GM flags a confusing card and records a ruling plus a paper-workload flag. After a revised card is published, the debrief still points to the wording tested and explains the physical step the software handled. |

## Echelon system integration

Stage denotes the first applicable delivery milestone. A capability tied to a later feature becomes mandatory when that feature ships. The inventory distinguishes verified use from planned adoption.

| ID | Stage | Requirement |
|---|---|---|
| AV-152 | P | Maintain an Echelon capability inventory in the repository. For each application surface and engineering workflow, record the owning Echelon system, canonical source, applicable contract, release pin, consuming entry point and verification evidence. Record a reason and revisit condition for deferred or inapplicable capabilities. Review the Echelon Registry when a new capability enters scope. |
| AV-153 | P | Use Conditor to bootstrap pinned capabilities and verify a clean checkout. Use Praxis (Repository Operating System) for work records, decisions, validation and handoff. Use Ordo to specify legal room, seat, card and reaction transitions and test rejected as well as accepted commands. |
| AV-154 | P | Use Limen for WASM browser effects, including storage, network, navigation and lifecycle. Use its routing module and the Praxis portfolio URL standard, including the generated .echelon/routes.json inventory. Assess Iter for compatible typed application-side navigation. A canonical join link identifies the room; admission and seat credentials remain separate from the shareable URL. |
| AV-155 | P | Use the versioned Echelon Design System for shared contracts, Forma for interactive components, and the Aevor theme for identity. Use Forma Studio reference patterns, Visual Engineering and Communication Engineering guidance, and applicable Percepta experience checks for mobile layouts, wording, accessibility and interaction states. |
| AV-156 | E | Use Folio when printable cards, character sheets, player packets or research reports ship. Render from the viewer-authorized model and the pinned theme. Verify pagination, actual-size cards, grayscale and hidden-content exclusion. |
| AV-157 | P | Use Aegis at unexpected .NET/F# operational fault boundaries, including persistence, synchronization and external providers. Preserve expected game decisions as typed domain outcomes. Test recovery after an unknown commit outcome with the original command ID and redact private content from diagnostics. |
| AV-158 | P | Use Strata for the managed PostgreSQL schema, migration review and deployment checks for durable session records. The application server owns transactional gameplay writes, permissions and sequence allocation. Verify a schema upgrade by restoring a room and resolving its outstanding draw exactly once. |
| AV-159 | E | Use Arca for authorized GitHub-backed authoring records such as publishable package definitions. Use its version and conflict contracts when two authors edit the same record. Keep live hands, future deck order, credentials and participant research out of public repositories. Browser offline storage follows the seat-scoped rules in AV-124 through AV-129. |
| AV-160 | P | Use Fides for authenticated Echelon staff and author workflows when those surfaces ship. Keep guest invitation and seat recovery available to external playtesters. Verify that sign-in alone grants neither GM authority nor access to another seat. |
| AV-161 | P | Use Dokimos for revision-linked quality evidence and regression history. Associate applicable Percepta, accessibility, integration and engineering checks with the release tested. An unavailable check remains visibly unverified. |
| AV-162 | E | Use Vitium for authorized software defect referral and Vigila for actionable follow-up when compatible providers are available. Keep ordinary playtest observations in the consent-aware session record. Test referrals with sanitized examples and duplicate requests. |
| AV-163 | E | Evaluate Transitus when bulk package or cross-version data ingestion enters scope. Require a compatible released capability and a verified import before claiming integration. Keep the ordinary session command path independent of import tooling. |
| AV-164 | P | Resolve optional providers using Echelon Registry capability and version contracts. Test available, unavailable and misconfigured cases. A missing follow-up provider must allow an active table to draw, roll, pause and resume. Required build-time dependencies must be reproducibly pinned. |
| AV-165 | P | For each applicable system, show that the normal feature entry point actually uses its supported interface. Record gaps against the owning capability, the affected requirement and any temporary fallback. Verify release pins and exercise the integration again on upgrade. |

Canonical references include the [Echelon Registry](https://github.com/kemiller2002/echelon-registry), [Praxis shared application foundations](https://github.com/kemiller2002/praxis/blob/main/requirements/SHARED-APPLICATION-FOUNDATIONS.md) and [Echelon Design System](https://github.com/kemiller2002/echelon-design-system). Resolve provider-specific contracts against the pinned release when implementing each feature.

## Acceptance scenarios

| Exercise | Passing observation |
|---|---|
| First virtual exchange | A GM invites two new players. Each joins on a phone, draws privately, inspects a card, rolls, plays a reaction and sees the corrected outcome in order. The GM advances the exchange from the encounter view. |
| Concurrent last draw | Two eligible seats request the final card from a deck with recycling disabled. Exactly one receives it. The other receives the configured empty-deck outcome. |
| Interrupted spend | Disconnect immediately after submitting a spend, then retry from the same seat. Exactly one spend and one effect appear. |
| Private information | Inspect a second player’s live traffic, reconnect snapshot, history and export. Each contains only information authorized for that player, including any later intentional reveal. |
| Changing the experiment | Start rooms with different versions of one card and different Resolve limits. Both run concurrently. Publish a third version. Each original room resumes and replays with its original definitions. |
| Human ruling | A player proposes an unforeseen consequence after a roll. The GM records a ruling and adjusts a condition. The group continues without editing the package. |
| Recovery under load | With six players and a GM, record acceptance-to-render delay during simultaneous draws and rolls. Suspend one phone, advance an exchange, restart the server and reconnect. All authorized state converges. |
| Accessible play | A screen-reader user joins, privately reads their hand, plays a chosen card and reviews the outcome. A keyboard-only GM runs the encounter. Incoming events preserve focus throughout. |
| Backup rehearsal | Restore to a clean instance and compare the restored room at the backup boundary with the source fixture, including hidden state and the next card. Record elapsed recovery time and the recoverable point. |
| Research choice | Run a mixed-consent session. All players can play. Research exports exclude nonconsenting participants’ private data and contributions outside the agreed scope. |

## Styling acceptance scenarios

| Exercise | Passing observation |
|---|---|
| Portrait exchange | On a narrow phone, inspect a long card while another player rolls. The card and scroll position stay put, its cost and timing are readable, and returning to the table exposes the new result. |
| Theme and privacy | View a public roll, a GM-only roll and a selected card in each theme and in grayscale. Authorized viewers can identify the audience and selection from text and shape. Changing one seat's theme leaves the other seat's view intact. |
| Enlarged text and focus | At 320 CSS pixels and enlarged text, navigate join, hand inspection and roll submission by keyboard. Focus remains visible above sticky regions and all effect text and actions are reachable. |
| Slow assets and reduced motion | Delay fonts, block card art and enable reduced motion. A participant can join, identify a card, inspect its effect and read a roll result as soon as it arrives. |
| Style portability | Apply two themes to the same saved encounter. Names, effects, audiences, available actions and replay outcomes agree. An invalid theme reports the failing token before activation. |

## Decisions to validate in the first pilot

Record actual table size, device mix and connection quality. Test whether the two-second target feels responsive during reactions, whether the GM needs visibility into private hands, and whether simultaneous reactions need a formal priority rule. Use the pinned package's explicit timing policy or a recorded GM ruling for disputed order. Decide retention periods, supported browser versions, backup recovery objectives and the minimum pilot feature set before inviting external testers. Treat proposed timing and capacity figures as targets until measured.
