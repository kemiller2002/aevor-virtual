// Reaction windows (AV-131..AV-133) and the scene (AV-144) against the real session host (EQ-090): the
// same flows table-extras.spec.js drives on the practice table, here with a GM
// and two players in separate browser contexts, so every result has crossed
// the host's pipeline, its visibility rules and each seat's catch-up.
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { expect, test } from "@playwright/test";
import { clickWhenReady, createRoom, serverPerson as person, serverReady as ready } from "./support.js";

const axeSource = readFileSync(createRequire(import.meta.url).resolve("axe-core/axe.min.js"), "utf8");

/**
 * The GM's device launches the starter scenario from the table's own control
 * (AV-137): one seat for each pregenerated character, then Launch.
 */
const launchStarterScenario = async (gm, assignments) => {
  const scenario = gm.locator("#section-scenario");
  for (const [character, name] of assignments) await scenario.getByRole("button", { name: `${character}: ${name}` }).click();
  await scenario.getByRole("button", { name: "Launch the scenario" }).click();
  await expect(gm.locator("#scenario-launched")).toContainText("Starter scenario", { timeout: 15_000 });
  await expect(scenario).toHaveCount(0);
};

/**
 * The Resolve row of the character Ann controls (the scenario's first slot). The
 * launch leaves it at its starting 3, so it has no row yet, and sets the second
 * character's to 2 ("Down 1 from 3."); a spend is proved only by this row
 * appearing with its value and its change together.
 */
const annsResolve = (page) => page.locator("#section-resources li").filter({ hasText: "First pregenerated character: Resolve" });
const expectResolve = async (page, value, change) => {
  const row = annsResolve(page);
  await expect(row.locator(".aevor-resource__value")).toHaveText(value, { timeout: 15_000 });
  await expect(row).toContainText(change);
};

