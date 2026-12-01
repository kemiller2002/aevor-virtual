// The campaign handoff against the real host (AV-042, DF-AEVOR-2026-0017): the
// game master gives a character a card, chooses it for the handoff, confirms
// it, and starts the next session from the confirmed handoff. The new room
// holds the same character with the same card, once. A player has no handoff
// control. The standing accessibility bar runs on the control.
import { expect, test } from "@playwright/test";
import { serverPerson as person, serverReady as ready, standingBar } from "./support.js";

test("a game master hands a character and its possession on to the next session", async ({ browser }) => {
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

  const possessions = gm.page.locator("#section-possessions");
  const card = (await possessions.locator("#possession-card option").nth(1).innerText()).trim();
  await possessions.getByLabel("Character", { exact: true }).selectOption({ label: "First pregenerated character" });
  await possessions.getByLabel("Card", { exact: true }).selectOption({ label: card });
  await possessions.getByRole("button", { name: "Give", exact: true }).click();
  await expect(possessions.locator("#possession-list")).toContainText(`Holds: ${card}.`, { timeout: 15_000 });

  // Only the game master has the control.
  await expect(ann.page.locator("#section-handoff")).toHaveCount(0);
  const handoff = gm.page.locator("#section-handoff");
  await expect(handoff).toBeVisible();
  await expect(handoff.locator("#handoff-preview")).toContainText("Choose the characters to carry");
  await handoff.getByRole("button", { name: /First pregenerated character: holds 1 x/ }).click();
  await expect(handoff.locator("#handoff-preview")).toContainText("Anything left in the scene is not carried");
  await standingBar(gm.page, "#section-handoff");
  await handoff.getByRole("button", { name: "Confirm the handoff" }).click();
  await expect(handoff.locator("#handoff-list")).toContainText(`First pregenerated character (1 x ${card}). Not used yet.`, { timeout: 15_000 });
  await expect(ann.page.locator("#section-history")).not.toContainText("handoff");

  // Starting the next session names the handoff; the same character holds the same card there.
  await handoff.getByLabel("Name of the next session").fill("Ferry night two");
  await handoff.getByRole("button", { name: "Start the next session" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Ferry night two" })).toBeVisible({ timeout: 20_000 });
  await expect(gm.page.locator("#section-history")).toContainText("This session continues a campaign: 1 characters and 1 items were carried in.", { timeout: 15_000 });
  await expect(gm.page.locator("#possession-list")).toContainText(`Holds: ${card}.`);
});
