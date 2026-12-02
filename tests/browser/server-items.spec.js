// Item controls against the real host (AV-042, DF-AEVOR-2026-0017 v1.1.0): the
// game master gives a stack in a stated condition, a player gives part of it to
// another character (both ends change together), drops a unit, and the other
// player takes it from the scene. Nothing is lost and the condition is kept.
import { expect, test } from "@playwright/test";
import { serverPerson as person, serverReady as ready, standingBar } from "./support.js";

test("a stack is given in a condition, passed on, dropped and taken, unit for unit", async ({ browser }) => {
  test.setTimeout(240_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const bo = await person(browser);

  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Ferry night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Ferry night" })).toBeVisible({ timeout: 15_000 });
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

  // The game master gives three units in a stated condition.
  const possessions = gm.page.locator("#section-possessions");
  const card = (await possessions.locator("#possession-card option").nth(1).innerText()).trim();
  await possessions.getByLabel("Character", { exact: true }).selectOption({ label: "First pregenerated character" });
  await possessions.getByLabel("Card", { exact: true }).selectOption({ label: card });
  await possessions.getByLabel("How many").fill("3");
  await possessions.getByLabel("Condition (optional)").fill("worn");
  await possessions.getByRole("button", { name: "Give", exact: true }).click();
  const drop = ann.page.locator("#section-drop");
  await expect(drop.locator("#drop-item")).toContainText(`${card} x 3 (worn)`, { timeout: 15_000 });
  await standingBar(gm.page, "#section-possessions");

  // Ann gives one unit to Bo's character: both ends change together.
  await drop.getByLabel("What to drop").selectOption({ index: 1 });
  await drop.getByLabel("How many").fill("1");
  const give = ann.page.locator("#section-give");
  await give.getByLabel("Who it goes to").selectOption({ label: "Second pregenerated character" });
  await expect(give.locator("#give-summary")).toContainText(`Give 1 of ${card} from First pregenerated character to Second pregenerated character`);
  await standingBar(ann.page, "#section-give");
  await give.getByRole("button", { name: "Give it", exact: true }).click();
  await expect(bo.page.locator("#drop-item")).toContainText(`${card} x 1 (worn)`, { timeout: 15_000 });
  await expect(ann.page.locator("#drop-item")).toContainText(`${card} x 2 (worn)`, { timeout: 15_000 });

  // Ann drops one; Bo takes it from the scene.
  await ann.page.locator("#drop-item").selectOption({ index: 1 });
  await ann.page.locator("#drop-quantity").fill("1");
  await ann.page.locator("#section-drop").getByRole("button", { name: "Drop", exact: true }).click();
  await expect(bo.page.locator("#scene-item-list")).toContainText(`1 x ${card} (worn)`, { timeout: 15_000 });
  await bo.page.locator("#scene-item-list").getByRole("button", { name: "Take" }).click();
  await expect(bo.page.locator("#drop-item")).toContainText(`${card} x 2 (worn)`, { timeout: 15_000 });
  await expect(bo.page.locator("#scene-item-list")).toHaveCount(0);
});
