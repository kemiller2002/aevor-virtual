# Delivery and synchronization

Decision: DF-AEVOR-2026-0003. Requirements: AV-043..AV-048, AV-076, AV-096.

## Chosen for the pilot: incremental polling against the cursor

| Setting | Default | Range | Why |
|---|---|---|---|
| Foreground poll interval | 1 s | 0.5-5 s, per deployment | Keeps p95 acceptance-to-render inside 2 s (AV-044) |
| Hidden-tab interval | 10 s | 5-60 s | Phones and suspended tabs |
| Immediate poll | on visibility, on network regained, after own submission | - | Reconnect restores state before enabling play (AV-048) |
| Page size | 200 events | 1-1000 | Bounded responses |

The request is `CatchUpRequest { Cursor; Limit }`; the response is `CatchUpResponse` with the
viewer's projected events and the next cursor. `DeliveryMode` in the contracts names the mode so
configuration, not code, selects it.

## Why not push for the pilot

Polling needs no connection state on the server, survives proxies and phone suspension, and is
the same path recovery needs anyway. Push (server-sent events from the same ASP.NET Core host,
no extra framework) can be enabled later: it would announce only `(room, sequence)` and the client
would still fetch through catch-up, so the event cursor stays the single source of truth (AV-076).

## Verification

EQ-090 measures, in polling mode, the delay from server acceptance (`RecordedAt`) to render on
every foreground device with one GM and six players, and records network conditions and the
worst delay (AV-044). If p95 exceeds 2 s, the revisit condition of DF-AEVOR-2026-0003 applies.

## Client states (src/engine/ClientSync.fs)

- `submitted` marks a command Pending; `answered` records Confirmed or Refused.
- `disconnected` turns Pending into Unknown; `canSubmitSharedAction` stays false until connected
  and every Unknown is resolved.
- `applyCatchUp` confirms Unknown or Pending submissions when their events arrive.

Persistent disconnection and unresolved actions get a persistent status in the UI (AV-096).
