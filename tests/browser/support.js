// Shared helpers for the Aevor browser specs.
import { expect } from "@playwright/test";

// The practice table is scripted in the page (AV-138); the server specs open `serverHome`.
export const home = "/src/kernel/index.html?practice";
export const serverHome = "/src/kernel/index.html";

/** Collects script errors, failed requests and console errors, so a spec can assert there were none. */
export const watch = (page) => {
  const problems = [];
  page.on("response", (r) => r.status() >= 400 && problems.push(`${r.status()} ${r.url()}`));
  page.on("requestfailed", (r) => problems.push(`failed ${r.url()}`));
  page.on("pageerror", (e) => problems.push(`script error: ${e.message}`));
  page.on("console", (m) => m.type() === "error" && problems.push(`console error: ${m.text()}`));
  return problems;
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
    await route.fulfill({ response: await route.fetch({ url: `${hostUrl}${url.pathname}${url.search}` }) });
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
