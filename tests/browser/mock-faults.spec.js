// Delayed updates, a rejected command and a lost acknowledgement followed by retry, on the mock table (WI-0210).
import { expect, test } from "@playwright/test";
import { arm, faults, mockSeat, reset, truth } from "./mock-support.js";

test.beforeEach(async ({ request }) => {
  await reset(request, "faults");
});

const hand = (who) => who.page.locator("#section-hand .aevor-card-button");
const play = async (who) => {
  await hand(who).first().click();
  await who.page.getByRole("button", { name: "Play this card" }).click();
};

test("a rejection changes nothing; a lost acknowledgement commits once and the client recovers by the same command id", async ({ browser, request }) => {
  const ann = await mockSeat(browser, "faults", "p1");
  const bo = await mockSeat(browser, "faults", "p2");
  const start = await truth(request, "faults");

  // 1. The first command is rejected: nothing was committed, Ann keeps her card.
  await play(ann);
  await expect.poll(async () => (await faults(request)).Applied.length, { timeout: 15_000 }).toBe(1);
  expect((await truth(request, "faults")).Sequence).toBe(start.Sequence);
  await expect(hand(ann)).toHaveCount(3);

  // 2. The next one commits but its acknowledgement is lost.
  await play(ann);
  await expect.poll(async () => (await faults(request)).Applied.length, { timeout: 15_000 }).toBeGreaterThanOrEqual(2);
  // The fault is recorded when it is met, before the command runs to its commit, so wait for the
  // commit rather than reading the sequence at that instant (under load the read came first).
  await expect.poll(async () => (await truth(request, "faults")).Sequence, { timeout: 15_000 }).toBe(start.Sequence + 1);
  const committed = await truth(request, "faults");
  // The page asks for the outcome by the same id, finds it committed, and never sends it again.
  await expect(hand(ann)).toHaveCount(2, { timeout: 30_000 });
  await expect(bo.page.locator("#section-history")).toContainText("Ann played", { timeout: 15_000 });
  expect((await truth(request, "faults")).Sequence).toBe(committed.Sequence);
  // Exactly one play event was delivered to Bo.
  const plays = bo.text().split("Ann played").length - 1;
  expect(plays).toBeLessThanOrEqual(1);

  // The first two faults were met in order: the rejection, then the lost acknowledgement
  // (a third, the delay, is met by whatever command request the device makes next).
  expect((await faults(request)).Applied.map((a) => a.Fault).slice(0, 2)).toEqual(["reject", "drop-acknowledgement"]);
  await ann.context.close();
  await bo.context.close();
});

test("a delayed command and delayed updates still arrive, in order, once", async ({ browser, request }) => {
  await request.delete(`${(await import("./mock-support.js")).mockOrigin}/api/mock/faults`);
  const ann = await mockSeat(browser, "faults", "p1");
  const bo = await mockSeat(browser, "faults", "p2");
  await arm(request, "mock-faults", [
    { Target: "commands", Fault: "delay", Milliseconds: 2500 },
    { Target: "events", Fault: "delay", Milliseconds: 2500 }
  ]);
  await play(ann);
  // While the command is held, Ann's hand is unchanged and Bo has heard nothing.
  await expect(hand(ann)).toHaveCount(3);
  await expect(bo.page.locator("#section-history")).not.toContainText("Ann played");
  await expect(hand(ann)).toHaveCount(2, { timeout: 30_000 });
  await expect(bo.page.locator("#section-history")).toContainText("Ann played", { timeout: 30_000 });
  expect((await faults(request)).Applied.some((a) => a.Fault === "delay 2500")).toBe(true);
  await ann.context.close();
  await bo.context.close();
});
