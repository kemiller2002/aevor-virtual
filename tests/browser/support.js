// Shared helpers for the Aevor browser specs.
import { expect } from "@playwright/test";

// The practice table is scripted in the page (AV-138); the server specs open `serverHome`.
export const home = "/src/kernel/index.html?practice";
export const serverHome = "/src/kernel/index.html";

// Requests the server specs' own route answered from the real host, with what the
// host answered: set once the whole body has been read, before it is handed to the page.
const fulfilled = new WeakMap();

/**
 * Whether a page-level `requestfailed` is a real failure.
 *
 * Chromium sometimes reports a request as `net::ERR_ABORTED` after the page has
 * received and used its complete answer. Traces of two CI failures of
 * server-summary.spec.js (runs for #81 and #86) show it: the page-level entry has
 * status 200 but `receive`, body size and content size of -1, while the
 * context-level entry of the very same request is a 200 with its full body
 * (1191 bytes), and the spec went on to read the summary from it. The first
 * summary request was flagged in one run and the second in the other, so it is
 * not the app superseding a request (the engine sends no cancellations and Limen
 * aborts only on its timeout, on dispose or on a cancellation). It is ignored
 * only when the failure is ERR_ABORTED, our route fulfilled the request, the host
 * answered below 400, and the whole body was read. Everything else, including an
 * abort with no answer, a 4xx/5xx and any other network error, is still reported.
 */
export const classifyFailure = (errorText, answer) =>
  errorText === "net::ERR_ABORTED" && answer !== undefined && answer.status < 400 && answer.bytes > 0 ? "ignore" : "report";

/** Collects script errors, failed requests and console errors, so a spec can assert there were none. */
export const watch = (page) => {
  const problems = [];
  page.on("response", (r) => r.status() >= 400 && problems.push(`${r.status()} ${r.url()}`));
  page.on("requestfailed", (r) => {
    const answer = fulfilled.get(r);
    if (classifyFailure(r.failure()?.errorText, answer) === "ignore") {
      console.log(`ignored ERR_ABORTED on a completed request: ${r.url()} (${answer.status}, ${answer.bytes} bytes)`);
    } else {
      problems.push(`failed ${r.url()}`);
    }
  });
  page.on("pageerror", (e) => problems.push(`script error: ${e.message}`));
  page.on("console", (m) => m.type() === "error" && problems.push(`console error: ${m.text()}`));
  return problems;
};

/**
 * Clicks a control only while it is enabled, deciding and clicking in one page task.
 *
 * After any page of events the client holds shared actions back until an empty
 * catch-up confirms it is current (AV-126), and marks the control `aria-disabled`
 * with its reason. A click in that gap is declined ("Catching up with the table"),
 * which is intended; a person sees the control disabled and clicks again. A test
 * driving two seats at machine speed cannot: checking the attribute and then
 * clicking leaves a gap in which the next poll can close the gate again (seen in CI
 * for the "Roll" and "Flag it" clicks of server-summary.spec.js). The attribute and
 * the engine's state change together, so testing it and clicking in the same task
 * sends the click to exactly the state the attribute describes.
 */
export const clickWhenReady = async (locator) => {
  // As a click would, wait for the control to be shown; a hidden one must not be clicked.
  await locator.waitFor({ state: "visible", timeout: 15_000 });
  await expect
    .poll(
      () =>
        locator.evaluate((element) => {
          if (element.getAttribute("aria-disabled") === "true") return false;
          element.click();
          return true;
        }),
      { timeout: 15_000, intervals: [50, 100, 250] }
    )
    .toBe(true);
};

/** Opens the page and waits for the engine to have projected its first view. */
export const open = async (page, hash = "") => {
  await page.goto(`${home}${hash}`);
  await expect(page.locator("html")).toHaveAttribute("data-kernel", "running", { timeout: 30_000 });
  await expect(page.locator("#loading")).toBeHidden();
};

