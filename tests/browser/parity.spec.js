// Does the mock still represent the application? (WI-0210, DF-AEVOR-2026-0021)
//
// One short exchange (deal, play a card, reveal) runs twice: against the mock
// table, and against the ordinary host over a disposable PostgreSQL database
// that this spec creates and drops. Per seat, what the player sees and which
// kinds of event the host delivered must be the same.
//
// Needs AEVOR_TEST_DATABASE (a role that may CREATE DATABASE), psql and the
// built host; `./dev test parity` sets AEVOR_PARITY=1, which adds this project.
import { execFileSync, spawn } from "node:child_process";
import { createServer } from "node:net";
import { expect, test } from "@playwright/test";
import { capture, mockOrigin, mockSeat } from "./mock-support.js";

const connection = Object.fromEntries(
  (process.env.AEVOR_TEST_DATABASE ?? "").split(";").filter(Boolean).map((part) => [part.slice(0, part.indexOf("=")).trim(), part.slice(part.indexOf("=") + 1).trim()])
);
const database = `aevor_e2e_parity_${Math.random().toString(16).slice(2, 10)}`;
const pg = (name) => ({
  ...process.env,
  PGHOST: connection.Host ?? "localhost",
  PGPORT: connection.Port ?? "5432",
  PGUSER: connection.Username,
  PGPASSWORD: connection.Password ?? "",
  PGDATABASE: name
});
const psql = (name, sql) => execFileSync("psql", ["-X", "-q", "-At", "-v", "ON_ERROR_STOP=1", "-c", sql], { env: pg(name), stdio: "pipe" });
const freePort = () =>
  new Promise((resolve) => {
    const server = createServer().listen(0, "127.0.0.1", () => {
      const { port } = server.address();
      server.close(() => resolve(port));
    });
  });

let host;
let base;

test.beforeAll(async () => {
  test.setTimeout(240_000);
  expect(connection.Host, "AEVOR_TEST_DATABASE names the PostgreSQL server").toBeTruthy();
  psql(connection.Database ?? "postgres", `CREATE DATABASE ${database}`);
  // The schema the supported way: `./dev db apply`, which is deploy/migrate.sh and Strata. A fresh database
  // needs its plan approved, so the plan id is read first (as deploy/e2e.sh and the upgrade rehearsal do).
  // The name matches the disposable pattern tools/dev/db.sh accepts (aevor_e2e_*).
  const env = { ...pg(database), AEVOR_DEV_DB: database };
  const plan = execFileSync("bash", ["-c", 'source deploy/lib.sh; strata_plan_id'], { env, stdio: "pipe" }).toString().trim();
  execFileSync("./dev", ["db", "apply", "--approve", plan], { env, stdio: "pipe" });
  const port = await freePort();
  base = `http://127.0.0.1:${port}`;
  const url = `Host=${connection.Host ?? "localhost"};Port=${connection.Port ?? "5432"};Username=${connection.Username};Password=${connection.Password ?? ""};Database=${database}`;
  host = spawn("dotnet", ["src/Aevor.Server/bin/Release/net10.0/Aevor.Server.dll"], {
    stdio: "ignore",
    env: { ...process.env, ASPNETCORE_URLS: base, AEVOR__DATABASE: url, Aevor__Store: "", Aevor__Mock: "", Aevor__Site__Root: process.cwd(), DOTNET_NOLOGO: "1" }
  });
  for (let i = 0; ; i += 1) {
    try {
      if ((await fetch(`${base}/health/ready`)).ok) break;
    } catch {
      // not up yet
    }
    if (i > 90) throw new Error("the PostgreSQL-backed host never became ready");
    await new Promise((r) => setTimeout(r, 1000));
  }
});

test.afterAll(() => {
  host?.kill("SIGTERM");
  try {
    psql(connection.Database ?? "postgres", `DROP DATABASE IF EXISTS ${database} WITH (FORCE)`);
  } catch (error) {
    console.error(`could not drop ${database}: ${error.message}`);
  }
});

/** The ordinary host: the GM creates the room, the players join from its link. */
const realTable = async (browser) => {
  // A deal visits seats in seat-id order (src/Aevor.Rules/DrawRules.fs:115, `sortBy _.Seat`). The mock's ids are fixed (Ann before Bo, who also joined in that
  // order); the real host's are random. Open the room again until its two players' ids sort as they joined,
  // so both tables deal in the same order and the delivered events can be compared in full. Bounded: each try
  // succeeds with probability 1/2, so twenty misses (1 in a million) would mean a real defect, not luck.
  for (let attempt = 1; attempt <= 20; attempt += 1) {
    const table = await realTableOnce(browser);
    if (table.a.seat < table.b.seat) return table;
    for (const who of [table.gm, table.a, table.b]) await who.context.close();
  }
  throw new Error("the real host created twenty rooms whose seat ids sorted against their join order; seat ids should be random, so this is a defect, not bad luck");
};

