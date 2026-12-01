// Opposed comparisons and fixed difficulties through the real host (decision
// 15, DF-AEVOR-2026-0015). The default room (revision 2) offers neither
// control; a room on starter revision 4 has a preset with a fixed difficulty
// and one that is opposed, and each control appears only on its own rolls.
// The normal client omits the revision, so the room is created through the
// API (an explicit revision is honored) and the GM's device is seated in it.
import { expect, test } from "@playwright/test";
import { hostUrl, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

const settle = async (gm, roll) => {
  await roll.getByRole("button", { name: "Settle against a target" }).click();
  await expect(gm.page.locator("#section-target")).toBeVisible();
};

test("decision 15 a target and a comparison reach only their audience, and plain rolls offer neither", async ({ browser, request }) => {
  test.setTimeout(240_000);
  const created = await (
    await request.post(`${hostUrl}/api/rooms`, { data: { Name: "Difficulty night", Rules: { Package: "aevor-starter", Revision: 4 }, DisplayName: "Marlowe" } })
  ).json();
  const gm = await person(browser);
  const ann = await person(browser);

  // The GM's device holds the seat the API created.
  await gm.page.goto("/src/kernel/index.html");
  await gm.page.evaluate(([room, seat, credential]) => localStorage.setItem(`aevor.seat.${room}`, `${seat}|${credential}`), [created.Room, created.Seat, created.Credential]);
  await ready(gm.page, `#/room/${created.Room}`);
  await expect(gm.page.getByRole("heading", { level: 1, name: "Difficulty night" })).toBeVisible({ timeout: 20_000 });
  await ready(ann.page, `#/join/${created.Room}?invite=${encodeURIComponent(created.Invite)}`);
  await ann.page.getByLabel("Your display name").fill("Ann");
  await ann.page.getByRole("button", { name: "Take a seat" }).click();
  await expect(ann.page.getByText("Ann, Player")).toBeVisible({ timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Start the session" }).click();

  const rolls = (who) => who.page.locator("#section-rolls li");
  const rollAs = async (who, preset) => {
    await who.page.getByRole("radio", { name: preset, exact: true }).check();
    await who.page.getByRole("button", { name: "Roll", exact: true }).click();
  };

  // A plain roll: no control at all, as fast as before.
  await gm.page.getByRole("radio", { name: "2d6", exact: true }).check();
  await gm.page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(rolls(gm)).toHaveCount(1, { timeout: 15_000 });
  await expect(rolls(gm).first().getByRole("button", { name: /Compare|Settle/ })).toHaveCount(0);

  // The fixed-difficulty preset offers the target control, to the GM only.
  await rollAs(gm, "Two d6 against a target");
  await expect(rolls(gm)).toHaveCount(2, { timeout: 15_000 });
  await expect(rolls(ann)).toHaveCount(2, { timeout: 15_000 });
  const versus = rolls(gm).first();
  await expect(rolls(ann).first().getByRole("button", { name: /Settle against a target|Compare/ })).toHaveCount(0);
  await settle(gm, versus);

  // A bad target is declined in words; a whole number settles the roll for the GM alone.
  await gm.page.getByLabel(/Target for/).fill("nine");
  await gm.page.getByRole("button", { name: "Settle the roll" }).click();
  await expect(gm.page.getByText("Enter the target as a whole number.")).toBeVisible();
  await gm.page.getByLabel(/Target for/).fill("8");
  await gm.page.getByRole("button", { name: "Settle the roll" }).click();
  await expect(versus).toContainText(/Against target 8: margin [+-]\d+\./, { timeout: 15_000 });
  await expect(versus.getByRole("button", { name: "Settle against a target" })).toHaveCount(0);
  await expect(ann.page.locator("#section-rolls")).not.toContainText("Against target");
  await expect(ann.page.locator("body")).not.toContainText("target of 8");

  // The GM corrects the settlement with a reason: the original stays in the history, the roll is open again.
  await versus.getByRole("button", { name: "Correct this settlement" }).click();
  await expect(gm.page.locator("#section-correct")).toBeVisible();
  await gm.page.getByRole("button", { name: "Correct it" }).click();
  await expect(gm.page.getByText("Say why the settlement is being corrected.")).toBeVisible();
  await gm.page.getByLabel(/Correct the settlement of/).fill("The target was 6.");
  await gm.page.getByRole("button", { name: "Correct it" }).click();
  await expect(versus).not.toContainText("Against target", { timeout: 15_000 });
  await expect(versus.getByRole("button", { name: "Settle against a target" })).toBeVisible();
  await expect(gm.page.locator("#section-history")).toContainText("The target was 6.", { timeout: 15_000 });
  await settle(gm, versus);
  await gm.page.getByLabel(/Target for/).fill("6");
  await gm.page.getByRole("button", { name: "Settle the roll" }).click();
  await expect(versus).toContainText("Against target 6", { timeout: 15_000 });

  // The opposed preset: Ann rolls it, the GM compares it with their plain roll.
  await rollAs(ann, "Two d6 contest, with degrees");
  await expect(rolls(gm)).toHaveCount(3, { timeout: 15_000 });
  const contest = rolls(gm).first();
  await contest.getByRole("button", { name: "Compare with another roll" }).click();
  await expect(gm.page.locator("#section-compare")).toBeVisible();
  await gm.page.getByRole("button", { name: "Compare", exact: true }).click();
  await expect(gm.page.getByText("Choose the roll to compare it with.")).toBeVisible();
  await gm.page.locator("#section-compare").getByRole("radio").first().check();
  await gm.page.getByRole("button", { name: "Compare", exact: true }).click();
  await expect(contest).toContainText("Compared with another roll: margin", { timeout: 15_000 });
  await expect(contest.getByRole("button", { name: "Compare with another roll" })).toHaveCount(0);
  await standingBar(gm.page, "#section-rolls");

  for (const who of [gm, ann]) {
    expect(who.problems.filter((p) => !p.includes("favicon") && !p.includes("422") && !p.includes("Unprocessable"))).toEqual([]);
    await who.context.close();
  }
});
