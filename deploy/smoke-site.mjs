// Drives the deployed page in Chromium: create a room through the page, which
// reaches /api on its own origin. BASE is the host's address.
import { existsSync } from "node:fs";
import { chromium } from "@playwright/test";

const preinstalled = "/opt/pw-browsers/chromium";
const browser = await chromium.launch(existsSync(preinstalled) ? { executablePath: preinstalled } : {});
try {
  const page = await browser.newPage();
  const cross = [];
  page.on("request", (r) => !r.url().startsWith(process.env.BASE) && !r.url().startsWith("data:") && cross.push(r.url()));
  await page.goto(`${process.env.BASE}/#/create`.replace(/\/#/, "/src/kernel/index.html#"));
  await page.getByLabel("Session name").fill("Browser night");
  await page.getByLabel("Your display name").fill("Marlowe");
  await page.getByRole("button", { name: "Create the room" }).click();
  await page.getByRole("heading", { level: 1, name: "Browser night" }).waitFor({ timeout: 30000 });
  if (cross.length) throw new Error(`the page called another origin: ${cross.length} request(s)`);
} finally {
  await browser.close();
}
