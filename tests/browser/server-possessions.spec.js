// The game master's possession control (AV-042) and advancement control
// (AV-148) against the real host: a game master gives a character a card of the
// pinned package, only its owner (and the game master) reads it in the
// history, and the game master takes it away. The starter package defines no
// advancements, so the advancement control says so. Each part runs the
// standing accessibility bar like server-summary.spec.js.
import { expect, test } from "@playwright/test";
import { createRoom, open, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

const unexpected = (who) => who.problems.filter((p) => !p.includes("favicon") && !p.includes("422") && !p.includes("403") && !p.includes("Unprocessable") && !p.includes("Forbidden"));

test("a game master gives and takes a possession; only its owner sees it", async ({ browser }) => {
  test.setTimeout(240_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const bo = await person(browser);

  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  const joinHash = new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash;
  for (const [who, name] of [[ann, "Ann"], [bo, "Bo"]]) {
    await ready(who.page, joinHash);
    await who.page.getByLabel("Your display name").fill(name);
    await who.page.getByRole("button", { name: "Take a seat" }).click();
    await expect(who.page.getByText(`${name}, Player`)).toBeVisible({ timeout: 15_000 });
  }
  const scenario = gm.page.locator("#section-scenario");
  for (const [character, name] of [["First pregenerated character", "Ann"], ["Second pregenerated character", "Bo"]]) {
    await scenario.getByRole("button", { name: `${character}: ${name}` }).click();
  }
  await scenario.getByRole("button", { name: "Launch the scenario" }).click();
  await expect(gm.page.locator("#scenario-launched")).toContainText("Starter scenario", { timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(ann.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });

  // Who has the controls: the game master only.
  const possessions = gm.page.locator("#section-possessions");
  await expect(possessions).toBeVisible({ timeout: 15_000 });
  await expect(ann.page.locator("#section-possessions")).toHaveCount(0);
  await expect(ann.page.locator("#section-advancement")).toHaveCount(0);
  await expect(bo.page.getByRole("button", { name: "Give", exact: true })).toHaveCount(0);

  // The GM picks a character and a card of the pinned package, then gives it.
  const card = await possessions.locator("#possession-card option").nth(1).innerText();
  expect(card.trim()).not.toBe("");
  await possessions.getByLabel("Character", { exact: true }).selectOption({ label: "First pregenerated character" });
  await possessions.getByLabel("Card", { exact: true }).selectOption({ label: card });
  await possessions.getByRole("button", { name: "Give", exact: true }).click();
  await expect(ann.page.locator("#section-history")).toContainText(`First pregenerated character now has ${card}.`, { timeout: 15_000 });
  await expect(gm.page.locator("#section-history")).toContainText(`First pregenerated character now has ${card}.`, { timeout: 15_000 });
  await expect(possessions.locator("#possession-list")).toContainText(`Holds: ${card}.`);
  await expect(ann.page.locator("#possession-list")).toContainText(`Holds: ${card}.`);
  await standingBar(gm.page, "#section-possessions");

  // Another player's screen holds nothing of it.
  await expect(bo.page.locator("body")).not.toContainText("now has");
  await expect(bo.page.locator("#section-possessions")).toHaveCount(0);

  // A second gift of the same card is declined with the host's own reason.
  await possessions.getByRole("button", { name: "Give", exact: true }).click();
  await expect(gm.page.locator("#standing")).toContainText("already has that possession", { timeout: 15_000 });

  // Keyboard only: take it away with Enter on the focused button.
  await possessions.getByRole("button", { name: "Take away" }).focus();
  await gm.page.keyboard.press("Enter");
  await expect(ann.page.locator("#section-history")).toContainText(`First pregenerated character no longer has ${card}.`, { timeout: 15_000 });
  await expect(possessions.locator("#possession-list")).toContainText("Holds nothing the table has recorded.");
  await expect(ann.page.locator("#section-possessions")).toHaveCount(0);
  await expect(bo.page.locator("body")).not.toContainText("no longer has");

  // The starter package defines no advancements: the control says so plainly.
  const advancement = gm.page.locator("#section-advancement");
  await expect(advancement.locator("#no-advancements")).toContainText("defines no advancements");
  await expect(advancement.getByRole("button", { name: "Advance" })).toHaveCount(0);
  await standingBar(gm.page, "#section-advancement");

  expect(unexpected(gm)).toEqual([]);
  expect(unexpected(ann)).toEqual([]);
  expect(unexpected(bo)).toEqual([]);
  await gm.context.close();
  await ann.context.close();
  await bo.context.close();
});

test("a practice table has neither the possession nor the advancement control", async ({ page }) => {
  await createRoom(page);
  await expect(page.locator("#section-history")).toBeVisible();
  await expect(page.locator("#section-possessions")).toHaveCount(0);
  await expect(page.locator("#section-advancement")).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Take away" })).toHaveCount(0);
  await open(page, "#/");
});
