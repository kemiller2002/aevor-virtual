// Helpers for the mock-table specs (WI-0210, DF-AEVOR-2026-0021).
//
// The mock table is the real host over in-memory stores with Aevor:Mock on
// (playwright.config.js starts it). It serves the page itself, so a seat opens
// `/?mock=<scenario>&seat=<gm|p1|p2>` on one origin, with no /api routing.
import { expect } from "@playwright/test";

export const mockOrigin = `http://127.0.0.1:${process.env.AEVOR_MOCK_PORT ?? 5601}`;

/** What every seat of a scenario is, as `/api/mock/scenarios/{key}/state` reports it. */
export const truth = async (request, scenario) => (await request.get(`${mockOrigin}/api/mock/scenarios/${scenario}/state`)).json();

/** Discards the mock rooms and rebuilds the scenario: the same hands, pile order and choices. */
export const reset = async (request, scenario) => {
  const response = await request.post(`${mockOrigin}/api/mock/scenarios/${scenario}/reset`);
  expect(response.status()).toBe(200);
  return response.json();
};

/** Faults waiting for the next matching request of a room, in order. */
export const arm = async (request, room, plan) => {
  const response = await request.post(`${mockOrigin}/api/mock/faults`, { data: { Room: room, Plan: plan } });
  expect(response.status()).toBe(204);
};

export const faults = async (request) => (await request.get(`${mockOrigin}/api/mock/faults`)).json();

const delivered = /\/api\/rooms\/[^/]+\/(events|snapshot|replay)(\?|$)/;

/**
 * A person at their own device, on the mock table: a fresh browser context,
 * opened through the scenario's address. Everything the host delivered to this
 * context (events, snapshots) is kept in `deliveries`, so a spec can check the
 * data as well as the screen.
 */
export const capture = (context) => {
  const deliveries = [];
  context.on("response", async (response) => {
    if (!delivered.test(response.url())) return;
    try {
      deliveries.push({ url: response.url(), status: response.status(), body: await response.text() });
    } catch {
      // A response cut off by a dropped connection has no body to keep.
    }
  });
  return deliveries;
};

export const mockSeat = async (browser, scenario, seat, options = {}) => {
  const context = await browser.newContext({ colorScheme: "light", ...options.context });
  const deliveries = capture(context);
  const page = await context.newPage();
  const problems = [];
  page.on("pageerror", (e) => problems.push(`script error: ${e.message}`));
  await page.goto(`${mockOrigin}/?mock=${scenario}&seat=${seat}${options.reset ? "&reset=1" : ""}`);
  await expect(page.locator("html")).toHaveAttribute("data-kernel", "running", { timeout: 30_000 });
  await expect(page.locator("#screen-table")).toBeVisible({ timeout: 30_000 });
  return { context, page, deliveries, problems, text: () => deliveries.map((d) => d.body).join("\n") };
};

/** The ids among `ids` that appear in `text`, whole: `#1` is not found inside `#12`. */
export const idsIn = (text, ids) => ids.filter((id) => new RegExp(`${id.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")}(?![0-9])`).test(text));
