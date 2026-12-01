// Who the table says you are, against the real session host (EQ-090): the
// creating game master's chosen display name (AV-001, WI-0140).
import { expect, test } from "@playwright/test";
import { serverPerson as person, serverReady as ready, standingBar } from "./support.js";

/** A GM creates a room with the keyboard alone and copies the join link; returns its hash. */
const createByKeyboard = async (page, session, gmName) => {
  await ready(page, "#/create");
  await page.getByLabel("Session name").focus();
  await page.keyboard.type(session);
  await page.keyboard.press("Tab");
  await expect(page.getByLabel("Your display name")).toBeFocused();
  if (gmName) await page.keyboard.type(gmName);
  await page.keyboard.press("Enter");
  await expect(page.getByRole("heading", { level: 1, name: session })).toBeVisible({ timeout: 15_000 });
  await page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(page.locator("#link-note")).toHaveText("Join link copied.");
  return new URL(await page.evaluate(() => navigator.clipboard.readText())).hash;
};

test("AV-001 the GM's chosen display name is what every seat sees at a real table", async ({ browser }) => {
  test.setTimeout(120_000);
  const gm = await person(browser);
  const ann = await person(browser);

  // The create form: a labelled name field that says what happens when it is left empty.
  await ready(gm.page, "#/create");
  await expect(gm.page.getByLabel("Your display name")).toHaveAccessibleDescription(/Left empty, it shows "Game master"/);
  await standingBar(gm.page, "#screen-create");

  const joinHash = await createByKeyboard(gm.page, "Gallery night", "Marlowe");
  await expect(gm.page.getByText("Marlowe, Game master")).toBeVisible();
  await expect(gm.page.locator("#group-seats")).toContainText("Marlowe (you), Game master");

  await ready(ann.page, joinHash);
  await ann.page.getByLabel("Your display name").fill("Ann");
  await ann.page.getByRole("button", { name: "Take a seat" }).click();
  await expect(ann.page.getByText("Ann, Player")).toBeVisible();

  // The player reads the GM's name in the shared history, never the default label.
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(gm.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Pause the session" }).click();
  await expect(ann.page.locator("#section-history")).toContainText("Marlowe paused the session.", { timeout: 15_000 });
  await expect(ann.page.locator("#section-history")).not.toContainText("Game master paused");

  for (const who of [gm, ann]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});

test("AV-001 a GM who leaves the name empty is shown as Game master, as before", async ({ browser }) => {
  test.setTimeout(60_000);
  const gm = await person(browser);
  await createByKeyboard(gm.page, "Quiet night", "");
  await expect(gm.page.getByText("Game master, Game master")).toBeVisible();
  expect(gm.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
  await gm.context.close();
});
