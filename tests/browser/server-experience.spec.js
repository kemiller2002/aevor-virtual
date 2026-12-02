// The optional experience choice on the consent screen (AV-068, AV-072)
// against the real session host: clearly optional, kept when consent is
// renewed, and visible only to the seat that gave it.
import { expect, test } from "@playwright/test";
import { clickWhenReady, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

const unexpected = (who) => who.problems.filter((p) => !p.includes("favicon"));

test("the experience choice is optional, kept on re-consent, and never shown to another seat", async ({ browser }) => {
  test.setTimeout(240_000);
  const gm = await person(browser);
  const ann = await person(browser);

  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  await ready(ann.page, new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash);
  await ann.page.getByLabel("Your display name").fill("Ann");
  await ann.page.getByRole("button", { name: "Take a seat" }).click();
  await expect(ann.page.getByText("Ann, Player")).toBeVisible({ timeout: 15_000 });

  const mine = ann.page.locator("#section-research");
  const group = mine.getByRole("group", { name: /How familiar are you with the game/ });
  const summary = mine.locator("#consent-summary");

  // Clearly optional: named so, a way to decline, and nothing chosen for her.
  await expect(group).toBeVisible();
  await expect(group.locator("#experience-hint")).toContainText("Optional");
  await expect(group.getByRole("radio")).toHaveCount(4);
  await expect(group.getByRole("radio", { name: "I would rather not say" })).toBeChecked();
  await standingBar(ann.page, "#section-research");

  // Keyboard only: a radio group is walked with the arrow keys, and Enter-free: Record is a button.
  await group.getByRole("radio", { name: /^Newcomer/ }).focus();
  await ann.page.keyboard.press("ArrowDown");
  await expect(group.getByRole("radio", { name: /^Familiar/ })).toBeChecked();
  await ann.page.keyboard.press("ArrowDown");
  await expect(group.getByRole("radio", { name: /^Veteran/ })).toBeChecked();

  // The choice is recorded with the consent, and shown again from the record.
  await mine.getByLabel("my part in the research export, under a code and never my name").check();
  await clickWhenReady(mine.getByRole("button", { name: "Record my choices" }));
  await expect(summary).toContainText("research export", { timeout: 15_000 });
  await ann.page.reload();
  await ready(ann.page, new URL(ann.page.url()).hash);
  await expect(group.getByRole("radio", { name: /^Veteran/ })).toBeChecked({ timeout: 15_000 });

  // Renewing consent without touching the choice keeps it.
  await mine.getByLabel("my debrief").check();
  await clickWhenReady(mine.getByRole("button", { name: "Record my choices" }));
  await expect(summary).toContainText("my debrief", { timeout: 15_000 });
  await expect(group.getByRole("radio", { name: /^Veteran/ })).toBeChecked();
  await clickWhenReady(mine.getByRole("button", { name: "Withdraw all consent" }));
  await expect(summary).toContainText("agreed to share nothing", { timeout: 15_000 });
  await expect(group.getByRole("radio", { name: /^Veteran/ })).toBeChecked();

  // Declining to say clears it.
  await group.getByRole("radio", { name: "I would rather not say" }).check();
  await clickWhenReady(mine.getByRole("button", { name: "Record my choices" }));
  await expect(group.getByRole("radio", { name: "I would rather not say" })).toBeChecked({ timeout: 15_000 });
  await ann.page.reload();
  await ready(ann.page, new URL(ann.page.url()).hash);
  await expect(group.getByRole("radio", { name: "I would rather not say" })).toBeChecked({ timeout: 15_000 });

  // Privacy: the game master's own choice is their own; nothing Ann said about herself reaches that screen.
  const theirs = gm.page.locator("#section-research").getByRole("group", { name: /How familiar are you with the game/ });
  await expect(theirs.getByRole("radio", { name: "I would rather not say" })).toBeChecked();
  await expect(theirs.getByRole("radio", { name: /^Veteran/ })).not.toBeChecked();
  await expect(gm.page.locator("body")).not.toContainText("Ann's experience");

  expect(unexpected(ann)).toEqual([]);
  expect(unexpected(gm)).toEqual([]);
  await gm.context.close();
  await ann.context.close();
});
