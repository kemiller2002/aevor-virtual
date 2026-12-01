---
id: DF-AEVOR-2026-0020
title: Creature capabilities are game master knowledge until revealed; a game master ends groups; initiative orders entities; further encounter cards are revealed by the game master
status: accepted
version: 1.1.0
created: 2026-12-01
updated: 2026-12-01
owners:
  - aevor-virtual
review_cycle: on-trigger
supersedes: []
superseded_by: []
related_documents:
  - docs/requirements.md
  - docs/architecture/authorization-and-visibility.md
  - docs/architecture/command-event-model.md
tags: [visibility, creatures, groups, initiative, encounters]
provenance:
  contributions:
    EXE-20261201T131942226Z-701ce8c3:
      operations: [created]
      at: 2026-12-01T13:30:00.000Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
    EXE-20261201T182213857Z-8ee054ff:
      operations: [modified]
      at: 2026-12-01T19:07:57.443Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "Version 1.1.0 records owner decisions 10 and 11 (WI-0226, WI-0227)"
---
# DF-AEVOR-2026-0020 — Creature capabilities are game master knowledge until revealed; a game master ends groups; initiative orders entities; further encounter cards are revealed by the game master

- **Date:** 2026-12-01
- **Status:** accepted. Version 1.1.0 records owner decisions 10 and 11 (round 11, 2026-12-01), which confirm the G1 default and answer the G3 judgment.
- **Work items:** WI-0207, WI-0226 (owner decision 10), WI-0227 (owner decision 11)
- **Requirements:** AV-008, AV-029, AV-030, AV-037, AV-038, AV-039, AV-050, AV-060, AV-061, AV-109, AV-137
- **Evidence base:** `docs/requirements.md`, DF-AEVOR-2026-0004 (audience on every event, one projection), DF-AEVOR-2026-0008 (mechanics are package data), the room's pinned package.

## Context

Five gameplay questions were put to the owner on 2026-12-01 (completion sprint startup report, line 149). Each was found while building a client or host feature and left open. This record answers each from the requirement text and earlier decisions, and says where the text leaves a real choice.

## Decision

### G1. "Should creature capabilities be visible to the whole table? Right now the table shows them, but the rules package withholds them from players."

Text that bears on it:

- AV-038: "Display one compact creature reference with only its active capabilities. Support groups sharing one resource pool or condition."
- AV-039: "Determine card and Resolve eligibility from the entity's capabilities and current conditions, including for nonplayer entities."
- AV-061: "Send each client only data it may see. Keep private faces, secret rolls and future encounters out of unrelated payloads, notifications and diagnostics."
- DF-AEVOR-2026-0004 §3: the rules choose each event's audience; §4: nothing is un-disclosed, a reveal widens an audience by a new event.

AV-038 requires the reference and says which capabilities it lists (active ones); it does not say who reads it. AV-039 needs the capabilities on the server for eligibility. So the text fixes the mechanism, not the audience, and the choice below is a default for the owner to confirm.

**Resolution.** A creature's capabilities are the game master's knowledge; the table sees the creature's name and the capabilities the game master has shown it. Reasons: a disclosure cannot be undone while a withheld capability can be revealed later (DF-0004 §4, AV-050); the package filter already withholds them from players; and a player who watches a creature use a capability learns it in the fiction, which a one-action GM reveal records.

- `AddCreature` now produces `CreatureIntroduced(id, name)` (Table) and `CreatureCapabilitiesSet(id, definitions)` (GameMasters).
- New command `RevealCapability(entity, capability)` produces `CapabilityRevealed(entity, definition)` (Table). A game master only; the creature must have the capability; revealing again is harmless.
- `CreatureAdded` keeps its meaning (a creature with its capabilities, as the Table was told). It is no longer produced. Events already stored are read as before. For a viewer who is not a game master the projection removes the capability list from a stored `CreatureAdded`, so an old room cannot leak capabilities through a later read; no pilot room exists yet, so nothing visible is lost.
- The compact reference lists only active capabilities (AV-038) among those the viewer holds: a game master all of them, a player the revealed ones.
- `GET /rooms/{room}/rules` returns a creature capability definition to a player only once revealed to the table.

**Open owner judgment.** If the owner wants capabilities table-visible, change the audience of `CreatureCapabilitiesSet` to Table and stop filtering `Capabilities` in `RoomRules.forSeat`; no event shape changes.

### G2. "Do you accept the per-seat rule for what players can read from the rules package?"

Text: AV-008 "Pin each room to an immutable rules package, including deck lists, card text, dice presets, and resource definitions. Show its version during play." AV-061 as above. AV-137: a scenario holds "GM notes" and "encounter references" separately from what players meet.

**Resolution.** Accepted, with one correction. A game master reads the whole package; any other seat reads: personal and shared decks, their cards and draw rules, resource definitions, dice presets, degrees, occupations, advancement options, attributions, turn and seat settings, and the card definitions its own projection has shown it (an encounter card once revealed, a card moved to it, a possession it holds). It does not read encounter and named decks, unshown cards or unrevealed capabilities. Correction: a possession is a card definition outside every player deck, so a player could hold one and not read its text; the "shown to this seat" set now includes held possessions.

