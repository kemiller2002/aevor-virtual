// A pending draw choice across pause, disconnect and reconnect, on the mock table (WI-0210).
import { expect, test } from "@playwright/test";
import { clickWhenReady } from "./support.js";
import { mockSeat, reset, truth } from "./mock-support.js";

test.beforeEach(async ({ request }) => {
  await reset(request, "offer");
});

test("the offer survives a pause, a lost connection and a reload, and keeping one card settles it", async ({ browser, request }) => {
  const start = await truth(request, "offer");
  const [offer] = start.Offers;
  expect(offer.Open).toBe(true);
  expect(offer.Cards).toHaveLength(3);

  const gm = await mockSeat(browser, "offer", "gm");
  const ann = await mockSeat(browser, "offer", "p1");
  const bo = await mockSeat(browser, "offer", "p2");
  const section = ann.page.locator("#section-offer");
  await expect(section).toContainText("Choose 1 of 3 cards to keep.", { timeout: 15_000 });
  // The offer is Ann's alone: Bo's page has none, and none of its cards were delivered to him.
  await expect(bo.page.locator("#section-offer")).toHaveCount(0);
  for (const id of offer.Cards) expect(bo.text()).not.toContain(id);

  // The GM pauses.
  await gm.page.getByRole("button", { name: "Pause the session" }).click();
  await expect(ann.page.getByRole("button", { name: "Roll", exact: true })).toHaveAttribute("aria-disabled", "true", { timeout: 15_000 });
  await expect(section).toContainText("Choose 1 of 3 cards to keep.");

  // Ann loses her connection: the page stays, the offer stays.
  await ann.context.setOffline(true);
  await ann.page.waitForTimeout(3000);
  await expect(section).toContainText("Choose 1 of 3 cards to keep.");
  await ann.context.setOffline(false);
  await gm.page.getByRole("button", { name: "Resume the session" }).click();
  await expect(ann.page.getByRole("button", { name: "Roll", exact: true })).toHaveAttribute("aria-disabled", "false", { timeout: 20_000 });

  // A reload resumes the same seat, with the same open offer, from the host.
  await ann.page.reload();
  await expect(ann.page.locator("html")).toHaveAttribute("data-kernel", "running", { timeout: 30_000 });
  await expect(ann.page.locator("#section-offer")).toContainText("Choose 1 of 3 cards to keep.", { timeout: 20_000 });
  expect((await truth(request, "offer")).Offers).toEqual(start.Offers);

  // Choosing one card and confirming settles it: Ann's hand gains it, the offer closes.
  await ann.page.locator("#section-offer .aevor-card-button").first().click();
  await clickWhenReady(ann.page.getByRole("button", { name: "Keep the chosen cards" }));
  await expect(ann.page.locator("#section-offer")).toHaveCount(0, { timeout: 15_000 });
  await expect(ann.page.locator("#section-hand .aevor-card-button")).toHaveCount(4);
  expect((await truth(request, "offer")).Offers[0].Open).toBe(false);

  for (const who of [gm, ann, bo]) await who.context.close();
});
