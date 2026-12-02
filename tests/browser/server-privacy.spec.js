// The host's participant statement (AV-064, WI-0141): what is saved for play,
// who can see it, how long it is kept and how deletion works, read from the
// real host's GET /api/privacy and shown before joining and at the table.
import { expect, test } from "@playwright/test";
import { hostUrl, open, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

/** The statement exactly as the host serves it. */
const served = async (request) => (await request.get(`${hostUrl}/api/privacy`)).json();

/**
 * Every section title is a heading, and each of its points is an item of the list under it.
 * A section longer than the page's point slots continues in a further part ("..., continued").
 */
const showsStatement = async (region, statement) => {
  const escaped = (title) => title.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");

  for (const section of statement.Sections) {
    const heading = new RegExp(`^${escaped(section.Title)}(, continued)?$`);
    const parts = region.locator(".aevor-privacy__part").filter({ has: region.page().getByRole("heading", { name: heading }) });
    expect(await parts.count()).toBe(Math.ceil(section.Points.length / 8));
    await expect(region.page().getByRole("heading", { name: section.Title, exact: true })).toHaveCount(1);
    await expect(parts.getByRole("listitem")).toHaveText(section.Points);
  }
};

test("AV-064 the landing and join pages show the host's privacy statement as a list per section", async ({ browser, request }) => {
  test.setTimeout(120_000);
  const statement = await served(request);
  expect(statement.Sections.length).toBeGreaterThan(0);
  const guest = await person(browser);

  await ready(guest.page, "#/");
  const landing = guest.page.getByRole("complementary", { name: statement.Title });
  await expect(landing.getByRole("heading", { level: 2, name: statement.Title })).toBeVisible({ timeout: 15_000 });
  await showsStatement(landing, statement);
  await standingBar(guest.page, "#privacy");

  await ready(guest.page, "#/join/some-room?invite=abc");
  await expect(guest.page.locator("#screen-join")).toBeVisible();
  await showsStatement(guest.page.getByRole("complementary", { name: statement.Title }), statement);

  expect(guest.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
  await guest.context.close();
});

test("AV-064 at the table the statement is one keyboard step away, in a disclosure", async ({ browser, request }) => {
  test.setTimeout(120_000);
  const statement = await served(request);
  const gm = await person(browser);
  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });

  const summary = gm.page.locator("#privacy-details summary");
  await expect(summary).toHaveText(statement.Title);
  await expect(gm.page.locator("#privacy-details .aevor-privacy__part").first()).toBeHidden();
  await summary.focus();
  await gm.page.keyboard.press("Enter");
  await showsStatement(gm.page.locator("#privacy-details"), statement);
  await standingBar(gm.page, "#privacy");

  expect(gm.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
  await gm.context.close();
});

test("AV-064 the practice table asks no host and shows no statement", async ({ page }) => {
  const asked = [];
  page.on("request", (r) => r.url().includes("/api/") && asked.push(r.url()));
  await open(page, "#/");
  await expect(page.locator("#screen-landing")).toBeVisible();
  await expect(page.locator("#privacy")).toHaveCount(0);
  expect(asked).toEqual([]);
});
