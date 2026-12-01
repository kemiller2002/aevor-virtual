// A practice table has no research controls: nothing there is recorded, so
// nothing is asked (AV-138, AV-068).
import { expect, test } from "@playwright/test";
import { createRoom, open } from "./support.js";

test("a practice table shows no research controls to a game master or a player", async ({ page }) => {
  await createRoom(page);
  await expect(page.locator("#section-history")).toBeVisible();
  await expect(page.locator("#section-research")).toHaveCount(0);
  await expect(page.locator("#section-research-gm")).toHaveCount(0);
  // A practice table is not recorded: it has no session summary either (AV-067, AV-138).
  await expect(page.locator("#section-summary")).toHaveCount(0);
  await expect(page.getByRole("button", { name: /session summary/i })).toHaveCount(0);
  await expect(page.getByRole("button", { name: /Record my choices|Withdraw all consent|I had to look up a rule/ })).toHaveCount(0);
  await open(page, "#/");
});

// Nothing at a practice table is recorded, so its ended session offers no debrief (AV-067, AV-138).
test("a practice table offers no debrief when its session ends", async ({ page }) => {
  await createRoom(page);
  await page.getByRole("button", { name: "End the session" }).click();
  await page.getByRole("button", { name: "Yes, end it" }).click();
  await expect(page.locator("#roll-reason")).toContainText("The session has ended.");
  await expect(page.locator("#debrief-form")).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Send my debrief" })).toHaveCount(0);
});
