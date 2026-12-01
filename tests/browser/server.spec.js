// The first playable milestone against the real session host: Kestrel with
// the in-memory event store (the same pipeline, access and visibility rules as
// PostgreSQL). A GM creates a room; two players join from separate browser
// contexts; they draw, roll and react; the GM pauses and resumes.
//
// The page is served by the static server and the host by Kestrel on another
// port. A deployment puts both behind one origin; here each context routes
// `/api` to the host, so the page calls the same relative URLs it always does.
import { expect, test } from "@playwright/test";
import { serverHome, watch } from "./support.js";

const host = "http://127.0.0.1:5088";

const viaHost = async (context) => {
  await context.route("**/api/**", async (route) => {
    const url = new URL(route.request().url());
    await route.fulfill({ response: await route.fetch({ url: `${host}${url.pathname}${url.search}` }) });
  });
};

const person = async (browser) => {
  const context = await browser.newContext({ colorScheme: "light" });
  await viaHost(context);
  await context.grantPermissions(["clipboard-read", "clipboard-write"]);
  const page = await context.newPage();
  return { context, page, problems: watch(page) };
};

const ready = async (page, hash) => {
  await page.goto(`${serverHome}${hash}`);
  await expect(page.locator("html")).toHaveAttribute("data-kernel", "running", { timeout: 30_000 });
};

test("a GM and two players play, pause and resume, each from their own browser", async ({ browser }) => {
  test.setTimeout(120_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const bo = await person(browser);

  // The GM creates a room and reads off the join link.
  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible();
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  const link = await gm.page.evaluate(() => navigator.clipboard.readText());
  const joinHash = new URL(link).hash;
  expect(joinHash).toMatch(/^#\/join\/.+\?invite=.+/);

  // Two players join from the link, each choosing a name.
  for (const [who, name] of [[ann, "Ann"], [bo, "Bo"]]) {
    await ready(who.page, joinHash);
    await who.page.getByLabel("Your display name").fill(name);
    await who.page.getByRole("button", { name: "Take a seat" }).click();
    await expect(who.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible();
    await expect(who.page.getByText(`${name}, Player`)).toBeVisible();
  }

  // Until the GM starts the session, play waits and says why.
  await expect(ann.page.getByRole("button", { name: "Roll", exact: true })).toHaveAttribute("aria-disabled", "true");
  await expect(ann.page.locator("#roll-reason")).toContainText("has not started");

  // The GM starts the session and deals; every seat then sees the other seats join.
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(gm.page.locator("#section-history")).toContainText("The session started.");
  await gm.page.getByRole("button", { name: "Deal the opening hands" }).click();
  await expect(ann.page.locator("#section-hand .aevor-card-button")).toHaveCount(3, { timeout: 15_000 });
  await expect(bo.page.locator("#section-hand .aevor-card-button")).toHaveCount(3, { timeout: 15_000 });

  await expect(ann.page.locator("#section-hand")).toContainText("Provisional card");

  // Each player draws: only that seat's hand grows.
  await ann.page.getByRole("button", { name: "Draw a card" }).click();
  await expect(ann.page.locator("#section-hand .aevor-card-button")).toHaveCount(4, { timeout: 15_000 });
  await expect(bo.page.locator("#section-hand .aevor-card-button")).toHaveCount(3);

  // Ann rolls in public: Bo sees it, in the same order, without doing anything.
  await ann.page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(ann.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  await expect(bo.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  const total = await ann.page.locator(".aevor-roll__total").first().textContent();
  expect(await bo.page.locator(".aevor-roll__total").first().textContent()).toBe(total);

  // The GM opens a reaction window on it; both players react; the GM closes it.
  await gm.page.getByRole("button", { name: "Open a reaction window on the latest roll" }).click();
  await expect(bo.page.locator("#section-reactions")).toContainText("Open", { timeout: 15_000 });
  await ann.page.locator("#section-reactions").getByRole("button", { name: "Pass" }).click();
  await bo.page.locator("#section-reactions").getByRole("button", { name: "Pass" }).click();
  await expect(gm.page.locator("#section-reactions")).toContainText("Ann passed", { timeout: 15_000 });
  await expect(gm.page.locator("#section-reactions")).toContainText("Bo passed", { timeout: 15_000 });
  await gm.page.locator("#section-reactions").getByRole("button", { name: "Close the window" }).click();
  await expect(bo.page.locator("#section-reactions")).toContainText("Closed", { timeout: 15_000 });

  // A GM-only roll reaches the GM and nobody else (AV-061).
  await gm.page.getByLabel("GM only").check();
  await gm.page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(2, { timeout: 15_000 });
  await expect(ann.page.locator("#section-rolls li")).toHaveCount(1);

  // The GM pauses: both players are refused with the reason, and resumes: play returns.
  await gm.page.getByRole("button", { name: "Pause the session" }).click();
  for (const who of [ann, bo]) {
    await expect(who.page.getByRole("button", { name: "Roll", exact: true })).toHaveAttribute("aria-disabled", "true", { timeout: 15_000 });
    await expect(who.page.locator("#roll-reason")).toContainText("paused");
  }
  await gm.page.getByRole("button", { name: "Resume the session" }).click();
  await expect(bo.page.locator("#roll-reason")).toHaveText("", { timeout: 15_000 });
  await expect(bo.page.getByRole("button", { name: "Roll", exact: true })).toHaveAttribute("aria-disabled", "false", { timeout: 15_000 });
  await bo.page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(ann.page.locator("#section-rolls li")).toHaveCount(2, { timeout: 15_000 });

  // A reload resumes the same seat from this device, with no invitation.
  await bo.page.reload();
  await expect(bo.page.locator("html")).toHaveAttribute("data-kernel", "running", { timeout: 30_000 });
  await expect(bo.page.getByText("Bo, Player")).toBeVisible({ timeout: 15_000 });
  await expect(bo.page.locator("#section-hand .aevor-card-button")).toHaveCount(3);

  for (const who of [gm, ann, bo]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});
