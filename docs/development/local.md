# Local development

One entry point, `./dev`, builds, runs and tests Aevor Virtual on a development machine. It is a
bash script that follows the repository's launcher convention (`praxis`/`ros`, with `.cmd`/`.ps1`
wrappers on Windows). Everything it does is also doable with the plain commands in
[README.md](../../README.md); `./dev` only fixes the order and checks the prerequisites.

## Tested on

| Platform | Status |
|---|---|
| Linux x86_64 (Ubuntu 24.04), bash 5.2, .NET SDK 10.0.115, Node 22.23, Chromium from `/opt/pw-browsers` | **Tested**: every command on this page, 2026-12-01 |
| macOS | **Not tested.** The scripts avoid bash-4-only features (no associative arrays, no `mapfile`) and use `shasum` when `sha256sum` is missing, but nobody has run them. |
| Windows | **Not tested.** `dev.cmd` / `dev.ps1` only locate `bash` (Git for Windows or WSL) and run `./dev` in it. |

## Commands

```bash
./dev doctor          # what is installed, what is missing, and the fix for each; exit 1 if anything needed is missing
./dev build           # npm ci, dotnet build App.slnx -c Release, wasm publish, tsc type-check, assemble the local site
./dev run             # the real application at http://127.0.0.1:5088/ (Ctrl-C stops it and its child)
./dev ui mock         # the real UI over the mock table at http://127.0.0.1:5089/ (lists every scenario address)
./dev ui mock reactions
./dev db plan|apply|verify   # the schema; owned by tools/dev/db.sh (see below)
./dev test            # dotnet test (CI's guards), requirements catalogue, then the whole Playwright suite
./dev test unit | browser | parity
```

A clean checkout needs nothing but the tools `./dev doctor` lists. `./dev build` installs npm
packages (`npm ci`, from `package-lock.json`), restores NuGet packages at the versions in
`Directory.Packages.props` with the SDK `global.json` pins, and runs the same build as CI
(`.github/workflows/build-and-test.yml`): warnings are errors. **It never opens a database
connection**; the schema is an explicit command.

### Local settings

The host reads `AEVOR__*` environment variables (`src/Aevor.Server/Settings.fs`). `./dev` also
reads `.env` at the repository root (git-ignored); copy [`.env.example`](../../.env.example), which
holds no credentials. The environment wins over `.env`. Values are never printed.

### `./dev run`

Starts the real host serving the page and `/api` from one origin, prints the URL and stops its
process when you press Ctrl-C. Without `AEVOR__DATABASE` it runs the real host over its in-memory
store (`Aevor:Store=memory`): the same pipeline and visibility rules, nothing kept. With
`AEVOR__DATABASE` set it uses PostgreSQL; apply the schema first with `./dev db apply`. A failed
start prints the host's own refusal (it names the setting, never a value) or the busy port.
Options: `--port N`, `--store memory|postgres`, `--no-build`.

### `./dev db`

`tools/dev/db.sh` (work item WI-0211, DF-AEVOR-2026-0022) owns `status`, `create`, `plan`, `apply` and
`verify`; `./dev db ...` hands over to it unchanged. If that file is ever absent, `./dev db` prints
"not yet available" and exits 1. `./dev test parity` applies its disposable schema with
`./dev db apply --approve <plan id>`, so it needs Strata (`strata`, pinned by `.echelon/strata.json`).

## Mock table

`./dev ui mock` starts **the real host** with `Aevor:Mock=1` over in-memory stores, serving the real
page. Nothing external is involved: no PostgreSQL, no authentication, no outside network (it listens
on loopback only). It is decided in [DF-AEVOR-2026-0021](../../research/decisions/DF-AEVOR-2026-0021--mock-mode-is-the-real-host-with-memory-stores-and-a-mock-only-layer.md).

The client, routes, components and accessibility behaviour are the ones used in play; the decider,
pipeline, projection and per-seat audiences are the real ones. A mock page shows the banner
"Mock table: scenario X, not a real session". The host refuses `Aevor:Mock` unless
`Aevor:Store=memory` and no `Aevor:Database` is set, and none of the mock addresses exist on any
other host (they answer 404).

### Scenarios

Each seats the game master (Marlowe, `gm`) and two players (Ann `p1`, Bo `p2`). Open a seat at
`http://127.0.0.1:5089/?mock=<scenario>&seat=<gm|p1|p2>`; add `&reset=1` to rebuild first. Use a
separate browser profile or private window per seat (each keeps its seat in `localStorage`).

| Scenario | State |
|---|---|
| `table` | Opening hands dealt (different private hands) and the shared encounter card out |
| `reactions` | Ann has rolled in public; a reaction window is open (card against Resolve, the GM rules) |
| `offer` | The GM has offered Ann three cards to keep one from: a pending choice for pause, disconnect, reconnect |
| `faults` | The `table` state; Ann's next commands meet a rejection, a lost acknowledgement and a delay |
| `phone` | The `reactions` state, for 320 px width, text at 200% and keyboard-only play |
| `lobby` | Seated, not started: the starting point of the parity exchange |

Scenarios are built by sending ordinary commands through the real pipeline with a fixed random
seed, so a reset restores the same hands, pile order and pending choices. If a contract change makes
the decider refuse a step, the scenario fails to build and names the step.

### Mock-only addresses

```bash
curl http://127.0.0.1:5089/api/mock/scenarios                       # list
curl http://127.0.0.1:5089/api/mock/scenarios/table/state           # authoritative truth: hands, pile order, offers
curl -X POST http://127.0.0.1:5089/api/mock/scenarios/table/reset   # discard and rebuild identically
curl -X POST http://127.0.0.1:5089/api/mock/faults -H 'content-type: application/json' \
  -d '{"Room":"mock-table","Plan":[{"Target":"events","Fault":"delay","Milliseconds":3000}]}'
curl http://127.0.0.1:5089/api/mock/faults                          # waiting and applied faults
```

Faults: `Target` is `commands` or `events`; `Fault` is `delay`, `reject` (the contract's own
rejected outcome, nothing committed) or `drop-acknowledgement` (the command commits, the answer is
dropped and the connection cut, so the device's retry under the same command id proves
idempotency, AV-019). A reset clears them and re-arms the scenario's own.

### Browser specs

`playwright.config.js` starts the mock host as a third server (`AEVOR_MOCK_PORT`, default
`AEVOR_PAGE_PORT + 1000`). The specs are `tests/browser/mock-*.spec.js` (two or three independent
contexts per test; each seat's delivered `/events` and `/snapshot` bodies are captured and checked
for the other seat's private card ids), `server-mock-off.spec.js` (the ordinary host has no mock),
and `parity.spec.js`.

### Parity

`./dev test parity` (CI: the PostgreSQL job) runs deal, play a card, start the encounter on the mock
and on the ordinary host over a disposable database `aevor_e2e_parity_<random>` that it creates, migrates with
`./dev db apply` and drops, then compares per seat the visible event lines, hand sizes, encounter
card and the delivered event kinds. Card numbers and the order seats are dealt in come from random
shuffles and seat ids and are normalised away. It needs `AEVOR_TEST_DATABASE` (a role that may
`CREATE DATABASE`) and `psql`.