test("a GM and two players change the scene and react to a roll through the real host", async ({ browser }) => {
  test.setTimeout(180_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const bo = await person(browser);

  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible();
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  const joinHash = new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash;

  for (const [who, name] of [[ann, "Ann"], [bo, "Bo"]]) {
    await ready(who.page, joinHash);
    await who.page.getByLabel("Your display name").fill(name);
    await who.page.getByRole("button", { name: "Take a seat" }).click();
    await expect(who.page.getByText(`${name}, Player`)).toBeVisible();
  }

  await launchStarterScenario(gm.page, [["First pregenerated character", "Ann"], ["Second pregenerated character", "Bo"]]);

  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(gm.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });
  await clickWhenReady(gm.page.getByRole("button", { name: "Deal the opening hands" }));
  await expect(ann.page.locator("#section-hand .aevor-card-button")).toHaveCount(3, { timeout: 15_000 });
  await expect(bo.page.locator("#section-hand .aevor-card-button")).toHaveCount(3, { timeout: 15_000 });

  // The launched scenario's handout and GM notes never reach a player's device (AV-142).
  for (const who of [ann, bo]) {
    await expect(who.page.locator("#section-handouts")).toHaveCount(0);
    for (const secret of ["Placeholder front of the telegram.", "Placeholder back of the telegram.", "Placeholder game master notes."]) {
      await expect(who.page.locator("body")).not.toContainText(secret);
    }
  }

  // Handouts (AV-142, AV-143, WI-0070): the host tells the GM the portions it could
  // reveal, and nobody else. The GM reveals the front to Ann only.
  const handouts = gm.page.locator("#section-handouts");
  await expect(handouts).toContainText("Placeholder front of the telegram.", { timeout: 15_000 });
  await expect(handouts).toContainText("Placeholder back of the telegram.");
  await handouts.getByRole("radio", { name: "Ann only" }).check();
  await clickWhenReady(handouts.locator("li").first().getByRole("button", { name: "Reveal this portion" }));
  await expect(handouts.locator("li").first()).toContainText("Revealed", { timeout: 15_000 });
  const annHandouts = ann.page.locator("#section-handouts");
  await expect(annHandouts).toContainText("Placeholder front of the telegram.", { timeout: 15_000 });
  await expect(annHandouts).not.toContainText("Placeholder back of the telegram.");
  await expect(annHandouts.locator(".aevor-audience")).toHaveAttribute("data-audience", "personal");
  // Bo was not named: nothing of the handout, and none of the GM's notes, reached his device.
  await expect(bo.page.locator("#section-handouts")).toHaveCount(0);
  for (const secret of ["Placeholder front of the telegram.", "Placeholder back of the telegram.", "Placeholder game master notes."]) {
    await expect(bo.page.locator("body")).not.toContainText(secret);
  }
  await expect(ann.page.locator("body")).not.toContainText("Placeholder game master notes.");

  // The scene (AV-144): the GM changes two parts in one action; both players see them.
  await gm.page.getByLabel("Location").fill("The east stair");
  // Typed text survives the next poll's projection before it is sent (AV-057).
  await gm.page.waitForTimeout(2_500);
  await expect(gm.page.getByLabel("Location")).toHaveValue("The east stair");
  await gm.page.getByLabel("The pressure").fill("The third bell is close");
  await clickWhenReady(gm.page.getByRole("button", { name: "Update the scene" }));
  for (const who of [ann, bo]) {
    await expect(who.page.locator("#section-scene")).toContainText("The east stair", { timeout: 15_000 });
    await expect(who.page.locator("#section-scene")).toContainText("The third bell is close");
  }

  // Offers (AV-116, WI-0071): the starter package's GM offer rule lets the GM offer Bo
  // three cards to keep one; the offered cards are Bo's to see, not Ann's.
  await clickWhenReady(gm.page.locator("#group-seats li", { hasText: "Bo" }).getByRole("button", { name: "Offer cards" }));
  const offer = bo.page.locator("#section-offer");
  await expect(offer).toContainText("Choose 1 of 3 cards to keep.", { timeout: 15_000 });
  await expect(ann.page.locator("#section-offer")).toHaveCount(0);
  await offer.locator(".aevor-card-button").first().click();
  await clickWhenReady(offer.getByRole("button", { name: "Keep the chosen cards" }));
  await expect(bo.page.locator("#section-offer")).toHaveCount(0, { timeout: 15_000 });
  await expect(bo.page.locator("#section-hand .aevor-card-button")).toHaveCount(4, { timeout: 15_000 });
  await expect(ann.page.locator("#section-hand .aevor-card-button")).toHaveCount(3);

  // A reaction window (AV-131..AV-133): on Bo's roll, Ann plays a card and
  // Bo passes; every intention survives; the GM closes and
  // settles it, and the closed window offers no more reactions.
  await clickWhenReady(bo.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  await clickWhenReady(gm.page.getByRole("button", { name: "Open a reaction window on the latest roll" }));
  const annWindow = ann.page.locator("#section-reactions");
  await expect(annWindow).toContainText("Open", { timeout: 15_000 });
  await ann.page.locator("#section-hand .aevor-card-button").first().click();
  await clickWhenReady(annWindow.getByRole("button", { name: "React with the card you are inspecting" }));
  await expect(annWindow).toContainText("Ann played", { timeout: 15_000 });
  await clickWhenReady(bo.page.locator("#section-reactions").getByRole("button", { name: "Pass" }));
  const gmWindow = gm.page.locator("#section-reactions");
  for (const text of ["Ann played", "Bo passed"]) {
    await expect(gmWindow).toContainText(text, { timeout: 15_000 });
  }
  await clickWhenReady(gmWindow.getByRole("button", { name: "Close the window" }));
  await expect(bo.page.locator("#section-reactions")).toContainText("Closed", { timeout: 15_000 });
  await expect(bo.page.locator("#section-reactions").getByRole("button", { name: "Pass" })).toHaveCount(0);
  await clickWhenReady(gmWindow.getByRole("button", { name: "Mark it resolved" }));
  await expect(ann.page.locator("#section-history")).toContainText("The reaction window was resolved.", { timeout: 15_000 });

  // Spending Resolve (AV-131, WI-0072), in a second window on Bo's next roll. It is
  // the only intention besides a pass: this package declares no priority, so the
  // host asks for a ruling when intentions compete (the next spec closes a window
  // with one). The spend names the character Ann controls and the
  // package's resource id, and every seat sees the balance change.
  // Bo acts only once his own table has caught up: Ann seeing the window resolved says nothing
  // about Bo's poll, and a roll clicked while he is still catching up is declined ("Actions
  // return in a moment"), which is the documented behaviour, not a lost click.
  await expect(bo.page.locator("#section-history")).toContainText("The reaction window was resolved.", { timeout: 15_000 });
  await expect(bo.page.locator("#roll-reason")).toHaveText("", { timeout: 15_000 });
  await clickWhenReady(bo.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(2, { timeout: 15_000 });
  await clickWhenReady(gm.page.getByRole("button", { name: "Open a reaction window on the latest roll" }));
  await expect(ann.page.getByRole("button", { name: "Spend 1 Resolve" })).toBeVisible({ timeout: 15_000 });
  for (const who of [ann, bo]) await expect(annsResolve(who.page)).toHaveCount(0);
  await clickWhenReady(ann.page.getByRole("button", { name: "Spend 1 Resolve" }));
  await expect(gm.page.locator("#section-history")).toContainText("Ann spent 1 Resolve.", { timeout: 15_000 });
  await clickWhenReady(bo.page.getByRole("button", { name: "Pass" }));
  await clickWhenReady(gm.page.getByRole("button", { name: "Close the window" }));
  await clickWhenReady(gm.page.getByRole("button", { name: "Mark it resolved" }));
  await expect(bo.page.locator("#section-history li").filter({ hasText: "The reaction window was resolved." })).toHaveCount(2, { timeout: 15_000 });
  // The spend is settled when the window is resolved: only it moves Ann's row from 3 to 2.
  for (const who of [gm, ann, bo]) await expectResolve(who.page, "2", "Down 1 from 3.");

  for (const who of [gm, ann, bo]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});

test("the scenario control is the game master's, explains what it needs and refuses an incomplete launch (AV-137)", async ({ browser, page }) => {
  test.setTimeout(120_000);
  const gm = await person(browser);
  const ann = await person(browser);
  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible();
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  const joinHash = new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash;
  await ready(ann.page, joinHash);
  await ann.page.getByLabel("Your display name").fill("Ann");
  await ann.page.getByRole("button", { name: "Take a seat" }).click();
  await expect(ann.page.getByText("Ann, Player")).toBeVisible();

  // Two characters, one player: the control says so, and a launch with no choice is declined in words.
  const scenario = gm.page.locator("#section-scenario");
  await expect(scenario).toContainText("2 players are needed", { timeout: 15_000 });
  await scenario.getByRole("button", { name: "First pregenerated character: Ann" }).click();
  await expect(scenario.getByRole("button", { name: "First pregenerated character: Ann" })).toHaveAttribute("aria-pressed", "true");
  await scenario.getByRole("button", { name: "Launch the scenario" }).click();
  await expect(gm.page.locator("#standing")).toContainText("Choose a seat for: Second pregenerated character.");
  await expect(scenario).toHaveCount(1);

  // The standing bar for the control: WCAG 2.2 AA (axe), 44 px targets, 320 px wide at 200% text, forced colours.
  await gm.page.addScriptTag({ content: axeSource });
  const found = await gm.page.evaluate(async () => {
    // eslint-disable-next-line no-undef
    const result = await axe.run(document.querySelector("#section-scenario"), { runOnly: { type: "tag", values: ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"] } });
    return result.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`);
  });
  expect(found).toEqual([]);
  await gm.page.emulateMedia({ forcedColors: "active", reducedMotion: "reduce" });
  await gm.page.setViewportSize({ width: 320, height: 640 });
  await gm.page.addStyleTag({ content: "html { font-size: 200% !important; }" });
  for (const button of await scenario.getByRole("button").all()) {
    const box = await button.boundingBox();
    expect(box.height, await button.innerText()).toBeGreaterThanOrEqual(44);
    expect(box.x, "starts inside the page").toBeGreaterThanOrEqual(0);
    expect(box.x + box.width, "ends inside the page").toBeLessThanOrEqual(320.5);
  }
  expect(await gm.page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);

  // The control belongs to the game master: a player never sees it, and the practice table has none.
  await expect(ann.page.locator("#section-scenario")).toHaveCount(0);
  await createRoom(page, "Rehearsal");
  await expect(page.locator("#section-scenario")).toHaveCount(0);

  for (const who of [gm, ann]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});

test("the GM closes a window with a ruling when intentions compete, and it can then be resolved (AV-132)", async ({ browser }) => {
  test.setTimeout(150_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const bo = await person(browser);
  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible();
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  const joinHash = new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash;
  for (const [who, name] of [[ann, "Ann"], [bo, "Bo"]]) {
    await ready(who.page, joinHash);
    await who.page.getByLabel("Your display name").fill(name);
    await who.page.getByRole("button", { name: "Take a seat" }).click();
    await expect(who.page.getByText(`${name}, Player`)).toBeVisible();
  }
  await launchStarterScenario(gm.page, [["First pregenerated character", "Ann"], ["Second pregenerated character", "Bo"]]);
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(gm.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });
  await clickWhenReady(gm.page.getByRole("button", { name: "Deal the opening hands" }));
  await expect(ann.page.locator("#section-hand .aevor-card-button")).toHaveCount(3, { timeout: 15_000 });

  await clickWhenReady(bo.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  await clickWhenReady(gm.page.getByRole("button", { name: "Open a reaction window on the latest roll" }));
  await expect(ann.page.getByRole("button", { name: "Spend 1 Resolve" })).toBeVisible({ timeout: 15_000 });
  await expect(annsResolve(ann.page)).toHaveCount(0);
  await clickWhenReady(ann.page.getByRole("button", { name: "Spend 1 Resolve" }));
  await clickWhenReady(bo.page.getByRole("button", { name: "Pass" }));
  const windows = gm.page.locator("#section-reactions");
  await expect(windows).toContainText("Bo passed", { timeout: 15_000 });

  // The GM records a ruling, chooses it, closes the window with it, and resolves.
  await gm.page.locator("#ruling").fill("Ann's spend goes first.");
  await clickWhenReady(gm.page.getByRole("button", { name: "Record the ruling" }));
  await expect(windows.getByRole("radio", { name: "Ann's spend goes first." })).toBeVisible({ timeout: 15_000 });
  await windows.getByRole("radio", { name: "Ann's spend goes first." }).check();
  await clickWhenReady(windows.getByRole("button", { name: "Close the window" }));
  await expect(bo.page.locator("#section-reactions")).toContainText("Closed with the ruling: Ann's spend goes first.", { timeout: 15_000 });
  await clickWhenReady(windows.getByRole("button", { name: "Mark it resolved" }));
  await expect(ann.page.locator("#section-history")).toContainText("The reaction window was resolved.", { timeout: 15_000 });
  await expectResolve(ann.page, "2", "Down 1 from 3.");

  for (const who of [gm, ann, bo]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});
