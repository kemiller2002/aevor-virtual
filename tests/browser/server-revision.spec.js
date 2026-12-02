// An author revises words the designated reviewer asked about (DF-AEVOR-2026-0019
// item 3) against the real host: the author sees the request on their own words,
// sends a revised version, the earlier decision no longer applies, and nothing of
// the words reaches an export until the reviewer approves the new version.
import { expect, test } from "@playwright/test";
import { clickWhenReady, hostUrl, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

const reviewerToken = "browser-spec-reviewer-token-0123456789abcdef";
const reviewer = { Authorization: `Bearer ${reviewerToken}` };

const credentialOf = (page) =>
  page.evaluate(() => {
    const key = Object.keys(localStorage).find((k) => k.startsWith("aevor.seat."));
    return { room: key.slice("aevor.seat.".length), credential: localStorage.getItem(key).split("|")[1] };
  });

test("an author revises words the reviewer asked about, and the earlier approval no longer applies", async ({ browser, request }) => {
  test.setTimeout(300_000);
  const gm = await person(browser);
  const ann = await person(browser);

  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Revision night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Revision night" })).toBeVisible({ timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  await ready(ann.page, new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash);
  await ann.page.getByLabel("Your display name").fill("Ann");
  await ann.page.getByRole("button", { name: "Take a seat" }).click();
  await expect(ann.page.getByText("Ann, Player")).toBeVisible({ timeout: 15_000 });

  const mine = ann.page.locator("#section-research");
  await mine.getByLabel("my flags and the notes I add to them").check();
  await mine.getByLabel("my part in the research export, under a code and never my name").check();
  await clickWhenReady(mine.getByRole("button", { name: "Record my choices" }));
  await expect(mine.locator("#consent-summary")).toContainText("my flags", { timeout: 15_000 });
  await clickWhenReady(mine.getByRole("button", { name: "I was confused" }));
  await mine.getByLabel("Add a note to your latest flag").fill("Bo kept the lantern card hidden.");
  await clickWhenReady(mine.getByRole("button", { name: "Add the note" }));
  await expect(mine.locator("#my-flags")).toContainText("Bo kept the lantern card hidden.", { timeout: 15_000 });

  const ids = await credentialOf(gm.page);
  const room = ids.room;
  const lead = { Authorization: `Bearer ${ids.credential}` };
  const exported = async () => (await request.get(`${hostUrl}/api/rooms/${room}/research-export`, { headers: lead })).text();

  // The reviewer reads it, and asks for a revision. Nothing is changed or removed for Ann.
  const listed = await (await request.get(`${hostUrl}/api/rooms/${room}/research-review`, { headers: reviewer })).json();
  expect(listed).toHaveLength(1);
  expect(await exported()).not.toContain("lantern");
  const asked = await request.post(`${hostUrl}/api/rooms/${room}/research-review`, {
    headers: reviewer,
    data: { Text: listed[0].Text, Version: listed[0].Version, Outcome: "RevisionRequested" }
  });
  expect(asked.status(), await asked.text()).toBe(200);

  const form = mine.locator("#revision-form");
  await expect(form).toBeVisible({ timeout: 15_000 });
  await expect(mine.locator("#my-reviews")).toContainText("asks you for a revised version");
  await expect(form.locator("#revision-for")).toContainText("Bo kept the lantern card hidden.");
  await standingBar(ann.page, "#section-research");

  // By keyboard alone: type, Tab to the button, Enter.
  await form.getByLabel("Your revised words").fill("  I did not follow whose turn it was.  ");
  await ann.page.keyboard.press("Tab");
  await expect(form.getByRole("button", { name: "Send my revised words" })).toBeFocused();
  await ann.page.keyboard.press("Enter");
  await expect(mine.locator("#revision-form")).toHaveCount(0, { timeout: 15_000 });
  await expect(mine.locator("#my-reviews")).toHaveCount(0);
  await expect(mine.locator("#my-flags")).toContainText("I did not follow whose turn it was.");

  // The new version is not approved yet; the old version cannot be approved any more.
  expect(await exported()).not.toContain("whose turn");
  const now = await (await request.get(`${hostUrl}/api/rooms/${room}/research-review`, { headers: reviewer })).json();
  expect(now[0].Content).toBe("I did not follow whose turn it was.");
  const stale = await request.post(`${hostUrl}/api/rooms/${room}/research-review`, {
    headers: reviewer,
    data: { Text: listed[0].Text, Version: listed[0].Version, Outcome: "Approved" }
  });
  expect(stale.status()).toBe(422);
  expect(await stale.text()).toContain("AEVOR.RESEARCH.TEXT_VERSION_STALE");

  const approved = await request.post(`${hostUrl}/api/rooms/${room}/research-review`, {
    headers: reviewer,
    data: { Text: now[0].Text, Version: now[0].Version, Outcome: "Approved" }
  });
  expect(approved.status()).toBe(200);
  const final = await exported();
  expect(final).toContain("I did not follow whose turn it was.");
  expect(final).not.toContain("lantern");
  await expect(mine.locator("#my-reviews")).toContainText("approved this version", { timeout: 15_000 });

  for (const who of [gm, ann]) expect(who.problems.filter((p) => !p.includes("favicon") && !p.includes("422") && !p.includes("Unprocessable"))).toEqual([]);
  for (const who of [gm, ann]) await who.context.close();
});
