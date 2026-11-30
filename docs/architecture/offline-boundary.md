# Offline boundary

Decision: DF-AEVOR-2026-0005. Requirements: AV-124..AV-130, AV-048.

```text
Aevor.Engine (F#, pure decisions)  ──Limen effect request──▶  Limen kernel (TS)  ──▶  IndexedDB
          ▲                                                       │
          └────────────── typed result (Success | Failure) ◀──────┘
```

- **Who decides:** the client engine. **Who touches IndexedDB:** only the Limen kernel, through
  Limen's storage capability (the Limen store pack / `EchelonFoundry.Limen.Store` when adopted).
- **Scope:** opt-in; one store per (device, room, seat).
- **Record:** `Snapshot<View>`: schema version, the cursor, and the seat's projected view, written
  in one transaction so view and cursor never disagree (AV-124).
- **Never stored:** another seat's hand, future deck order, anything outside the seat's
  audience, live credentials in plain text.
- **Cold start offline (AV-125):** the cached application shell and pinned display assets load,
  the view is labelled offline with the last successful sync time.
- **While disconnected (AV-126):** reading and drafting only; shared actions (draw, reveal,
  spend, play) wait for reconnection, reauthorization and catch-up
  (`ClientSync.canSubmitSharedAction`). Previously submitted commands resolve by their original id.
- **Reconnect (AV-127):** reauthorize the seat, catch up from the cursor or fetch a fresh
  snapshot, reconcile, then enable play. A revoked seat's cache is deleted when the revocation
  is learned; the UI explains data already downloaded may remain until then.
- **Shared devices (AV-128):** private storage disabled, a clear-local-data control, deletion on
  seat sign-out; switching seats never shows the previous seat's hand.
- **Failure (AV-129):** unavailable, evicted, full, incompatible or corrupt storage is reported
  accurately; the server save is authoritative; a failed new checkpoint keeps the last valid one.

Owners: EQ-087 (storage semantics, reconciliation) and EQ-088 (kernel wiring, UI states).
