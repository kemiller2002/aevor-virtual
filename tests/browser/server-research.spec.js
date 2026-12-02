// The research screens (AV-068, AV-066, AV-151, AV-141, AV-140, AV-071)
// against the real session host: a participant's consent choices, one-action
// flags, the game master's blind-playtest, uncertainty and observed-decision
// records, plain words for a seat that has not agreed, and nothing leaking to
// a seat that may not see it.
import { expect, test } from "@playwright/test";
import { clickWhenReady, createRoom, hostUrl, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

// A declined research action is a 422 by design: the browser logs it.
const unexpected = (who) => who.problems.filter((p) => !p.includes("favicon") && !p.includes("422") && !p.includes("Unprocessable"));

const joinFrom = async (gm, who, name) => {
  await ready(who.page, new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash);
  await who.page.getByLabel("Your display name").fill(name);
  await who.page.getByRole("button", { name: "Take a seat" }).click();
  await expect(who.page.getByText(`${name}, Player`)).toBeVisible({ timeout: 15_000 });
};

test("consent, flags and the game master's research records through the real host", async ({ browser, request }) => {
  test.setTimeout(240_000);
  const statement = await (await request.get(`${hostUrl}/api/privacy`)).json();
  const research = statement.Sections.find((s) => s.Id === "research").Points.slice(0, 2).join(" ");
  const gm = await person(browser);
  const ann = await person(browser);

  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  await joinFrom(gm, ann, "Ann");
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(ann.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });

  const mine = ann.page.locator("#section-research");
  const theirs = gm.page.locator("#section-research-gm");
  const said = mine.locator("#research-standing");

  // The wording is the host's own statement, and a player has no game master records.
  await expect(mine.locator("#research-statement")).toHaveText(research);
  await expect(ann.page.locator("#section-research-gm")).toHaveCount(0);
  await expect(mine.locator("#consent-summary")).toContainText("not chosen");

  // No consent: the flag is declined in plain words and play carries on.
  await clickWhenReady(mine.getByRole("button", { name: "I had to look up a rule" }));
  await expect(said).toContainText("not recorded", { timeout: 15_000 });
  await expect(said).toContainText("Play carries on");
  await clickWhenReady(ann.page.getByRole("button", { name: "Roll", exact: true }));
  await expect(ann.page.locator("#section-history")).toContainText("Ann rolled", { timeout: 15_000 });

  // Agreeing to share flags, then one action each, including the new kinds.
  await mine.getByLabel("my flags and the notes I add to them").check();
  await clickWhenReady(mine.getByRole("button", { name: "Record my choices" }));
  await expect(mine.locator("#consent-summary")).toContainText("my flags and the notes I add to them", { timeout: 15_000 });
  for (const kind of ["I had to look up a rule", "The table did a step a game master would do by hand", "This step is cumbersome on paper"]) {
    await clickWhenReady(mine.getByRole("button", { name: kind }));
    await expect(mine.locator("#my-flags li").filter({ hasText: kind })).toHaveCount(1, { timeout: 15_000 });
  }
  await expect(said).toContainText("recorded");
  await mine.getByLabel("Add a note to your latest flag").fill("The lookup took a minute.");
  await clickWhenReady(mine.getByRole("button", { name: "Add the note" }));
  await expect(mine.locator("#my-flags")).toContainText("Your note: The lookup took a minute.", { timeout: 15_000 });

  // Withdrawing is as plain as agreeing, and the choice is not a gate on play.
  await clickWhenReady(mine.getByRole("button", { name: "Withdraw all consent" }));
  await expect(mine.locator("#consent-summary")).toContainText("agreed to share nothing", { timeout: 15_000 });
  await clickWhenReady(mine.getByRole("button", { name: "Friction" }).or(mine.getByRole("button", { name: "Something got in the way" })));
  await expect(said).toContainText("not recorded", { timeout: 15_000 });

  // The game master's records: blind playtest, assistance, uncertainty, observed decisions.
  await expect(theirs.locator("#blind-form")).toBeVisible();
  await theirs.getByLabel("Declare a blind playtest of packet version").fill("Packet 1.2");
  await clickWhenReady(theirs.getByRole("button", { name: "Declare it" }));
  await expect(theirs.locator("#blind-text")).toHaveText("This room is a blind playtest of packet Packet 1.2.", { timeout: 15_000 });
  await expect(theirs.locator("#blind-form")).toHaveCount(0);
  await theirs.getByLabel("Author assistance given").fill("Explained the draw rule.");
  await clickWhenReady(theirs.getByRole("button", { name: "Record the assistance" }));
  await expect(theirs.locator("#assistance-list")).toContainText("Explained the draw rule.", { timeout: 15_000 });

  // Observed time is a timing record: declined plainly until the game master agrees to share timing.
  await theirs.getByLabel("A decision you observed").fill("Which door");
  await theirs.getByLabel("Seconds it took (optional)").fill("30");
  await clickWhenReady(theirs.getByRole("button", { name: "Record the decision" }));
  await expect(gm.page.locator("#section-research #research-standing")).toContainText("not recorded", { timeout: 15_000 });
  await gm.page.locator("#section-research").getByLabel("the timing of my actions and decisions").check();
  await gm.page.locator("#section-research").getByLabel("my flags and the notes I add to them").check();
  await clickWhenReady(gm.page.locator("#section-research").getByRole("button", { name: "Record my choices" }));
  await expect(gm.page.locator("#consent-summary")).toContainText("timing", { timeout: 15_000 });
  await theirs.getByLabel("Which one").fill("Rule 4.2");
  await theirs.getByLabel("Its exact text").fill("Draw until the table is satisfied.");
  await theirs.getByLabel("How you read it, and played on").fill("Draw two.");
  await clickWhenReady(theirs.getByRole("button", { name: "Flag it and keep playing" }));
  await expect(gm.page.locator("#section-history")).toContainText("Ruling: Draw two.", { timeout: 15_000 });

  await clickWhenReady(theirs.getByRole("button", { name: "Record the decision" }));
  await expect(theirs.locator("#observed-decisions")).toContainText("Which door: 30 s", { timeout: 15_000 });
  await theirs.getByLabel("A decision you observed").fill("Whether to flee");
  await clickWhenReady(theirs.getByRole("button", { name: "Not observed" }));
  await expect(theirs.locator("#observed-decisions")).toContainText("Whether to flee: Not observed", { timeout: 15_000 });
  await theirs.getByLabel("Seconds it took (optional)").fill("soon");
  await theirs.getByLabel("A decision you observed").fill("Bad seconds");
  await clickWhenReady(theirs.getByRole("button", { name: "Record the decision" }));
  await expect(gm.page.locator("#section-research #research-standing")).toContainText("whole seconds");
  await expect(theirs.locator("p.aevor-hint").first()).toContainText("1 uncertain passages flagged", { timeout: 15_000 });

  // Privacy: nothing of the game master's records reaches the player's device.
  for (const secret of ["Packet 1.2", "Explained the draw rule.", "Which door", "Whether to flee", "Draw until the table is satisfied.", "Rule 4.2"]) {
    await expect(ann.page.locator("body")).not.toContainText(secret);
  }

  for (const [who, part] of [[ann, "#section-research"], [gm, "#section-research"], [gm, "#section-research-gm"]]) {
    await standingBar(who.page, part);
  }
  expect(unexpected(ann)).toEqual([]);
  expect(unexpected(gm)).toEqual([]);
  await gm.context.close();
  await ann.context.close();
});

test("the keyboard alone reaches every research control", async ({ browser }) => {
  test.setTimeout(120_000);
  const gm = await person(browser);
  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible({ timeout: 15_000 });
  const section = gm.page.locator("#section-research");
  await section.getByLabel("my flags and the notes I add to them").focus();
  await gm.page.keyboard.press("Space");
  // Three more scopes, then the experience group (one tab stop: its checked radio), then the button.
  for (let i = 0; i < 5; i++) await gm.page.keyboard.press("Tab");
  await expect(section.getByRole("button", { name: "Record my choices" })).toBeFocused();
  await gm.page.keyboard.press("Enter");
  await expect(section.locator("#consent-summary")).toContainText("my flags", { timeout: 15_000 });
  await gm.context.close();
});
