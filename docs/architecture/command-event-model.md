# Command and event model

Decisions: DF-AEVOR-2026-0002 (commands, sequence, acknowledgement), DF-AEVOR-2026-0007
(Strata-managed PostgreSQL). Requirements: AV-019, AV-043, AV-045..AV-047, AV-049, AV-050,
AV-115, AV-119..AV-121, AV-126, AV-158.

## Shapes (src/Aevor.Contracts)

| Type | Purpose |
|---|---|
| `CommandEnvelope` | `CommandId` (device-generated GUID, reused on retry), `Room`, `Issuer` seat, `CredentialGeneration`, `BasedOn` (last applied sequence), `Command : RoomCommand` |
| `RoomCommand` | The intentions a client may submit (room lifecycle, seats, dice, cards, reactions, encounters, rulings, corrections) |
| `EventEnvelope` | `Room`, `Sequence`, `EventId`, `CausedBy` command id, `Issuer`, `RecordedAt`, `Audience`, `Event : RoomEvent` |
| `CommandOutcome` | `Accepted of Acknowledgement` (command id, first and last sequence) or `Rejected of Rejection` (code, explanation, current sequence) |
| `SubmissionStatus` | Client display state: Pending, Confirmed, Refused, Disconnected, Unknown (AV-046) |
| `Cursor`, `CatchUpRequest`, `CatchUpResponse`, `ProjectedEvent`, `Snapshot<'View>` | Catch-up and offline snapshots |

## The pipeline (src/Aevor.Session/Pipeline.fs)

1. **Receipt lookup.** If the command id was already decided, return the recorded outcome. A retry,
   a repeated tap or a restored session never acts twice (AV-019, AV-115).
2. **Credential.** Verify the seat credential and its generation (`CredentialCheck`). Room creation
   is the only unauthenticated command; it creates the GM seat.
3. **Fold.** Read the room's events (later: latest checkpoint plus later events, AV-121) and fold them
   with `Decider.evolve` into the authoritative `TableState`.
4. **Decide.** `Decider.decide` returns the events with their audiences, or a typed `Refusal`.
5. **Append.** `EventStore.Append room expected command decided` commits atomically if the room is
   still at `expected`:
   - `Committed events`: sequences `expected+1 .. expected+n`;
   - `Conflict current`: the room advanced; re-decide against the new state (bounded retries);
   - `Duplicate outcome`: another attempt with the same id committed first; return its outcome.
6. **Acknowledge, then notify.** Only after the commit: return `Accepted`, then publish
   `(room, sequence)` to the notifier, with no gameplay content (AV-045).

## Sequence allocation in PostgreSQL (db/, Aevor.Persistence)

One transaction per command:

```sql
UPDATE aevor.room SET last_sequence = last_sequence + @n
 WHERE room_id = @room AND last_sequence = @expected;           -- 0 rows: Conflict
INSERT INTO aevor.room_event (...) VALUES (@expected + 1, ...), ...;
INSERT INTO aevor.command_receipt (command_id, ...) VALUES (...); -- unique violation: Duplicate
COMMIT;                                                          -- then acknowledge
```

`room_event` has primary key `(room_id, sequence)` and an append-only trigger. A correction is
a new `EventCorrected` event linked to the original event id; when the original was already
disclosed the correction says so and cannot undo it (AV-050). The payload is versioned JSON
(`schema_version`); older versions are upcast on read, never rewritten (AV-080).

Playtest evidence (WI-0010) is ordinary events: `FrictionFlagged` (a flag linked to the
exchange and the pinned rules revision, AV-066), `FlagExplained` (the flagging seat's later
explanation) and `DebriefSubmitted` (AV-067). Each is delivered to the author's seat and game
masters only; none reaches the table. Research consent and export are `Aevor.Research`.

Degrees of success (AV-024, DF-AEVOR-2026-0015): a roll carries a degree only when it was made with a
dice preset whose pinned package names a degree table. `RollRequest.Preset` names the preset;
`DiceResult.Preset` records the preset, the package revision and the table it used, and
`DiceResult.Degree` the degree a roll-total table gave. Both are omitted from the stored JSON
when absent, so rolls and commands from before decode unchanged. A table on the opposed margin
leaves the degree open; `ResolveOpposed` compares two stored rolls and `OpposedResolved` records
the margin and the degree, copied from the first roll's table. A stored roll is never
re-interpreted. Both cases are new; no existing event changed meaning.

Campaign and advancement events (WI-0063, WI-0064, WI-0065): `DeckListSnapshotted` keeps a character's
deck list before and after an advancement with the session and rules revision (AV-148), and
`PossessionChanged` records a possession gained or lost (AV-042). The last two reach the
character's owner and game masters only. The contract PR adds the shapes; the table refuses
`ChangePossession` until the feature PR decides it.

