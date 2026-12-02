// The game master's session summary screen (AV-067) against the real host:
// opened from GET /api/rooms/{room}/summary by a game master only, showing
// what the summary provides, refused to a player, absent from practice.
import { expect, test } from "@playwright/test";
import { clickWhenReady, createRoom, hostUrl, open, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

// A declined research action is a 422 by design, a refused summary a 403: the browser logs them.
const unexpected = (who) => who.problems.filter((p) => !p.includes("favicon") && !p.includes("422") && !p.includes("403") && !p.includes("Unprocessable") && !p.includes("Forbidden"));

const credentialOf = (page) =>
  page.evaluate(() => {
    const key = Object.keys(localStorage).find((k) => k.startsWith("aevor.seat."));
    return { room: key.slice("aevor.seat.".length), credential: localStorage.getItem(key).split("|")[1] };
  });

test("a game master reads the session summary; a player has no control and is refused", async ({ browser, request }) => {
  test.setTimeout(300_000);
  const gm = await person(browser);
  const ann = await person(browser);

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
  await expect(ann.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });

  // Who may open it: the game master has the control, the player has none.
  await expect(gm.page.locator("#open-summary")).toBeVisible();
  await expect(ann.page.locator("#section-summary")).toHaveCount(0);
  await expect(ann.page.getByRole("button", { name: /session summary/i })).toHaveCount(0);

  // Research: Ann shares flags and her debrief; the game master shares flags.
  const mine = ann.page.locator("#section-research");
  await mine.getByLabel("my flags and the notes I add to them").check();
  await mine.getByLabel("my debrief").check();
  await mine.getByRole("button", { name: "Record my choices" }).click();
  await expect(mine.locator("#consent-summary")).toContainText("my debrief", { timeout: 15_000 });
  await gm.page.locator("#section-research").getByLabel("my flags and the notes I add to them").check();
  await gm.page.locator("#section-research").getByRole("button", { name: "Record my choices" }).click();
  await expect(gm.page.locator("#consent-summary")).toContainText("my flags", { timeout: 15_000 });

  // Ann's page has just taken the game master's consent event; it holds shared actions until
  // its next empty catch-up. A click inside that gap is declined, so wait for the control.
  await clickWhenReady(ann.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(ann.page.locator("#section-history")).toContainText("Ann rolled", { timeout: 15_000 });
  await clickWhenReady(mine.getByRole("button", { name: "I had to look up a rule" }));
  await expect(mine.locator("#my-flags li")).toHaveCount(1, { timeout: 15_000 });
  await mine.getByLabel("Add a note to your latest flag").fill("The lookup took a minute.");
  await mine.getByRole("button", { name: "Add the note" }).click();
  await expect(mine.locator("#my-flags")).toContainText("Your note: The lookup took a minute.", { timeout: 15_000 });

  const theirs = gm.page.locator("#section-research-gm");
  await theirs.getByLabel("Which one").fill("Rule 4.2");
  await theirs.getByLabel("Its exact text").fill("Draw until the table is satisfied.");
  await theirs.getByLabel("How you read it, and played on").fill("Draw two.");
  await clickWhenReady(theirs.getByRole("button", { name: "Flag it and keep playing" }));
  await expect(gm.page.locator("#section-history")).toContainText("Ruling: Draw two.", { timeout: 15_000 });
  await theirs.getByLabel("Declare a blind playtest of packet version").fill("Packet 1.2");
  await theirs.getByRole("button", { name: "Declare it" }).click();
  await expect(theirs.locator("#blind-text")).toContainText("Packet 1.2", { timeout: 15_000 });
  await theirs.getByLabel("Author assistance given").fill("Explained the draw rule.");
  await theirs.getByRole("button", { name: "Record the assistance" }).click();
  await expect(theirs.locator("#assistance-list")).toContainText("Explained the draw rule.", { timeout: 15_000 });

  // The game master ends the session and opens the summary.
  await clickWhenReady(gm.page.getByRole("button", { name: "End the session" }));
  await gm.page.getByRole("button", { name: "Yes, end it" }).click();
  await expect(ann.page.locator("#section-history")).toContainText("ended the session", { timeout: 15_000 });
  // Once the session has ended, Ann's debrief goes through the host's command route with her own credential.
  const seen = await credentialOf(ann.page);
  const submit = await request.post(`${hostUrl}/api/rooms/${seen.room}/commands`, {
    headers: { Authorization: `Bearer ${seen.credential}` },
    data: { CommandId: crypto.randomUUID(), BasedOn: 0, Command: { kind: "SubmitDebrief", fields: { text: "I liked the pace." } } }
  });
  expect(submit.status(), await submit.text()).toBeLessThan(300);
  await expect(gm.page.locator("#section-summary-body")).toHaveCount(0);
  await gm.page.locator("#open-summary").click();
  const body = gm.page.locator("#section-summary-body");
  await expect(body.getByRole("heading", { level: 2, name: "Summary of Gallery night" })).toBeVisible({ timeout: 15_000 });
  await expect(body.locator("#summary-times")).toContainText("Ended");
  await expect(body.locator("#summary-exchanges")).toContainText("exchanges");
  await expect(body.locator("#h-summary-rules + ul")).toContainText("revision");
  await expect(body.locator("#h-summary-flags + ul")).toContainText("Ann: Rule lookup");
  await expect(body.locator("#h-summary-flags + ul")).toContainText("Explained: The lookup took a minute.");
  await expect(body.locator("#h-summary-uncertainties + ul")).toContainText("Rule 4.2");
  await expect(body.locator("#h-summary-uncertainties + ul")).toContainText("Read as: Draw two.");
  await expect(body.locator("#summary-blind")).toContainText("Packet 1.2");
  await expect(body.locator("#h-summary-blind ~ ul").first()).toContainText("Explained the draw rule.");
  await expect(body.locator("#h-summary-rulings + ul")).toContainText("Draw two.");
  await expect(body.locator("#h-summary-debriefs + ul")).toContainText("Ann: I liked the pace.");
  await expect(body.locator("#h-summary-encounters + ul li")).toHaveCount(0);
  await expect(body).toContainText("No encounter took place.");
  await standingBar(gm.page, "#section-summary");
  await standingBar(gm.page, "#section-summary-body");

  // Keyboard only: the control opens it, Enter works, and the hide button closes it.
  await gm.page.locator("#close-summary").focus();
  await gm.page.keyboard.press("Enter");
  await expect(gm.page.locator("#section-summary-body")).toHaveCount(0);
  await gm.page.locator("#open-summary").focus();
  await gm.page.keyboard.press("Enter");
  await expect(gm.page.locator("#section-summary-body")).toBeVisible({ timeout: 15_000 });

  // Privacy: the player's screen holds none of it, and the host refuses her.
  for (const secret of ["Packet 1.2", "Explained the draw rule.", "Summary of Gallery night", "Rule lookup"]) {
    await expect(ann.page.locator("body")).not.toContainText(secret);
  }
  await expect(ann.page.locator("#section-summary-body")).toHaveCount(0);
  const refused = await request.get(`${hostUrl}/api/rooms/${seen.room}/summary`, { headers: { Authorization: `Bearer ${seen.credential}` } });
  expect(refused.status()).toBe(403);
  expect(await refused.text()).not.toContain("Packet 1.2");
  expect((await request.get(`${hostUrl}/api/rooms/${seen.room}/summary`)).status()).toBe(401);

  expect(unexpected(gm)).toEqual([]);
  expect(unexpected(ann)).toEqual([]);
  await gm.context.close();
  await ann.context.close();
});

test("a practice table has no session summary", async ({ page }) => {
  await createRoom(page);
  await expect(page.locator("#section-history")).toBeVisible();
  await expect(page.locator("#section-summary")).toHaveCount(0);
  await expect(page.locator("#section-summary-body")).toHaveCount(0);
  await expect(page.getByRole("button", { name: /session summary/i })).toHaveCount(0);
  await open(page, "#/");
});
