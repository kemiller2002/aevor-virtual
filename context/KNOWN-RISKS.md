# Aevor Virtual known risks

| Risk | Likelihood | Impact | Mitigation | Owner |
|---|---|---|---|---|
| Process overhead exceeds decision value | Medium | High | Measure time and rework; use artifact thresholds | Unassigned |
| “Communication Engineering” is treated as validated before evidence exists | Medium | High | Keep boundary claims provisional and comparative | Unassigned |
| Sensitive communication data enters repository artifacts | Medium | High | Define data classes and use synthetic fixtures until reviewed | Unassigned |
| Documentation becomes detached from implementation | Medium | High | Link decisions to tests and refresh handoffs at milestones | Unassigned |
| Baseline is selected after results are known | Medium | Medium | Register baseline and measures before the first slice | Unassigned |
| Polling misses the 2 s render target on phones (AV-044) | Medium | High | Measure in the pilot mode; push over the same cursor is the fallback (DF-AEVOR-2026-0003) | EQ-090 |
| Parallel packages collide on shared contracts | Medium | High | Contract PRs only; ownership map; foundation tests on dependency directions and traceability | EQ-090 |
| Private gameplay content leaks through diagnostics or exports | Low | High | One projection for every read path; Aegis withholds exception messages | EQ-087 |
| Communication Engineering not installed (bootstrap gap) | High | Low | Install in a session with repository access | EQ-090 |
