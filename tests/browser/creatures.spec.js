// Creatures and groups (AV-038, WI-0143) on the practice table, whose
// rehearsal package defines capabilities and the conditions that suppress them.
import { expect, test } from "@playwright/test";
import { createRoom, hook, joinAs, standingBar, watch } from "./support.js";

test("AV-038 the GM adds a creature and a group; the reference shows only active capabilities and the shared pool", async ({ page }) => {
  const problems = watch(page);
  await createRoom(page);
  const section = page.locator("#section-creatures");
  await expect(section).toContainText("No creatures or groups yet.");

  await page.getByLabel("Creature name").fill("Grey wolf");
  await section.getByRole("button", { name: /^Bite/ }).click();
  await section.getByRole("button", { name: /^Pounce/ }).click();
  await expect(section.getByRole("button", { name: /^Pounce/ })).toHaveAttribute("aria-pressed", "true");
  await section.getByRole("button", { name: "Add the creature" }).click();
  const reference = section.getByRole("list", { name: "Creature reference: active capabilities only" });
  await expect(reference).toContainText("Grey wolf");
  await expect(reference.getByRole("list", { name: "Active capabilities" }).getByRole("listitem")).toHaveText([
    "Bite: Harms someone within reach. (not yet shown to the table)",
    "Pounce: Closes the distance and knocks a target down. (not yet shown to the table)"
  ]);
  await expect(reference).not.toContainText("Howl");

  // A group with a shared pool, chosen with the keyboard alone.
  await page.getByLabel("Group name").fill("Pack");
  await section.getByRole("list", { name: "Members" }).getByRole("button", { name: /^Grey wolf/ }).focus();
  await page.keyboard.press("Enter");
  await section.getByRole("button", { name: /^Share Resolve/ }).focus();
  await page.keyboard.press("Space");
  await section.getByRole("button", { name: "Form the group" }).click();
  const groups = section.getByRole("list", { name: "Groups" });
  await expect(groups).toContainText("Members: Grey wolf.");
  await expect(groups).toContainText("Shared pool: Resolve, at its starting value.");
  await expect(reference).toContainText("In the group Pack.");
  await standingBar(page, "#section-creatures");

  // The group's condition suppresses Pounce for its member; a spend from the pool shows the new balance.
  await hook(page, "rehearseGmKnocksGroupProne");
  await expect(reference).toContainText("Conditions: prone.");
  await expect(reference.getByRole("list", { name: "Active capabilities" }).getByRole("listitem")).toHaveText(["Bite: Harms someone within reach. (not yet shown to the table)"]);
  await hook(page, "rehearseGmSpendsPool");
  await expect(groups).toContainText("Shared pool: Resolve 2.");
  await expect(page.locator("#section-resources")).toContainText("Pack: Resolve");
  expect(problems).toEqual([]);
});

test("AV-038 a player with no creatures at the table sees no creature section", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  await expect(page.locator("#section-creatures")).toHaveCount(0);
  await expect(page.locator("#creature-form")).toHaveCount(0);
});

test("AV-038 the GM shows the table a capability and ends a group (DF-AEVOR-2026-0020)", async ({ page }) => {
  const problems = watch(page);
  await createRoom(page);
  const section = page.locator("#section-creatures");
  await page.getByLabel("Creature name").fill("Grey wolf");
  await section.getByRole("button", { name: /^Bite/ }).click();
  await section.getByRole("button", { name: "Add the creature" }).click();
  const reference = section.getByRole("list", { name: "Creature reference: active capabilities only" });
  // The game master holds the capability and sees it is not yet shown.
  await expect(reference).toContainText("Bite: Harms someone within reach. (not yet shown to the table)");
  const unshown = section.getByRole("list", { name: "Capabilities not yet shown to the table" });
  await unshown.getByRole("button", { name: "Show the table" }).click();
  await expect(reference).not.toContainText("not yet shown");
  await expect(section.getByRole("list", { name: "Capabilities not yet shown to the table" })).toHaveCount(0);

  await page.getByLabel("Group name").fill("Pack");
  await section.getByRole("list", { name: "Members" }).getByRole("button", { name: /^Grey wolf/ }).click();
  await section.getByRole("button", { name: "Form the group" }).click();
  const groups = section.getByRole("list", { name: "Groups" });
  await expect(groups).toContainText("Members: Grey wolf.");
  await groups.getByRole("button", { name: "End this group" }).click();
  await expect(groups).not.toContainText("Pack");
  await expect(reference).not.toContainText("In the group Pack.");
  await standingBar(page, "#section-creatures");
  expect(problems).toEqual([]);
});
