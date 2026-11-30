# Authorization and visibility projection

Decision: DF-AEVOR-2026-0004. Requirements: AV-002..AV-005, AV-007, AV-021, AV-028, AV-060,
AV-061, AV-063, AV-092, AV-114, AV-136, AV-142, AV-143, AV-160.

## Identity and roles

- A **join link** identifies the room only. Admission and seat credentials are separate and
  never part of a shareable URL (AV-154).
- A **seat credential** authorizes one seat. It carries a generation; recovery on a replacement
  device (GM-authorized, AV-005) increments it and invalidates older credentials. The pipeline
  rejects stale generations with `AEVOR.ACCESS.STALE_CREDENTIAL` before deciding anything.
- **Roles** (`GameMaster`, `CoGameMaster`, `Player`, `Observer`) are granted to seats by events
  (`RoleGranted`, `RoleRevoked`). A room cannot lose its last game master by accident
  (`SeatLifecycle.guardLastGameMaster`, `AEVOR.SEAT.LAST_GAME_MASTER`). Signing in through
  Fides, when adopted, grants neither a role nor a seat (AV-160).
- Credentials and invitation secrets never appear in logs, events or diagnostics (AV-063).

## Command authorization

Every command is checked on the server against room, role, ownership and visibility (AV-060):
credential (pipeline) then role and ownership (table domain: `requireGameMaster`,
`CardLifecycle.authorize` for hand and offer ownership, room state for paused rooms).

## The audience model

Every event carries an `Audience` chosen by the rules when it is produced:

| Audience | Who sees it | Examples |
|---|---|---|
| `Table` | every seat, observers included | public roll, card played, pause |
| `GameMasters` | game masters and co-game masters | GM-only roll (AV-021) |
| `Seats s` | exactly those seats | a private draw's face for its owner |
| `SeatsAndGameMasters s` | those seats and every GM | a handout to selected seats (AV-142) |
| `ServerOnly` | nobody | future deck order, unrevealed faces |

`Audience.admits viewer audience` is the single rule. A reveal is a new event that widens the
audience (`Audience.widen`); nothing is un-disclosed, and a correction of a revealed secret says
participants may already have seen it (AV-050).

Where the package makes part of an action public (hand counts, draw notifications, AV-028,
AV-114), the rules emit two events: a public one without the face and a private one with it.

## Projection on every read path (AV-061)

`Projection.project viewer envelope` returns the event when the viewer is admitted and
otherwise only its sequence and command id. Every read path uses it: live delivery,
catch-up, reconnect snapshots, history, exports and the GM's player-perspective preview
(AV-139). The client never filters: it only receives what it may see.
`tests/Aevor.Session.Tests/ProjectionTests.fs` shows a GM-only roll reaching the GM and only
its sequence reaching a player.

Special cases:

- A private break request (AV-136) is a `BreakRequested` event that names no seat; projections
  carry no issuer, and research exports must drop the stored issuer of that event.
- Diagnostics and operational metrics never include event payloads (AV-078,
  DF-AEVOR-2026-0006).
