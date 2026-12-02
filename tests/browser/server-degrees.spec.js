// Degrees of success are opt-in per dice preset (AV-024, DF-AEVOR-2026-0015)
// against the real host: a plain roll shows its total and no degree; the same
// dice rolled as the package's degree preset show the degree to every seat.
import { expect, test } from "@playwright/test";
import { clickWhenReady, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

test("AV-024 a plain roll shows no degree; a degree preset roll shows its degree to the table", async ({ browser }) => {
  test.setTimeout(240_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const rolls = [];
  gm.page.on("request", (r) => r.method() === "POST" && r.url().endsWith("/commands") && rolls.push(r.postDataJSON()?.Command));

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
  await gm.page.getByRole("button", { name: "Start the session" }).click();

  // The default room is on revision 2, which offers a degree preset beside the plain dice.
  const degreeChoice = gm.page.getByRole("radio", { name: "Two d6 check, with degrees" });
  await expect(degreeChoice).toBeVisible({ timeout: 15_000 });
  await expect(gm.page.getByRole("radio", { name: "2d6", exact: true })).toBeVisible();

  // Plain 2d6: faces, modifier and total, no degree anywhere.
  await gm.page.getByRole("radio", { name: "2d6", exact: true }).check();
  await clickWhenReady(gm.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  await expect(ann.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  for (const who of [gm, ann]) await expect(who.page.locator("#section-rolls")).not.toContainText("Degree:");
  expect(JSON.stringify(rolls.at(-1))).not.toContain("Preset");

  // The degree preset: the same two dice, and now the degree, for every seat.
  await degreeChoice.check();
  await expect(gm.page.locator("#roll-preview")).toContainText("Two d6 check, with degrees");
  await clickWhenReady(gm.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(2, { timeout: 15_000 });
  await expect(ann.page.locator("#section-rolls li")).toHaveCount(2, { timeout: 15_000 });
  for (const who of [gm, ann]) {
    const newest = who.page.locator("#section-rolls li").first();
    await expect(newest).toContainText(/Degree: (Setback|Success at a cost|Full success)/);
    await expect(who.page.locator("#section-rolls li").nth(1)).not.toContainText("Degree:");
  }
  expect(JSON.stringify(rolls.at(-1))).toContain("2d6-check");
  await standingBar(gm.page, "#section-roll");

  for (const who of [gm, ann]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});
