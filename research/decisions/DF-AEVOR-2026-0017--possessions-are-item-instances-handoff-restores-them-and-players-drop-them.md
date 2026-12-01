---
id: DF-AEVOR-2026-0017
title: Possessions are item instances; a committed campaign handoff restores them once, and a player drops what they control into the scene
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
  - docs/architecture/command-event-model.md
  - research/decisions/DF-AEVOR-2026-0011--forked-rooms-share-parent-history-through-a-lineage-record.md
  - research/decisions/DF-AEVOR-2026-0013--campaigns-are-rooms-ownership-is-the-game-master-role.md
tags: [possessions, items, handoff, campaign, drop]
provenance:
  contributions:
    EXE-20261201T132355889Z-fa06e730:
      operations: [created]
      at: 2026-12-01T13:38:14Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "Owner decisions 4 and 5: item instances, campaign handoff, player drop"
    EXE-20261201T185619243Z-b90e97d7:
      operations: [modified]
      at: 2026-12-01T18:57:43.498Z
      last: 2026-12-01T22:12:18Z
      actor:
        kind: agent
        id: anthropic/claude-code
        provider: anthropic
        model: unknown
        runtime: claude-code
      reason: "Record owner decision 17: handoff carries injuries, resources and consequences by package policy; item controls"
---
# DF-AEVOR-2026-0017 — Possessions are item instances; a committed campaign handoff restores them once, and a player drops what they control into the scene

- **Date:** 2026-12-01
- **Status:** accepted
- **Work items:** WI-0203 (handoff), WI-0204 (drop)
- **Requirements:** AV-042, AV-060, AV-061, AV-080, AV-081, AV-149, AV-150

## Context

A possession was a card definition id in a list (`Character.Possessions`): no identity, quantity, condition or stack. `ChangePossession` (GM only) emitted `PossessionChanged`, which reached the owner and the game masters. `SaveCarryOver` recorded the possessions by card id in `CarryOverSaved` (game masters only) and nothing restored them. Owner questions of 2026-12-01: "how carried possessions are restored in the next room and what happens if a later revision drops a carried card; may players drop their own possessions". Owner decisions 4 and 5 of the same day answer them; this record fixes the shapes they need. Nothing here changes a shipped package revision.

## Decision

### Item instances

