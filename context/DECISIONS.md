# Aevor Virtual decisions

Material decisions use `DF-` records under `research/decisions/`. This compact
table is a navigation view, not a replacement for those records.

| Date | Decision | Status | Rationale | Record |
|---|---|---|---|---|
| 2026-11-30 | Use Praxis 3.26.0 as a measured greenfield pilot. | provisional | Test portability and operational value on a real beginning project. | Not yet promoted to a `DF-` record |
| 2026-11-30 | F# component monolith with fixed dependency directions | accepted | AV-074, AV-075 | DF-AEVOR-2026-0001 |
| 2026-11-30 | Command ids, per-room sequence at commit, ack after durable commit, cursor catch-up | accepted | AV-043, AV-045 | DF-AEVOR-2026-0002 |
| 2026-11-30 | Pilot delivery by incremental polling against the cursor | accepted | AV-076, AV-044 | DF-AEVOR-2026-0003 |
| 2026-11-30 | Server authorization and per-seat visibility projection | accepted | AV-060, AV-061 | DF-AEVOR-2026-0004 |
| 2026-11-30 | Offline snapshots via Limen and IndexedDB, no offline commits | accepted | AV-124..AV-129 | DF-AEVOR-2026-0005 |
| 2026-11-30 | Aegis at operational fault boundaries | accepted | AV-157 | DF-AEVOR-2026-0006 |
| 2026-11-30 | Strata-managed PostgreSQL event store | accepted | AV-158 | DF-AEVOR-2026-0007 |
| 2026-11-30 | Mechanics as package data; injected randomness | accepted | AV-010, AV-016, AV-077 | DF-AEVOR-2026-0008 |
| 2026-11-30 | Echelon capability adoption and deferrals | accepted | AV-152 | DF-AEVOR-2026-0009 |
| 2026-12-01 | Schema updates go through Strata; one reviewed path applies them | accepted | AV-079, AV-080, AV-158 | DF-AEVOR-2026-0022 |
