// Every page loads every resource it references and raises no script error,
// and the engine starts behind a branded loading state (AV-087).
import { expect, test } from "@playwright/test";
import { home, open, watch } from "./support.js";

test("the page loads every resource it references and raises no error", async ({ page }) => {
  const problems = watch(page);
  await open(page);
  await page.waitForLoadState("networkidle");
  expect(problems).toEqual([]);
});

test("the landing offers a clear route to create or join (AV-087)", async ({ page }) => {
  await open(page);
  await expect(page.getByRole("heading", { level: 1, name: "Aevor Virtual" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Create a room" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Join a room" })).toBeVisible();
});

test("a branded loading state shows before the engine starts (AV-087)", async ({ page }) => {
  // Hold the WebAssembly runtime back: the page must still say what it is doing.
  await page.route("**/_framework/dotnet.js", () => new Promise(() => {}));
  // Not "load": that waits for the held runtime, which is the point.
  await page.goto(home, { waitUntil: "domcontentloaded" });
  const loading = page.locator("#loading");
  await expect(loading).toBeVisible();
  await expect(loading).toContainText("Aevor Virtual");
  await expect(loading).toContainText("Setting up the table");
});

test("a failed start keeps the room and offers recovery (AV-087)", async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("aevor.room.table-9", "Gallery night"));
  await page.route("**/_framework/dotnet.js", (route) => route.abort());
  await page.goto(`${home}#/room/table-9`);
  const failed = page.locator("#load-failed");
  await expect(failed).toBeVisible();
  await expect(failed).toContainText("Gallery night");
  await expect(failed.getByRole("button", { name: "Try again" })).toBeVisible();
});