**What players read of new package data (for the sessions that add it).**

| Package data | A player reads |
|---|---|
| Degree tables | All of them: a player sees the degree a roll reached, and the thresholds explain it (AV-024). |
| Advancement options | The options for their own character's occupation and the grants they confer; not the deck a GM builds for an encounter. |
| Possession definitions | Only the definitions of possessions the seat's own character holds, once given. |
| Encounter cards and GM decks | Never until revealed. |
| Creature capabilities | Only those revealed (G1). |

### G3. "Should players be able to leave or disband a group?"

Text: AV-038 "Support groups sharing one resource pool or condition." No requirement mentions leaving or ending a group. AV-004 removes participants and ends their updates, not group membership.

**Resolution.** The text is silent, so the settled part is the smallest one: groups are formed by a game master, so a game master ends them, as a recorded Table event. `DisbandGroup(group)` produces `GroupDisbanded`; `RemoveFromGroup(group, member)` produces `GroupMemberRemoved`. Members keep their own balances and conditions; the pooled balance and the group's conditions end with the group; a group left with no member is disbanded. A group that holds the current turn cannot be disbanded until its turn ends.

**Open owner judgment.** Whether a player may leave a group their character belongs to. It needs a package setting to say when (the package schema has none), and a player removing themselves from a shared pool changes a balance other players rely on. Recommendation: allow it only when a package setting says so, otherwise a recorded GM ruling.

### G4. "Should initiative order characters or seats?"

Text: AV-037 "Participants can act in conversational order. Individual initiative, turn timers and mandatory narrative prompts are optional." AV-039 treats nonplayer entities as acting. AV-109 scopes rules to "seats, characters or groups".

**Resolution.** Entities (characters, creatures and groups); a seat acts for the entities it controls. Initiative is individual (AV-037), a creature has no seat, and one seat may control two characters, which a seat-ordered turn could not express. A seat acts on each of its characters' turns; a game master controls entities no seat owns. This is already how `SetTurnOrder` and `EntityDecisions.inTurn` work; this sprint adds the missing tests (a seat with two characters, a seat controlling a creature through a controller change).

### G5. "Should a game master be able to reveal more encounter cards mid-encounter?"

Text: AV-029 "The GM can reveal the encounter card for an exchange. Keep its default effect visible until it expires or is replaced." AV-036 "A GM can start an encounter, advance exchanges, display the current card".

**Resolution.** Yes. "For an exchange" and "replaced" mean a reveal can follow a reveal. The domain already replaces the card in play and discards the earlier one (`CardTableTests`); the defect was the client, which offered the button only while the encounter had no card, so the host's automatic reveal at encounter start removed it for good. The button now shows whenever the encounter is active and the package has an encounter deck, labelled "Reveal another card" while a card is in play. No package setting restricts it, so no recorded ruling is needed; an empty deck is refused with its explanation (AV-030).

## Owner decisions, round 11 (version 1.1.0)

The numbers are the owner's item numbers from 2026-12-01.

### Item 10. Creature capabilities

> Keep creature capabilities GM-only until revealed. Reveal individual capabilities to the selected audience, and persist each reveal. Publicly resolving a visible effect does not automatically publish the creature's full profile. Check live payloads, history, reconnect and player-facing exports.

This confirms G1; the first open judgment is closed. Added: `RevealCapabilityTo(entity, capability, seats)` reveals one capability to selected seats (the event is `CapabilityRevealed`, its audience those seats and the game masters); `RevealCapability` keeps its table-wide meaning. A reveal is an event, so it survives reload. Resolving a roll or condition that names a creature publishes only what that event carries, never `CreatureCapabilitiesSet`. Verification through every read path is recorded in the work item's tests (live events, history, reconnect and catch-up, the research export, the print view, the rules endpoint).

### Item 11. Leaving a group

> Players may leave their own group when the pinned rules package permits it. Define a default for packages that omit the policy, and preserve established behavior for old packages. Validate eligibility, pending actions and shared-resource ownership on the server. Explain a refusal in the UI, and retain the recorded GM override.

This closes the second open judgment. `PackageSettings.Groups` holds a `GroupPolicy { PlayersMayLeave }`. A package that omits it reads as `GroupPolicy.established` (players cannot leave), so every published revision behaves as before and its JSON is unchanged. `LeaveGroup(group, entity)` produces the existing `GroupMemberRemoved`; the issuer on the event envelope records who acted, so a player's departure and a game master's removal (`RemoveFromGroup`, unchanged) are distinguishable. The server refuses: a seat that does not own the character; a package that does not permit it; a group or member in the running initiative order; an open reaction window that names the group or character; the last member (a game master ends the group); a pending spend from the group's shared pool by that character. The pool stays with the group, so departure never moves a shared balance.

## Consequences

- Five new event cases and three commands (contract PR). `CreatureAdded` stays for old streams.
- A player's client no longer holds a creature's unrevealed capabilities; the GM carries one more action per revealed capability.
- Group lifecycle is complete for game masters; player-initiated leaving waits on the owner.

## Revisit when

A pilot finding shows tables expect creature capabilities to be common knowledge, or players need to leave groups themselves.
