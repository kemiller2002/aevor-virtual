// Turn order and creatures against the real session host (AV-037, AV-038;
// WI-0142, WI-0143). The host's starter package uses conversational order, so
// a real table must look and play exactly as before: no turn order, nobody waits.
import { expect, test } from "@playwright/test";
import { clickWhenReady, serverPerson as person, serverReady as ready } from "./support.js";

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
  await clickWhenReady(gm.page.getByRole("button", { name: "Start the encounter" }));
  await expect(ann.page.locator("#section-encounter")).toContainText("The Collapsing Gallery", { timeout: 15_000 });

  for (const who of [gm, ann]) {
    for (const id of ["#turns", "#turn-setup", "#end-turn-form", "#end-turn"]) await expect(who.page.locator(id)).toHaveCount(0);
  }
  await clickWhenReady(ann.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  await clickWhenReady(gm.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(ann.page.locator("#section-rolls li")).toHaveCount(2, { timeout: 15_000 });
  await expect(ann.page.locator("#standing")).not.toContainText("turn");

  for (const who of [gm, ann]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});

test("AV-038 at a real table every seat sees the GM's creature and group, and a spend from the shared pool changes the group's balance", async ({ browser }) => {
  test.setTimeout(180_000);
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
    await expect(who.page.getByText(`${name}, Player`)).toBeVisible();
  }
  const scenario = gm.page.locator("#section-scenario");
  for (const [character, name] of [["First pregenerated character", "Ann"], ["Second pregenerated character", "Bo"]]) {
    await scenario.getByRole("button", { name: `${character}: ${name}` }).click();
  }
  await scenario.getByRole("button", { name: "Launch the scenario" }).click();
  await expect(gm.page.locator("#scenario-launched")).toContainText("Starter scenario", { timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(gm.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });

  // The starter package defines no capabilities: a creature with none, shown as such to every seat.
  const section = gm.page.locator("#section-creatures");
  await gm.page.getByLabel("Creature name").fill("Grey wolf");
  await clickWhenReady(section.getByRole("button", { name: "Add the creature" }));
  for (const who of [gm, ann, bo]) {
    await expect(who.page.locator("#section-creatures")).toContainText("Grey wolf", { timeout: 15_000 });
    await expect(who.page.locator("#section-creatures")).toContainText("No capability is active now.");
  }
  await expect(ann.page.locator("#creature-form")).toHaveCount(0);

  // The GM groups the two player characters, sharing Resolve.
  const members = section.getByRole("list", { name: "Members" });
  await expect(members.getByRole("button")).toHaveCount(3, { timeout: 15_000 });
  await gm.page.getByLabel("Group name").fill("The party");
  for (const button of await members.getByRole("button").all()) {
    if (!(await button.innerText()).startsWith("Grey wolf")) await button.click();
  }
  await section.getByRole("button", { name: /^Share Resolve/ }).click();
  await clickWhenReady(section.getByRole("button", { name: "Form the group" }));
  for (const who of [gm, ann, bo]) {
    await expect(who.page.getByRole("list", { name: "Groups" })).toContainText("Shared pool: Resolve, at its starting value.", { timeout: 15_000 });
  }

  // Ann spends Resolve in a reaction window: it comes from the pool, and every seat sees the group's balance.
  await clickWhenReady(gm.page.getByRole("button", { name: "Deal the opening hands" }));
  await clickWhenReady(bo.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  await clickWhenReady(gm.page.getByRole("button", { name: "Open a reaction window on the latest roll" }));
  await expect(ann.page.getByRole("button", { name: "Spend 1 Resolve" })).toBeVisible({ timeout: 15_000 });
  await clickWhenReady(ann.page.getByRole("button", { name: "Spend 1 Resolve" }));
  await clickWhenReady(bo.page.locator("#section-reactions").getByRole("button", { name: "Pass" }));
  // The spend is settled when the window is resolved.
  const windows = gm.page.locator("#section-reactions");
  await expect(windows).toContainText("Bo passed", { timeout: 15_000 });
  await clickWhenReady(windows.getByRole("button", { name: "Close the window" }));
  await clickWhenReady(windows.getByRole("button", { name: "Mark it resolved" }));
  for (const who of [gm, ann, bo]) {
    await expect(who.page.getByRole("list", { name: "Groups" })).toContainText("Shared pool: Resolve 2.", { timeout: 15_000 });
    await expect(who.page.locator("#section-resources")).toContainText("The party: Resolve");
  }

  for (const who of [gm, ann, bo]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});