/** A game master creates a room; leaves the page on the table. */
export const createRoom = async (page, session = "Gallery night", gm = "Marlowe") => {
  await open(page, "#/create");
  await page.getByLabel("Session name").fill(session);
  await page.getByLabel("Your display name").fill(gm);
  await page.getByRole("button", { name: "Create the room" }).click();
  await expect(page.getByRole("heading", { level: 1, name: session })).toBeVisible();
};

/** A player takes a seat from a join link in the same rehearsal. */
export const joinAs = async (page, room, name) => {
  await open(page, `#/join/${room}`);
  await page.getByLabel("Your display name").fill(name);
  await page.getByRole("button", { name: "Take a seat" }).click();
  await expect(page.locator("#screen-table")).toBeVisible();
};

export const rehearse = (page, name) => page.getByRole("button", { name }).click({ force: true });

/** Opens the rehearsal controls, which sit in a closed disclosure. */
export const openRehearsal = (page) => page.locator("#rehearsal summary").click();

/**
 * Fires a rehearsal control without moving focus to it, as another person's
 * action would not: the controls sit in a closed disclosure.
 */
export const hook = (page, event) => page.locator(`[data-event="${event}"]`).dispatchEvent("click");

// The real session host the server specs drive (playwright.config.js starts it).
export const hostUrl = `http://127.0.0.1:${process.env.AEVOR_HOST_PORT ?? 5088}`;

/**
 * A person at their own device against the real host: a fresh browser context
 * whose `/api` requests go to the host, as a one-origin deployment would.
 */
export const serverPerson = async (browser) => {
  const context = await browser.newContext({ colorScheme: "light" });
  await context.route("**/api/**", async (route) => {
    const url = new URL(route.request().url());
    const answer = await route.fetch({ url: `${hostUrl}${url.pathname}${url.search}` });
    fulfilled.set(route.request(), { status: answer.status(), bytes: (await answer.body()).length });
    await route.fulfill({ response: answer });
  });
  await context.grantPermissions(["clipboard-read", "clipboard-write"]);
  const page = await context.newPage();
  return { context, page, problems: watch(page) };
};

/** Opens the server-backed page at a route and waits for the engine to run. */
export const serverReady = async (page, hash) => {
  await page.goto(`${serverHome}${hash}`);
  await expect(page.locator("html")).toHaveAttribute("data-kernel", "running", { timeout: 30_000 });
};

/**
 * The standing bar for a part of the page: WCAG 2.2 AA by axe, then at 320 CSS px
 * with 200% text, forced colours and reduced motion, every button and field in it
 * is at least 44 px tall and inside the page, and nothing scrolls sideways.
 */
export const standingBar = async (page, selector) => {
  const { readFileSync } = await import("node:fs");
  const { createRequire } = await import("node:module");
  await page.addScriptTag({ content: readFileSync(createRequire(import.meta.url).resolve("axe-core/axe.min.js"), "utf8") });
  const found = await page.evaluate(async (target) => {
    // eslint-disable-next-line no-undef
    const result = await axe.run(document.querySelector(target), { runOnly: { type: "tag", values: ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"] } });
    return result.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`);
  }, selector);
  expect(found).toEqual([]);
  const size = page.viewportSize();
  await page.emulateMedia({ forcedColors: "active", reducedMotion: "reduce" });
  await page.setViewportSize({ width: 320, height: 640 });
  await page.addStyleTag({ content: "html { font-size: 200% !important; }" });
  for (const control of await page.locator(selector).locator("button, input:not([type=radio]):not([type=checkbox]), a.aevor-button, label.aevor-choice").all()) {
    if (!(await control.isVisible())) continue;
    const box = await control.boundingBox();
    const name = (await control.getAttribute("id")) ?? (await control.innerText());
    expect(box.height, name).toBeGreaterThanOrEqual(44);
    expect(box.x, `${name} starts inside the page`).toBeGreaterThanOrEqual(0);
    expect(box.x + box.width, `${name} ends inside the page`).toBeLessThanOrEqual(320.5);
  }
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
  await page.emulateMedia({ forcedColors: "none", reducedMotion: "no-preference" });
  if (size) await page.setViewportSize(size);
};
