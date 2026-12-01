// A narrow phone, enlarged text and keyboard-only play, on the mock table (WI-0210).
import { expect, test } from "@playwright/test";
import { mockSeat, reset } from "./mock-support.js";
import { standingBar } from "./support.js";

test.beforeEach(async ({ request }) => {
  await reset(request, "phone");
});

test("at 320 px with text at 200% the table meets the standing bar", async ({ browser }) => {
  const ann = await mockSeat(browser, "phone", "p1", { context: { viewport: { width: 320, height: 640 } } });
  await ann.page.addStyleTag({ content: "html { font-size: 200% !important; }" });
  await expect(ann.page.locator("#mock-banner")).toBeVisible();
  await standingBar(ann.page, "#screen-table");
  await ann.context.close();
});

test("a seat reacts to a roll with the keyboard alone", async ({ browser, request }) => {
  const ann = await mockSeat(browser, "phone", "p1", { context: { viewport: { width: 320, height: 640 } } });
  const page = ann.page;
  await page.addStyleTag({ content: "html { font-size: 200% !important; }" });
  await expect(page.locator("#section-reactions")).toContainText("Open", { timeout: 15_000 });

  const focusOn = async (matches, limit = 120) => {
    for (let i = 0; i < limit; i += 1) {
      await page.keyboard.press("Tab");
      if (await page.evaluate(matches)) return;
    }
    throw new Error("the control was not reachable by Tab");
  };
  // Tab to the first card of the hand and open it with Enter; then to the reaction button.
  await focusOn(() => document.activeElement?.closest("#section-hand") !== null && document.activeElement?.classList.contains("aevor-card-button"));
  await page.keyboard.press("Enter");
  await focusOn(() => document.activeElement?.textContent?.includes("React with the card you are inspecting"));
  await page.keyboard.press("Enter");
  await expect(page.locator("#section-reactions")).toContainText("Ann", { timeout: 15_000 });
  await expect(page.locator("#section-reactions")).not.toContainText("No reactions yet");
  expect(ann.problems).toEqual([]);
  await ann.context.close();
});
