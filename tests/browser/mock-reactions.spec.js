// A roll followed by competing card and Resolve reactions, on the mock table (WI-0210).
import { expect, test } from "@playwright/test";
import { clickWhenReady } from "./support.js";
import { idsIn, mockSeat, reset, truth } from "./mock-support.js";

test.beforeEach(async ({ request }) => {
  await reset(request, "reactions");
});

test("Ann reacts with a card, Bo spends Resolve; the GM sees both, rules and closes the window", async ({ browser, request }) => {
  const start = await truth(request, "reactions");
  expect(start.Windows).toHaveLength(1);
  const gm = await mockSeat(browser, "reactions", "gm");
  const ann = await mockSeat(browser, "reactions", "p1");
  const bo = await mockSeat(browser, "reactions", "p2");
  for (const who of [gm, ann, bo]) await expect(who.page.locator("#section-reactions")).toContainText("Open", { timeout: 15_000 });
  await expect(ann.page.locator("#section-rolls li")).toHaveCount(1);

  await ann.page.locator("#section-hand .aevor-card-button").first().click();
  await clickWhenReady(ann.page.getByRole("button", { name: "React with the card you are inspecting" }));
  await clickWhenReady(bo.page.locator("#section-reactions").getByRole("button", { name: /Spend 1 Resolve/ }));

  await expect(gm.page.locator("#section-reactions")).toContainText("Ann", { timeout: 15_000 });
  await expect(gm.page.locator("#section-reactions")).toContainText("Bo", { timeout: 15_000 });
  const window = (await truth(request, "reactions")).Windows[0];
  expect(window).toMatch(/:2$/); // two competing intentions were recorded, in order

  await clickWhenReady(gm.page.locator("#section-reactions").getByRole("button", { name: "Close the window" }));
  await expect(bo.page.locator("#section-reactions")).toContainText("Closed", { timeout: 15_000 });

  // Bo never received the card Ann reacted with while it stayed hers.
  const annHand = start.Hands.find((h) => h.Seat === "seat-mock-p1").Cards;
  const boHand = start.Hands.find((h) => h.Seat === "seat-mock-p2").Cards;
  expect(idsIn(bo.text(), annHand.slice(1))).toEqual([]);
  expect(idsIn(ann.text(), boHand)).toEqual([]);
  for (const who of [gm, ann, bo]) {
    expect(who.problems).toEqual([]);
    await who.context.close();
  }
});
