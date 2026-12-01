// The creator chooses a starter revision, or none (decision 14): the create
// page offers a Rules selector that defaults to "Default (current starter)"
// and sends no revision unless one is chosen.
import { expect, test } from "@playwright/test";
import { serverPerson as person, serverReady as ready, standingBar } from "./support.js";

const createAs = async (who, name, choose) => {
  const bodies = [];
  who.page.on("request", (r) => r.method() === "POST" && r.url().endsWith("/api/rooms") && bodies.push(r.postData() ?? ""));
  await ready(who.page, "#/create");
  const rules = who.page.getByLabel("Rules");
  await expect(rules).toBeVisible({ timeout: 15_000 });
  await expect(rules.locator("option").first()).toHaveText("Default (current starter)");
  await expect(rules).toHaveValue("");
  if (choose) await rules.selectOption({ label: choose });
  await who.page.getByLabel("Session name").fill(name);
  await who.page.getByRole("button", { name: "Create the room" }).click();
  await expect(who.page.getByRole("heading", { level: 1, name })).toBeVisible({ timeout: 15_000 });
  expect(bodies).toHaveLength(1);
  return JSON.parse(bodies[0]);
};

test("decision 14 the default sends no revision and gets revision 2; a chosen revision is honored", async ({ browser }) => {
  test.setTimeout(180_000);
  const plain = await person(browser);
  const chosen = await person(browser);

  // The selector is reachable and accessible before anything is created.
  await ready(plain.page, "#/create");
  await expect(plain.page.getByLabel("Rules")).toBeVisible({ timeout: 15_000 });
  await standingBar(plain.page, "#create-form");

  const body = await createAs(plain, "Default night", null);
  expect(Object.keys(body).sort()).toEqual(["DisplayName", "Name"]);
  await expect(plain.page.locator("#package-label")).toHaveText(/aevor-starter, revision 2\)/, { timeout: 15_000 });

  const explicit = await createAs(chosen, "Explicit night", "Aevor starter (provisional), revision 4");
  expect(explicit.Rules).toEqual({ Package: "aevor-starter", Revision: 4 });
  await expect(chosen.page.locator("#package-label")).toHaveText(/aevor-starter, revision 4\)/, { timeout: 15_000 });

  for (const who of [plain, chosen]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});