Item instances and handoff (WI-0203, WI-0204; DF-AEVOR-2026-0017): a possession is an item with a
stable `ItemId`, a definition, a condition and units by holder (`HeldBy` a character, `InScene`,
`Retired`, `AwaitingRuling`). `ItemLedger` (Aevor.Contracts, shared by the table and the client)
folds `PossessionGranted`, `PossessionDropped`, `PossessionRecovered`,
`PossessionTransferred`, `HeldPossessionRuled` and `RoomInitializedFromHandoff` into
`TableState.Items`; `ItemLedger.audit` is the conservation check (units across holders equal the
units issued). `PossessionChanged` keeps its meaning and is folded as a grant of one unit under a
stable `legacy:` id or the removal of the units held, so old streams replay (AV-080). Package
restrictions are data (`RulesPackage.Items`). `HandoffCommitted`, `HandoffClaimed` and
`RoomInitializedFromHandoff` carry a campaign's possessions from one room to the next, once. The
contract PR adds the shapes and the fold; the table refuses the new commands until the two feature
PRs (handoff, drop) decide them.
Deck changes by advancement (WI-0202, DF-AEVOR-2026-0016): `Advancement.Deck` is an optional
`DeckChangeRule` in the package (permitted additions, removals and swaps, required cards and
earlier advancements, minimum and maximum deck size, and a timing: `NextSession` by default or
`ApplyImmediately` as the package's explicit in-session rule); a package without it keeps its
JSON byte for byte. `AdvanceCharacterWithDeck` carries the player's `DeckChoice`.
`DeckChangeScheduled` records a pending change and the session it takes effect in;
`DeckChangeApplied` records every copy created and retired with the zone it left. Both reach
the character's owner and game masters only. The contract PR adds the shapes; the table
refuses `AdvanceCharacterWithDeck` until the feature PR decides it.

Creature and group events (WI-0207, DF-AEVOR-2026-0020): a creature joins as
`CreatureIntroduced` (name only, Table) with its package capabilities in
`CreatureCapabilitiesSet` (game masters only); `RevealCapability` produces `CapabilityRevealed`
(Table) for one capability the table has observed. `CreatureAdded` keeps its meaning for events
already stored and is no longer produced; a viewer who is not a game master reads it without
its capability list. `DisbandGroup` and `RemoveFromGroup` produce `GroupDisbanded` and
`GroupMemberRemoved` (Table). Round 11 (owner decisions 10, 11): `RevealCapabilityTo` shows selected seats one capability (`CapabilityRevealed` to those seats and game masters), `LeaveGroup` lets a player take their own character out of a group when `PackageSettings.Groups.PlayersMayLeave` is set (the default for a package that omits it is false). The contract PR adds the shapes; the table refuses the three
commands until the feature PR decides them.

Advancement choices (WI-0232, DF-AEVOR-2026-0016 v1.1.0): `Advancement.Unlocks` (occupation, resource
threshold, ability, earlier advancement, possession, condition) and `Advancement.Approval` are package
data, omitted from the JSON when default. A player's `AdvanceCharacterWithDeck` either applies or, when
the package requires approval, is recorded as `AdvancementRequested`; `ApproveAdvancement` and
`RejectAdvancement` answer it (`AdvancementDecided`), and `OverrideAdvancement` is the game master's
recorded bypass (`AdvancementOverridden`). All three events reach the owner and game masters only. The
contract PR adds the shapes; the table refuses the three new commands until the feature PR decides them.

## Catch-up (src/Aevor.Session/Projection.fs)

`catchUp viewer cursor limit events` returns the viewer's projection of every event with a
sequence greater than the cursor, in order, paged, and the next cursor. Clients apply pages
idempotently (`ClientSync.applyCatchUp` ignores anything at or before its cursor), so a missed
notification, a repeated page or a reconnect after phone lock converge (AV-048).
`SnapshotRequired` tells a client to fetch a fresh authorized snapshot instead (revocation or a
compaction boundary).

## Unknown outcomes

If the device loses the response, or the server raises `AEVOR.PERSISTENCE.OUTCOME_UNKNOWN`,
the submission becomes `Unknown`. The client asks for the outcome of the same command id
(`EventStore.OutcomeOf`) or catches up and sees an event caused by it; it never resubmits under
a new id (AV-126, AV-157). `tests/Aevor.Session.Tests/MultiClientTests.fs` covers the lost
acknowledgement case.

## Open items for EQ-087

- JSON codec for `RoomEvent` and `CommandOutcome` (FSharp.SystemTextJson or a hand-written
  codec: decide in a decision record; it is the wire format too).
- Npgsql adapter implementing `EventStore`, checkpoints, and a CI job with a PostgreSQL service
  that runs `strata plan` and the adapter's integration tests.
- Pause as an ordered boundary: concurrent commands resolve before the pause or are rejected
  visibly (AV-120) — the optimistic sequence check already orders them.