const realTableOnce = async (browser) => {
  const person = async () => {
    const context = await browser.newContext({ colorScheme: "light" });
    await context.grantPermissions(["clipboard-read", "clipboard-write"], { origin: base });
    return { context, page: await context.newPage(), deliveries: capture(context) };
  };
  const ready = async (who, hash) => {
    await who.page.goto(`${base}/src/kernel/index.html${hash}`);
    await expect(who.page.locator("html")).toHaveAttribute("data-kernel", "running", { timeout: 30_000 });
  };
  const gm = await person();
  await ready(gm, "#/create");
  await gm.page.getByLabel("Session name").fill("Parity table");
  await gm.page.getByLabel("Your display name").fill("Marlowe");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Parity table" })).toBeVisible();
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  const hash = new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash;
  const players = [];
  for (const name of ["Ann", "Bo"]) {
    const who = await person();
    await ready(who, hash);
    await who.page.getByLabel("Your display name").fill(name);
    await who.page.getByRole("button", { name: "Take a seat" }).click();
    await expect(who.page.getByRole("heading", { level: 1, name: "Parity table" })).toBeVisible();
    who.name = name;
    who.seat = await who.page.evaluate(() => Object.entries(localStorage).find(([key]) => key.startsWith("aevor.seat."))[1].split("|")[0]);
    players.push(who);
  }
  return { gm, a: players[0], b: players[1], names: [players[0].name, players[1].name] };
};

const mockTable = async (browser, request) => {
  expect((await request.post(`${mockOrigin}/api/mock/scenarios/lobby/reset`)).status()).toBe(200);
  return { gm: await mockSeat(browser, "lobby", "gm"), a: await mockSeat(browser, "lobby", "p1"), b: await mockSeat(browser, "lobby", "p2"), names: ["Ann", "Bo"] };
};

/** Deal, play a card, reveal; then what each seat sees and was delivered. */
const exchange = async ({ gm, a: ann, b: bo, names }) => {
  const hand = (who) => who.page.locator("#section-hand .aevor-card-button");
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(gm.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Deal the opening hands" }).click();
  await expect(hand(ann)).toHaveCount(3, { timeout: 15_000 });
  await expect(hand(bo)).toHaveCount(3, { timeout: 15_000 });
  await hand(ann).first().click();
  await ann.page.getByRole("button", { name: "Play this card" }).click();
  await expect(hand(ann)).toHaveCount(2, { timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Start the encounter" }).click();
  for (const who of [gm, ann, bo]) {
    await expect(who.page.locator("#section-history")).toContainText("started the encounter", { timeout: 15_000 });
    await expect(who.page.locator("#section-encounter")).toContainText("Encounter card", { timeout: 15_000 });
  }
  await expect(bo.page.locator("#section-history")).toContainText(`${names[0]} played`, { timeout: 15_000 });

  const seen = {};
  for (const [name, who] of Object.entries({ gm, first: ann, second: bo })) {
    // Card numbers come from a shuffle and are not the application's meaning; the order of the lines is.
    const lines = (await who.page.locator("#section-history").innerText())
      .split("\n")
      .map((l) => l.trim().replaceAll(names[0], "First").replaceAll(names[1], "Second").replace(/(Provisional (?:card|encounter) )\d+/g, "$1N").replace(/(Placeholder (?:encounter )?effect )\d+/g, "$1N"))
      .filter((l) => l !== "" && !l.startsWith("Room "));
    const sequences = new Map();
    for (const d of who.deliveries.filter((x) => /\/events\?/.test(x.url) && x.status === 200)) {
      for (const e of JSON.parse(d.body).Events) sequences.set(e.Sequence, e.Event?.kind ?? "(withheld)");
    }
    seen[name] = {
      lines,
      hand: await hand(who).count(),
      encounter: (await who.page.locator("#section-encounter .aevor-card--encounter .aevor-card__type").innerText()).trim(),
      kinds: [...sequences.entries()].sort((a, b) => a[0] - b[0]).map(([, kind]) => kind)
    };
  }
  return seen;
};

test("the same exchange gives each seat the same visible result and event kinds on the mock and on PostgreSQL", async ({ browser, request }) => {
  test.setTimeout(240_000);
  const mock = await mockTable(browser, request);
  await expect(mock.gm.page.locator("#mock-banner")).toBeVisible();
  const onMock = await exchange(mock);
  const real = await realTable(browser);
  await expect(real.gm.page.locator("#mock-banner")).toHaveCount(0);
  const onReal = await exchange(real);

  for (const seat of ["gm", "first", "second"]) {
    expect(onMock[seat].hand, `${seat} hand`).toBe(onReal[seat].hand);
    expect(onMock[seat].encounter, `${seat} encounter`).toBe(onReal[seat].encounter);
    expect(onMock[seat].lines, `${seat} visible events`).toEqual(onReal[seat].lines);
    expect(onMock[seat].kinds, `${seat} delivered event kinds, in order`).toEqual(onReal[seat].kinds);
  }
  // A seat's private deals are its own: the players saw fewer events than the GM.
  expect(onReal.first.kinds.length).toBeLessThanOrEqual(onReal.gm.kinds.length);
  for (const who of [mock.gm, mock.a, mock.b, real.gm, real.a, real.b]) await who.context.close();
});
