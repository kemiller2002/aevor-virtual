// A game master reveals a further encounter card mid-encounter, on the real host (AV-029, DF-AEVOR-2026-0020).
//
// The host reveals one card when the encounter starts, and the button used to
// appear only while the encounter had no card, so a game master could never
// replace it. The button now stays, as "Reveal another card".
import { expect, test } from "@playwright/test";
import { clickWhenReady, serverPerson as person, serverReady as ready } from "./support.js";

test("AV-029 a GM can reveal another encounter card after the host's automatic reveal", async ({ browser }) => {
  test.setTimeout(120_000);
  const gm = await person(browser);
  const page = gm.page;
  await ready(page, "#/create");
  await page.getByLabel("Session name").fill("Gallery night");
  await page.getByRole("button", { name: "Create the room" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });
  await expect(page.locator("#package-label")).toContainText("aevor-starter", { timeout: 15_000 });

  await page.getByRole("button", { name: "Start the session" }).click();
  await clickWhenReady(page.getByRole("button", { name: "Start the encounter" }));
  const encounter = page.locator("#section-encounter");
  const card = encounter.locator(".aevor-card--encounter .aevor-card__name");
  await expect(card).toHaveText(/Provisional encounter \d/, { timeout: 15_000 });
  const first = await card.textContent();

  await expect(encounter.getByRole("button", { name: "Reveal its card" })).toHaveCount(0);
  await clickWhenReady(encounter.getByRole("button", { name: "Reveal another card" }));
  await expect(card).not.toHaveText(first ?? "", { timeout: 15_000 });
  await expect(card).toHaveText(/Provisional encounter \d/);
  await expect(page.locator("body")).not.toContainText("That pile does not exist");
  await gm.context.close();
});
