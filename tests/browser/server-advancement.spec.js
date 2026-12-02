// Advancement choices at a real table (AV-148, owner decision 16): a player
// chooses an option of the package her character can take, a game master
// approves it, and the deck change is recorded for the next session; a game
// master also advances the other character past the rules with a reason. The
// room is pinned to the advancement demo package (the starter defines no
// advancement); the create form does not choose rules, so the spec adds the
// revision to the create request. The standing accessibility bar runs on the
// control for both people.
import { expect, test } from "@playwright/test";
import { hostUrl, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

const unexpected = (who) => who.problems.filter((p) => !p.includes("favicon") && !p.includes("422") && !p.includes("403") && !p.includes("Unprocessable") && !p.includes("Forbidden"));

test("a player chooses an advancement, the game master approves it, and a deck change waits for the next session", async ({ browser }) => {
  test.setTimeout(300_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const bo = await person(browser);

  // The create form does not choose rules: pin the room to the demo package.
  await gm.page.route("**/api/rooms", async (route) => {
    const request = route.request();
    if (request.method() !== "POST") return route.fallback();
    const body = { ...JSON.parse(request.postData() ?? "{}"), Rules: { Package: "aevor-advancement-demo", Revision: 1 } };
    const url = new URL(request.url());
    await route.fulfill({ response: await route.fetch({ url: `${hostUrl}${url.pathname}${url.search}`, postData: JSON.stringify(body) }) });
  });

  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });
  await expect(gm.page.locator("body")).toContainText("aevor-advancement-demo");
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

  // The opening deal gives every seat its personal deck, which the swap changes.
  await gm.page.getByRole("button", { name: "Deal the opening hands" }).click();
  await expect(ann.page.locator("#section-history")).toContainText("drew", { timeout: 15_000 });

  // The player's control: her own character and the option the package serves her.
  const mine = ann.page.locator("#section-advancement");
  await expect(mine).toBeVisible({ timeout: 15_000 });
  await expect(mine.locator("#advance-owner option")).toHaveCount(2);
  await mine.locator("#advance-owner").selectOption({ index: 1 });
  await mine.getByLabel("Advancement", { exact: true }).selectOption({ label: "Second wind" });
  await mine.getByLabel(/Deck change/).selectOption({ label: "Swap Provisional card 1 for Provisional card 2" });
  await standingBar(ann.page, "#section-advancement");
  await mine.getByRole("button", { name: "Advance", exact: true }).click();
  await expect(ann.page.locator("#section-history")).toContainText("asked to advance", { timeout: 15_000 });
  await expect(ann.page.locator("#advance-waiting")).toContainText("Waiting for a game master", { timeout: 15_000 });
  // Bo, whose character has nothing waiting, sees none of it.
  await expect(bo.page.locator("#section-history")).not.toContainText("asked to advance");

  // The game master decides: approve, recorded for the player and the game master.
  const decide = gm.page.locator("#advance-decide");
  await expect(decide).toBeVisible({ timeout: 15_000 });
  await decide.locator("#advance-request").selectOption({ index: 1 });
  await standingBar(gm.page, "#section-advancement");
  await decide.getByRole("button", { name: "Approve" }).click();
  await expect(ann.page.locator("#section-history")).toContainText("approved an advancement", { timeout: 15_000 });
  await expect(ann.page.locator("#section-history")).toContainText("takes effect in session 2", { timeout: 15_000 });
  await expect(ann.page.locator("#advance-waiting")).toHaveCount(0);
  await expect(bo.page.locator("#section-history")).not.toContainText("takes effect in session");

  // A game master advances Bo's character past the rules, with a reason that is recorded.
  const form = gm.page.locator("#advance-form");
  await form.locator("#advance-owner").selectOption({ label: "Second pregenerated character" });
  await form.locator("#advance-choice").selectOption({ label: "Second wind" });
  await gm.page.getByRole("button", { name: "Advance past the rules" }).click();
  await expect(gm.page.locator("#standing")).toContainText("Give a reason", { timeout: 15_000 });
  await gm.page.getByLabel(/Reason, to advance the character above/).fill("Trained off-screen.");
  await gm.page.getByRole("button", { name: "Advance past the rules" }).click();
  await expect(bo.page.locator("#section-history")).toContainText("past the rules: Trained off-screen.", { timeout: 15_000 });
  await expect(ann.page.locator("#section-history")).not.toContainText("Trained off-screen.");

  expect(unexpected(gm)).toEqual([]);
  expect(unexpected(ann)).toEqual([]);
  expect(unexpected(bo)).toEqual([]);
  await gm.context.close();
  await ann.context.close();
  await bo.context.close();
});
