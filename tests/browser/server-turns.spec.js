// Turn order against the real session host (AV-037, WI-0142). The host's
// starter package uses conversational order, so a real table must look and
// play exactly as before: no turn order, no countdown, nobody waits.
import { expect, test } from "@playwright/test";
import { serverPerson as person, serverReady as ready } from "./support.js";

test("AV-037 conversational order at a real table: an encounter shows no turns and every seat acts freely", async ({ browser }) => {
  test.setTimeout(120_000);
  const gm = await person(browser);
  const ann = await person(browser);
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

  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(gm.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Start the encounter" }).click();
  await expect(ann.page.locator("#section-encounter")).toContainText("The Collapsing Gallery", { timeout: 15_000 });

  for (const who of [gm, ann]) {
    for (const id of ["#turns", "#turn-setup", "#end-turn-form", "#end-turn"]) await expect(who.page.locator(id)).toHaveCount(0);
  }
  await ann.page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(ann.page.locator("#section-rolls li")).toHaveCount(2, { timeout: 15_000 });
  await expect(ann.page.locator("#standing")).not.toContainText("turn");

  for (const who of [gm, ann]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});
