// A player drops a possession into the current scene (AV-042, DF-AEVOR-2026-0017)
// against the real host: the game master gives Ann a card, Ann sees a drop
// control that says where and how many before she sends it, the item leaves her
// list and lies in the scene for the whole table, and another player has no
// drop control. Keyboard only for the drop itself; the standing accessibility
// bar runs on the control like server-summary.spec.js.
import { expect, test } from "@playwright/test";
import { serverPerson as person, serverReady as ready, standingBar } from "./support.js";

test("a player drops her own possession into the scene and the table sees it", async ({ browser }) => {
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

  // Before she holds anything, Ann has no drop control; the game master gives her a card.
  await expect(ann.page.locator("#section-drop")).toHaveCount(0);
  const possessions = gm.page.locator("#section-possessions");
  const card = (await possessions.locator("#possession-card option").nth(1).innerText()).trim();
  await possessions.getByLabel("Character", { exact: true }).selectOption({ label: "First pregenerated character" });
  await possessions.getByLabel("Card", { exact: true }).selectOption({ label: card });
  await possessions.getByRole("button", { name: "Give", exact: true }).click();

  const drop = ann.page.locator("#section-drop");
  await expect(drop).toBeVisible({ timeout: 15_000 });
  await expect(bo.page.locator("#section-drop")).toHaveCount(0);
  await drop.getByLabel("What to drop").selectOption({ index: 1 });
  // The destination and the quantity are said before anything is sent.
  await expect(drop.locator("#drop-summary")).toContainText(`Drop 1 of ${card} from First pregenerated character into the current scene`);
  await standingBar(ann.page, "#section-drop");

  // Keyboard only: a quantity the character does not hold is declined in words.
  await drop.getByLabel("How many").fill("4");
  await expect(drop.locator("#drop-summary")).toContainText("You hold only 1");
  await drop.getByLabel("How many").fill("1");
  await drop.getByRole("button", { name: "Drop", exact: true }).focus();
  await ann.page.keyboard.press("Enter");

  await expect(ann.page.locator("#section-history")).toContainText(`dropped 1 x ${card} into the scene`, { timeout: 15_000 });
  await expect(bo.page.locator("#section-history")).toContainText(`dropped 1 x ${card} into the scene`, { timeout: 15_000 });
  await expect(bo.page.locator("#scene-item-list")).toContainText(`1 x ${card}`);
  await expect(ann.page.locator("#scene-item-list")).toContainText(`1 x ${card}`);
  await expect(ann.page.locator("#section-drop")).toHaveCount(0);
  await expect(gm.page.locator("#scene-item-list")).toContainText(`1 x ${card}`);
  await standingBar(bo.page, "#section-scene-items");
});