1. An **item** is a stack with a stable `ItemId` minted by the decider (`context.NewId`). Its record holds the definition (a card definition id of the pinned package), a condition (package-named or free text), the units **issued**, the units **by holder**, and an append-only **history** of moves. Splitting a stack on a drop or a transfer does not mint a new id; units move between holders, so identity and history stay with the item.
2. A **holder** is `HeldBy character`, `InScene`, `Retired` (taken out of play, kept on record) or `AwaitingRuling former` (a carried unit the room's package cannot hold). Every unit is in exactly one holder, so for every item `sum(holdings) = issued`. `ItemLedger.audit` states that check; every item test ends with it.
3. The package decides restrictions as data: `RulesPackage.Items : ItemRule list`, each naming a card with `Undroppable`, `Untransferable` and `RecoverByGameMasterOnly` and an optional list of named conditions. A card without a rule is unrestricted and its condition is free text. The field is omitted from stored package JSON when empty, so shipped revisions are byte-identical.
4. **Events** (new cases; `PossessionChanged` keeps its meaning): `PossessionGranted`, `PossessionDropped`, `PossessionRecovered`, `PossessionTransferred`, `HeldPossessionRuled`, `PossessionsDisclosed`, `HandoffCommitted`, `HandoffClaimed`, `RoomInitializedFromHandoff`. **Commands:** `GrantPossession`, `DropPossession(item, holder, quantity)`, `RecoverPossession`, `TransferPossession`, `CommitHandoff`, `ClaimHandoff` and `InitializeFromHandoff` (the last two host-only), `RuleOnHeldPossession`. `DropPossession` names the holding character as well as the item because a stack's units may sit with several characters of one seat.
5. **Old streams (AV-080).** `PossessionChanged(entity, card, true)` folds as a grant of one unit under the stable id `legacy:{entity}:{card}:{ordinal}`; `PossessionChanged(entity, card, false)` retires every unit of that card the character holds (a game master taking a possession away; `ChangePossession` still decides it, so a stack granted with `GrantPossession` is taken away whole). No stored event is rewritten; the fold is the upcaster. `ChangePossession` keeps its meaning and its refusals; it is not removed.
6. **Visibility.** An item a character holds is visible to its owner and the game masters (a character nobody owns: the game masters). A dropped or recovered item is seen by everyone who sees the scene: scene changes are `Table` events (`UpdateScene`), so drops and recoveries are `Table`, and carry the item's definition and condition so a player who never saw it granted can name what lies there. A transfer is seen by the two owners and the game masters. A seat that newly controls a character receives `PossessionsDisclosed` (owner and game masters) for what it holds, except items whose visibility is `GameMastersOnly`.
7. **Drop rule.** `DropPossession` is decided on the server only. It requires: the issuer controls the holding character; the item is a held stack of that character; `0 < quantity <= held`; the package does not mark the definition `Undroppable`; the room is not paused or over. The destination is always the current scene and the event records the scene's location text. A duplicate command id returns the original outcome (pipeline receipt); a repeat under a new id is judged against the units still held. A drop that races a transfer is decided by the room's committed order: the first commits, the second finds the units gone and is refused with `AEVOR.ITEM.UNAVAILABLE`. A restricted drop is refused with `AEVOR.ITEM.RESTRICTED`.
8. **Recovery.** A game master may move units from the scene into any character's hands; a controller may recover into their own character unless the package marks the definition `RecoverByGameMasterOnly`. A unit left in the scene is not in any character's hands, so it is not in the next handoff unless recovered.

### Handoff (owner decision 4)

9. **Campaign identity.** DF-AEVOR-2026-0013 gives a campaign no entity. Its identity is `CampaignId`: the id of the room that started it. A room that was never initialized from a handoff is the root of its own campaign; a room initialized from a handoff records the handoff's campaign. A fork inherits its parent's history and campaign id but is **not** the continuing campaign (point 13).
10. **Commit.** The GM confirms in room N with `CommitHandoff(characters)`. The decider mints the `HandoffId` and records `HandoffCommitted` (game masters only): the campaign id, the source room, the room's pinned revision and, per character, the **same `EntityId`**, the name, the owning seat and its display name at that moment, and each held stack as an `ItemFact` (id, definition, quantity, condition) with its visibility. Units in the scene, retired or awaiting a ruling are not carried. Several handoffs may be committed; each is its own record. `SaveCarryOver` (a preview and record by card id) is unchanged.
11. **Create and consume once.** Creating room N+1 names the source room and handoff id and authenticates as a game master of the source room. The handoff is **one-shot**: the first room to claim it records `HandoffClaimed(handoff, target)` in the source room's log; a different target afterwards is refused (`AEVOR.HANDOFF.UNAVAILABLE`). The same request retried returns the room already claimed: the claim fixes the target room id, and room creation and initialization use command ids derived from `(handoff, target)`, so the pipeline's receipts make each step idempotent. Initialization (`InitializeFromHandoff`, host-only: the host reads the handoff from the source log, a client cannot send it) is refused once the room has been initialized, so `RoomInitializedFromHandoff` is written at most once per room. Resuming a room, recovering a seat or reconnecting reads that room's own state and never touches a handoff.
12. **What initialization does.** One event, `RoomInitializedFromHandoff` (game masters only), creates the continuing characters under their old `EntityId`s without a controller (the new room's seats are new) and places each item with its character, in the quantity, condition and visibility recorded. The GM then assigns controllers with `ChangeController`; the new owner receives `PossessionsDisclosed`. Seat ids and credentials are never carried.
13. **Isolation.** Only the room that is the continuing campaign may commit or have a handoff claimed: practice rooms, forks (a room with a lineage record, DF-AEVOR-2026-0011), experimental rooms and blind playtests are refused (`AEVOR.HANDOFF.UNAVAILABLE`). A fork's events never write to the parent's handoff and a fork cannot consume it; naming a fork as the source is refused. A fresh room created without a handoff has no items and its own campaign.
14. **A later revision drops a carried card.** The room's pinned package decides. An item whose definition the package lacks is not lost and not placed: it is recorded in the same event under `Withheld` with the reason, held as `AwaitingRuling` and reported to the game masters at initialization. The GM records a ruling with `RuleOnHeldPossession`: `RetireHeldItem reason` (out of play) or `SubstituteHeldItem(card, reason)` (a card the package defines; the item returns to its character). Both write a `RulingRecorded` and a `HeldPossessionRuled` linking the item to it. This keeps the owner's principle of a recorded GM ruling where the package leaves an interaction unresolved.

### Version 1.1.0: the handoff completes AV-042 (owner decision 17, WI-0233)

15. **Injuries, resource values and outstanding consequences join possessions in the handoff.** The pinned package names, explicitly, what happens to each: `RulesPackage.Handoff : HandoffPolicy option` with a `CarryAction` for injuries, one per resource, and consequences. `Carry` keeps it; `Reset` returns it to the package's value (an injury healed, a resource at its starting value, a consequence settled); `Expire` lets it lapse (an injury fades, a resource at its minimum, a consequence ends); `Transform` turns an injury into another named condition or carries a consequence under a heading. A resource cannot transform. Validation requires every resource to have a rule. A package with no policy carries characters and possessions only, so shipped revisions behave exactly as before; a revision that declares the policy is a new revision.
16. **Effects are their own records, so stored events keep their shape.** `CommitHandoff` records `HandoffCommitted` as before and, when the package has a policy, `HandoffEffectsRecorded` (game masters): per character the injuries (each with an identity derived from the character and the condition, so it is the same injury in every room), the resource value before and after the policy, and the outstanding consequences with their scope. The next room applies them once with the host-only `ApplyHandoffEffects` (refused from every seat, like claim and initialization) and records `HandoffEffectsApplied`: injuries as lasting conditions under their kept identity, resources given the package value once, consequences raised under their scope.
17. **Preview.** `HandoffPreview` (the handoff and its effects) is computed by the same pure function the commit uses and shown to the game master before confirming, so what is shown is what is recorded.
18. **Scope never widens.** A consequence that was private to a seat is carried as `ScopeOwnersOf` its characters and raised for the game masters in the next room; a table-wide one stays `ScopeTable`. A private consequence is deliberately **not** disclosed to the controller a later `ChangeController` assigns: the new room's seats are not the old room's, and showing it would widen what the original audience allowed. Owner confirmed (coordinator, 2026-12-01): keeping it game-master-only for a new controller is the correct reading of "preserve the scope of private consequences". A private consequence belonging to a character that is not handed on is left behind.
19. **Item controls.** The game master's client can set quantity and condition when granting (`GrantPossession`); a character's controller can recover and transfer. Recover and transfer apply the package's restrictions, check custody and availability against the ledger, and move both ends of a transfer in one event, so a contested pickup or a transfer racing a drop is decided by committed order with every unit accounted for.

## Consequences

- Possessions gain quantity, condition, stack identity and a history; every operation is checked by one conservation audit.
- The handoff is a durable record in the source room's log; the target room is initialized from a copy of what was confirmed, so editing the source room afterwards cannot change a room already started.
- A player who owns a restored character must be given control by the GM; until then only the GM sees its items.
- `StateVersion` of stored checkpoints moves to 3; older checkpoints are ignored and replayed.

## Revisit when

Items need package-defined item definitions beyond a card (their own stats or art), a restored character should be matched to a returning seat automatically, or several rooms of one campaign run at once and need to share one handoff.
