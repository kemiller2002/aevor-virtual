// The debrief control (AV-067, AV-068) against the real host: one per seat,
// only once the session has ended, gated on the seat's consent like other
// research actions, keeping what was typed when declined, and never shown to
// another player.
import { expect, test } from "@playwright/test";
import { clickWhenReady, hostUrl, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

// A declined research action is a 422 and a refused read a 403: the browser logs them.
const unexpected = (who) => who.problems.filter((p) => !p.includes("favicon") && !p.includes("422") && !p.includes("403") && !p.includes("Unprocessable") && !p.includes("Forbidden"));

const credentialOf = (page) =>
  page.evaluate(() => {
    const key = Object.keys(localStorage).find((k) => k.startsWith("aevor.seat."));
    return { room: key.slice("aevor.seat.".length), credential: localStorage.getItem(key).split("|")[1] };
  });

const join = async (gm, who, name) => {
  await ready(who.page, new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash);
  await who.page.getByLabel("Your display name").fill(name);
  await who.page.getByRole("button", { name: "Take a seat" }).click();
  await expect(who.page.getByText(`${name}, Player`)).toBeVisible({ timeout: 15_000 });
};

test("a debrief is one per seat, after the session ends, and gated on consent", async ({ browser, request }) => {
  test.setTimeout(300_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const bo = await person(browser);

  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  await join(gm, ann, "Ann");
  await join(gm, bo, "Bo");
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(ann.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });

  // While the session is running there is no debrief control, for anyone.
  for (const who of [ann, bo, gm]) await expect(who.page.locator("#debrief-form")).toHaveCount(0);

  // The host refuses a premature final debrief too, with its typed code (DF-AEVOR-2026-0018).
  const early = await credentialOf(ann.page);
  const premature = await request.post(`${hostUrl}/api/rooms/${early.room}/commands`, {
    headers: { Authorization: `Bearer ${early.credential}` },
    data: { CommandId: crypto.randomUUID(), BasedOn: 0, Command: { kind: "SubmitDebrief", fields: { text: "Too early." } } }
  });
  expect(premature.status()).toBe(422);
  const prematureBody = await premature.text();
  expect(prematureBody).toContain("AEVOR.RESEARCH.SESSION_NOT_ENDED");
  expect(prematureBody).toContain("The debrief opens when the session has ended.");

  await gm.page.getByRole("button", { name: "End the session" }).click();
  await gm.page.getByRole("button", { name: "Yes, end it" }).click();
  await expect(ann.page.locator("#section-history")).toContainText("ended the session", { timeout: 15_000 });
  await expect(bo.page.locator("#section-history")).toContainText("ended the session", { timeout: 15_000 });

  const mine = ann.page.locator("#section-research");
  const form = mine.locator("#debrief-form");
  await expect(form).toBeVisible({ timeout: 15_000 });
  await expect(form.getByLabel("How did the session go? (optional)")).toBeVisible();
  await expect(form.locator("#debrief-hint")).toContainText("Optional");
  await standingBar(ann.page, "#section-research");

  // No consent yet: declined in plain words, and what Ann typed stays for her.
  await form.getByLabel("How did the session go? (optional)").fill("The pace was good.");
  await clickWhenReady(form.getByRole("button", { name: "Send my debrief" }));
  await expect(mine.locator("#research-standing")).toContainText("not recorded", { timeout: 15_000 });
  await expect(mine.locator("#research-standing")).toContainText("Play carries on");
  await expect(form.getByLabel("How did the session go? (optional)")).toHaveValue("The pace was good.");
  await expect(mine.locator("#my-debrief")).toHaveCount(0);

  // She agrees to share it and sends again, by keyboard alone.
  await mine.getByLabel("my debrief").check();
  await clickWhenReady(mine.getByRole("button", { name: "Record my choices" }));
  await expect(mine.locator("#consent-summary")).toContainText("my debrief", { timeout: 15_000 });
  await expect(form.locator("#debrief-hint")).not.toContainText("agree to share");
  await form.getByLabel("How did the session go? (optional)").focus();
  await ann.page.keyboard.press("Tab");
  await expect(form.getByRole("button", { name: "Send my debrief" })).toBeFocused();
  await ann.page.keyboard.press("Enter");
  await expect(mine.locator("#my-debrief")).toContainText("The pace was good.", { timeout: 15_000 });
  await expect(mine.locator("#research-standing")).toContainText("recorded");

  // One per seat: the control is gone, and the host refuses a second.
  await expect(mine.locator("#debrief-form")).toHaveCount(0);
  const seen = await credentialOf(ann.page);
  const headers = { Authorization: `Bearer ${seen.credential}` };
  const second = await request.post(`${hostUrl}/api/rooms/${seen.room}/commands`, {
    headers,
    data: { CommandId: crypto.randomUUID(), BasedOn: 0, Command: { kind: "SubmitDebrief", fields: { text: "Again." } } }
  });
  expect(second.status()).toBe(422);
  const refusal = await second.text();
  expect(refusal).toContain("AEVOR.RESEARCH.DEBRIEF_ALREADY_SUBMITTED");
  expect(refusal).toContain("already recorded");

  // Bo agrees first and sends his own.
  const his = bo.page.locator("#section-research");
  await his.getByLabel("my debrief").check();
  await clickWhenReady(his.getByRole("button", { name: "Record my choices" }));
  await expect(his.locator("#consent-summary")).toContainText("my debrief", { timeout: 15_000 });
  await his.getByLabel("How did the session go? (optional)").fill("Too many rolls for me.");
  await clickWhenReady(his.getByRole("button", { name: "Send my debrief" }));
  await expect(his.locator("#my-debrief")).toContainText("Too many rolls for me.", { timeout: 15_000 });

  // Privacy: each player holds only their own debrief; the game master reads both from the host.
  await expect(ann.page.locator("body")).not.toContainText("Too many rolls for me.");
  await expect(bo.page.locator("body")).not.toContainText("The pace was good.");
  const events = await (await request.get(`${hostUrl}/api/rooms/${seen.room}/events?after=0&limit=200`, { headers })).text();
  expect(events).toContain("The pace was good.");
  expect(events).not.toContain("Too many rolls for me.");
  const lead = await credentialOf(gm.page);
  const summary = await (await request.get(`${hostUrl}/api/rooms/${lead.room}/summary`, { headers: { Authorization: `Bearer ${lead.credential}` } })).json();
  expect(summary.Debriefs.map((d) => `${d.Name}: ${d.Text}`).sort()).toEqual(["Ann: The pace was good.", "Bo: Too many rolls for me."]);
  expect((await request.get(`${hostUrl}/api/rooms/${seen.room}/summary`, { headers })).status()).toBe(403);

  await standingBar(bo.page, "#section-research");
  for (const who of [gm, ann, bo]) expect(unexpected(who)).toEqual([]);
  for (const who of [gm, ann, bo]) await who.context.close();
});
