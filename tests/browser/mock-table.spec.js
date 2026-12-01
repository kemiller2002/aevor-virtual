// The mock table, first scenario (WI-0210): a GM and two players with different
// private hands and a shared encounter card, two or three independent browser
// contexts, and what each seat was DELIVERED as well as what it shows.
import { expect, test } from "@playwright/test";
import { idsIn, mockSeat, reset, truth } from "./mock-support.js";

const hand = (who) => who.page.locator("#section-hand .aevor-card-button");

test.beforeEach(async ({ request }) => {
  await reset(request, "table");
});

test("every mock page says it is a mock, and names its scenario", async ({ browser }) => {
  const gm = await mockSeat(browser, "table", "gm");
  await expect(gm.page.locator("#mock-banner")).toHaveText("Mock table: scenario table, not a real session");
  await expect(gm.page.locator("#mock-banner")).toHaveAttribute("role", "status");
  expect(gm.problems).toEqual([]);
  await gm.context.close();
});

test("two players hold different private hands; the encounter card is shared; playing a card moves it out of the owner's hand", async ({ browser, request }) => {
  const start = await truth(request, "table");
  const seatOf = (key) => start.Hands.find((h) => h.Seat === `seat-mock-${key}`).Cards;
  const [annIds, boIds] = [seatOf("p1"), seatOf("p2")];
  expect(annIds).toHaveLength(3);
  expect(boIds).toHaveLength(3);
  expect(annIds.filter((id) => boIds.includes(id))).toEqual([]);

  const gm = await mockSeat(browser, "table", "gm");
  const ann = await mockSeat(browser, "table", "p1");
  const bo = await mockSeat(browser, "table", "p2");

  await expect(hand(ann)).toHaveCount(3);
  await expect(hand(bo)).toHaveCount(3);
  // The shared encounter card reads the same at every seat.
  const card = async (who) => (await who.page.locator("#section-encounter .aevor-card--encounter").innerText()).trim();
  const shared = await card(gm);
  expect(shared).toContain("Provisional encounter");
  expect(await card(ann)).toBe(shared);
  expect(await card(bo)).toBe(shared);

  // What was delivered: a player never receives the other's card ids; the GM reads both.
  await expect.poll(() => ann.deliveries.length).toBeGreaterThan(0);
  expect(idsIn(ann.text(), boIds)).toEqual([]);
  expect(idsIn(bo.text(), annIds)).toEqual([]);
  expect(idsIn(gm.text(), [...annIds, ...boIds]).sort()).toEqual([...annIds, ...boIds].sort());
  // Nothing of the undrawn piles' order reaches anyone, the GM included.
  const undrawn = start.Piles.filter((p) => p.Pile.startsWith("personal:") && !p.Pile.endsWith("/discard")).flatMap((p) => p.Top);
  for (const who of [gm, ann, bo]) expect(idsIn(who.text(), undrawn)).toEqual([]);

  // Ann plays a card: it leaves her hand, the table is told, Bo's hand is untouched.
  await hand(ann).first().click();
  await ann.page.getByRole("button", { name: "Play this card" }).click();
  await expect(hand(ann)).toHaveCount(2);
  await expect(hand(bo)).toHaveCount(3);
  for (const who of [bo, gm]) await expect(who.page.locator("#section-history")).toContainText("Ann played", { timeout: 15_000 });
  const after = await truth(request, "table");
  expect(after.Hands.find((h) => h.Seat === "seat-mock-p1").Cards).toHaveLength(2);
  // Bo's later deliveries still hold none of Ann's remaining cards.
  await expect.poll(() => bo.deliveries.length).toBeGreaterThan(1);
  expect(idsIn(bo.text(), after.Hands.find((h) => h.Seat === "seat-mock-p1").Cards)).toEqual([]);

  for (const who of [gm, ann, bo]) {
    expect(who.problems).toEqual([]);
    await who.context.close();
  }
});

test("resetting restores the same starting hands, pile order and encounter card", async ({ browser, request }) => {
  const before = await truth(request, "table");
  const ann = await mockSeat(browser, "table", "p1");
  await hand(ann).first().click();
  await ann.page.getByRole("button", { name: "Play this card" }).click();
  await expect(hand(ann)).toHaveCount(2);
  expect(await truth(request, "table")).not.toEqual(before);

  const again = await reset(request, "table");
  expect(again).toEqual(before);
  const reopened = await mockSeat(browser, "table", "p1");
  await expect(hand(reopened)).toHaveCount(3);
  await ann.context.close();
  await reopened.context.close();
});
