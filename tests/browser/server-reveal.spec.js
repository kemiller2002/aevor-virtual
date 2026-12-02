// The GM's "Reveal its card" button against the real session host (AV-029, WI-0150).
//
// The starter package's encounter deck is "encounter"; the button once named a
// pile no package has ("encounter-deck"), so the host refused every manual
// reveal. The host also reveals a card by itself when an encounter starts, which
// is why nothing else caught it: this spec withholds that automatic reveal from
// the GM's page, so the table honestly offers the button, and then proves the
// manual reveal reaches the host's deck and shows a card.
import { expect, test } from "@playwright/test";
import { clickWhenReady, serverPerson as person, serverReady as ready } from "./support.js";

test("AV-029 a GM's manual Reveal its card reveals a card from the package's encounter deck on the real host", async ({ browser }) => {
  test.setTimeout(120_000);
  const gm = await person(browser);
  const page = gm.page;

  // Withhold the host's automatic start-of-encounter reveal from this page only.
  let withhold = true;
  await page.route("**/api/rooms/*/events*", async (route) => {
    const url = new URL(route.request().url());
    const response = await route.fetch({ url: `http://127.0.0.1:${process.env.AEVOR_HOST_PORT}${url.pathname}${url.search}` });
    const body = await response.json();
    if (withhold && Array.isArray(body.Events)) body.Events = body.Events.filter((e) => !JSON.stringify(e.Event).includes("EncounterCardRevealed"));
    await route.fulfill({ response, json: body });
  });

  await ready(page, "#/create");
  await page.getByLabel("Session name").fill("Gallery night");
  await page.getByRole("button", { name: "Create the room" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });
  await expect(page.locator("#package-label")).toContainText("aevor-starter", { timeout: 15_000 });

  await page.getByRole("button", { name: "Start the session" }).click();
  await clickWhenReady(page.getByRole("button", { name: "Start the encounter" }));
  const encounter = page.locator("#section-encounter");
  await expect(encounter).toContainText("Collapsing Gallery", { timeout: 15_000 });
  await expect(encounter.locator(".aevor-card--encounter")).toHaveCount(0);

  // The pinned package has an encounter deck, so the table offers the reveal.
  const reveal = encounter.getByRole("button", { name: "Reveal its card" });
  await expect(reveal).toBeVisible({ timeout: 15_000 });
  withhold = false;
  await reveal.click();

  await expect(encounter.locator(".aevor-card--encounter .aevor-card__name")).toHaveText(/Provisional encounter \d/, { timeout: 15_000 });
  await expect(page.locator("body")).not.toContainText("That pile does not exist");
  await gm.context.close();
});
