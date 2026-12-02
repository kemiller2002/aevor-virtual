// The room's pinned rules package at a real table (AV-008, WI-0060): every
// seat reads it from the host, sees its name and version in play, and a
// player meets an encounter card's text only once the table was shown it.
import { expect, test } from "@playwright/test";
import { clickWhenReady, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

test("AV-008 the pinned package's name and version show in play, and its cards name the hand and the encounter", async ({ browser }) => {
  test.setTimeout(150_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const rulesReads = [];
  ann.page.on("response", async (r) => r.url().endsWith("/rules") && rulesReads.push(await r.json()));

  // DF-AEVOR-2026-0014: the create-room flow does not pin a revision; the server resolves its default.
  const creates = [];
  gm.page.on("request", (r) => r.method() === "POST" && r.url().endsWith("/api/rooms") && creates.push(r.postData() ?? ""));
  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  const joinHash = new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash;
  await ready(ann.page, joinHash);
  await ann.page.getByLabel("Your display name").fill("Ann");
  await ann.page.getByRole("button", { name: "Take a seat" }).click();
  await expect(ann.page.getByText("Ann, Player")).toBeVisible();

  expect(creates).toHaveLength(1);
  expect(Object.keys(JSON.parse(creates[0])).sort()).toEqual(["DisplayName", "Name"]);
  const label = "Rules: Aevor starter (provisional) (aevor-starter, revision 2)";
  for (const who of [gm, ann]) await expect(who.page.locator("#package-label")).toHaveText(label, { timeout: 15_000 });
  await standingBar(ann.page, "#screen-table > header");

  // The hand's names and texts come from the served package.
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await clickWhenReady(gm.page.getByRole("button", { name: "Deal the opening hands" }));
  await expect(ann.page.locator("#section-hand .aevor-card-button")).toHaveCount(3, { timeout: 15_000 });
  await expect(ann.page.locator("#section-hand .aevor-card-button").first()).toContainText(/Provisional card \d/);

  // Before the encounter, the player was served none of the GM's encounter deck.
  expect(rulesReads.length).toBeGreaterThan(0);
  expect(rulesReads[0].Complete).toBe(false);
  expect(rulesReads[0].Package.Cards.some((c) => c.Id.startsWith("encounter-"))).toBe(false);
  await expect(ann.page.locator("body")).not.toContainText("Placeholder encounter effect");

  // The encounter's card, once the table is shown it, is named for the player too.
  await clickWhenReady(gm.page.getByRole("button", { name: "Start the encounter" }));
  await expect(gm.page.locator("#section-encounter .aevor-card--encounter .aevor-card__name")).toHaveText(/Provisional encounter \d/, { timeout: 15_000 });
  const encounter = await gm.page.locator("#section-encounter .aevor-card--encounter .aevor-card__name").textContent();
  await expect(ann.page.locator("#section-encounter .aevor-card--encounter .aevor-card__name")).toHaveText(encounter, { timeout: 15_000 });
  const latest = rulesReads.at(-1);
  expect(latest.Package.Cards.filter((c) => c.Id.startsWith("encounter-")).map((c) => c.Name)).toEqual([encounter]);

  // The print view says which package it prints from.
  await ann.page.getByRole("link", { name: "Print view" }).click();
  await expect(ann.page.locator("#screen-print")).toContainText(label, { timeout: 15_000 });

  for (const who of [gm, ann]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});
