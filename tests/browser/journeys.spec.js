// The first playable screens end to end, against the rehearsal table:
// M1 (create), M2 (join), M3 (roll), M4 (draw and inspect), M6 (GM exchange).
import { expect, test } from "@playwright/test";
import { createRoom, joinAs, open, openRehearsal, rehearse, watch } from "./support.js";

test("a GM creates a room, and copies the join link (AV-001)", async ({ page, context, browserName }) => {
  test.skip(browserName !== "chromium", "reading the clipboard back needs Chromium's clipboard permissions");
  await context.grantPermissions(["clipboard-read", "clipboard-write"]);
  const problems = watch(page);
  await createRoom(page);
  await expect(page.getByText("Marlowe, Game master")).toBeVisible();
  await page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(page.locator("#link-note")).toHaveText("Join link copied.");
  const link = await page.evaluate(() => navigator.clipboard.readText());
  expect(link).toMatch(/#\/join\/table-\d+$/);
  // The shareable address names the room and no credential (AV-154).
  expect(link).not.toMatch(/credential|token|secret/i);
  expect(problems).toEqual([]);
});

test("creating without a name says what is missing", async ({ page }) => {
  await open(page, "#/create");
  await page.getByRole("button", { name: "Create the room" }).click();
  await expect(page.getByRole("alert")).toContainText("Name the session");
});

test("a player joins from a link, chooses a name and takes a seat (AV-002)", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  await expect(page.getByText("Bo, Player")).toBeVisible();
  await expect(page.locator("#section-hand .aevor-card-button")).toHaveCount(3);
  // The address is the shareable room, with the seat chosen by this device only.
  expect(page.url()).toContain("#/room/table-7");
});

test("a joining player whose name is taken stays distinguishable (AV-002)", async ({ page }) => {
  await open(page, "#/join/table-7");
  await page.getByLabel("Your display name").fill("Marlowe");
  await page.getByRole("button", { name: "Take a seat" }).click();
  await expect(page.getByText("Marlowe (2), Player")).toBeVisible();
});

test("the table follows a stable order on the player screen (AV-088)", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  const headings = await page.locator("#screen-table h2").allTextContents();
  expect(headings).toEqual(["Encounter", "Scene", "Your hand", "Roll", "Resolve and resources", "Latest results", "Latest events"]);
});

test("a roll shows its total, faces, modifier and audience (AV-093, AV-092)", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  await page.getByRole("button", { name: "Roll", exact: true }).click();
  const roll = page.locator("#section-rolls li").first();
  await expect(roll).toContainText("Faces: 4 + 3");
  await expect(roll.locator(".aevor-roll__total")).toHaveText("7");
  await expect(roll).toContainText("Modifier: none");
  await expect(roll).toContainText("Public: everyone at the table");
  await expect(page.locator("#standing")).toHaveAttribute("data-state", "confirmed");
});

test("a reroll leaves the original result identifiable (AV-093)", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  await page.getByRole("button", { name: "Roll", exact: true }).click();
  await page.locator("#section-rolls").getByRole("button", { name: "Reroll" }).click();
  const results = page.locator("#section-rolls li");
  await expect(results).toHaveCount(2);
  await expect(results.first()).toContainText("Reroll");
  await expect(results.nth(1)).toContainText("Original roll, replaced by a reroll");
  await expect(results.nth(1)).toContainText("Faces: 4 + 3");
});

test("the audience is previewed beside the roll control and a private roll is labelled (AV-092)", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  await page.getByLabel("Personal: only you").check();
  await expect(page.locator("#roll-preview")).toContainText("Only you");
  await page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(page.locator("#section-rolls li").first()).toContainText("Only you");
});

test("a card can be inspected in full and played with buttons only (AV-053, AV-090)", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  await page.getByRole("button", { name: /Ember Strike/ }).click();
  const card = page.locator("#inspection");
  await expect(card).toContainText("Add 2 to the total of a roll you made this exchange.");
  await expect(card).toContainText("Timing: After one of your rolls");
  await expect(card).toContainText("Cost: 1 Resolve");
  await expect(page.getByRole("button", { name: /Ember Strike/ })).toHaveAttribute("aria-pressed", "true");
  await card.getByRole("button", { name: "Play this card" }).click();
  await expect(page.locator("#section-history")).toContainText("Bo played Ember Strike.");
  await expect(page.locator("#section-hand .aevor-card-button")).toHaveCount(2);
});

test("a long effect is fully readable in the inspection view (AV-090)", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  await page.getByRole("button", { name: "Draw a card" }).click();
  await page.getByRole("button", { name: "Draw a card" }).click();
  await page.getByRole("button", { name: /Borrowed Luck/ }).click();
  await expect(page.locator("#insp-effect")).toContainText("even if the card was face down.");
});

test("Resolve is shown with its name, value and change in text (AV-094)", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  await expect(page.locator("#section-resources")).toContainText("Bo: Resolve");
  await expect(page.locator("#section-resources")).toContainText("Up 3 from 0.");
});

test("the GM runs an exchange from one view, in distinct groups (AV-089)", async ({ page }) => {
  await createRoom(page);
  const encounter = page.locator("#section-encounter");
  await encounter.getByRole("button", { name: "Start the encounter" }).click();
  await expect(encounter).toContainText("The Collapsing Gallery");
  await encounter.getByRole("button", { name: "Reveal its card" }).click();
  await expect(encounter).toContainText("Every seat rolls 1d6 at the start of each exchange.");
  await encounter.getByRole("button", { name: "Advance the exchange" }).click();
  await expect(encounter).toContainText("Exchange 2");
  await encounter.getByRole("button", { name: "End the encounter" }).click();
  await expect(encounter).toContainText("No encounter is running.");
  // Seat administration and session ending are separate groups after the encounter.
  const order = await page.locator("#screen-table h2").allTextContents();
  expect(order.indexOf("Encounter")).toBeLessThan(order.indexOf("Seats"));
  expect(order.indexOf("Seats")).toBeLessThan(order.indexOf("Session"));
  await expect(page.locator("#group-seats")).not.toHaveClass(/aevor-section--end/);
});

test("ending the session asks first and then refuses play (AV-089, AV-095)", async ({ page }) => {
  await createRoom(page);
  await page.getByRole("button", { name: "End the session" }).click();
  await expect(page.getByRole("alertdialog")).toContainText("End this session for everyone?");
  await page.getByRole("button", { name: "Keep playing" }).click();
  await expect(page.getByRole("alertdialog")).toHaveCount(0);
  await page.getByRole("button", { name: "End the session" }).click();
  await page.getByRole("button", { name: "Yes, end it" }).click();
  const roll = page.getByRole("button", { name: "Roll", exact: true });
  await expect(roll).toHaveAttribute("aria-disabled", "true");
  await expect(page.locator("#roll-reason")).toContainText("The session has ended.");
});

test("a pending, a rejected and a disconnected state are each shown and persist (AV-046, AV-096)", async ({ page }) => {
  await joinAs(page, "table-7", "Bo");
  await openRehearsal(page);
  await rehearse(page, "Hold the table's answers");
  await page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(page.locator("#standing")).toHaveAttribute("data-state", "pending");
  // The pending action explains why further play waits, in words.
  await expect(page.locator("#roll-reason")).toContainText("Waiting for the table to confirm");
  await rehearse(page, "Drop the connection");
  await expect(page.locator("#connection")).toContainText("Disconnected");
  await expect(page.locator("#standing")).toHaveAttribute("data-state", "unknown");
  await rehearse(page, "Reconnect");
  await expect(page.locator("#connection")).toHaveCount(0);
  await expect(page.locator("#standing")).toHaveAttribute("data-state", "confirmed");
  await expect(page.locator("#section-rolls li")).toHaveCount(1);   // resolved by id, not resent
  await rehearse(page, "Refuse my next action");
  await page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(page.locator("#standing")).toHaveAttribute("data-state", "rejected");
  await expect(page.locator("#standing")).toContainText("The table did not accept that");
});

test("empty states explain themselves (AV-057)", async ({ page }) => {
  await createRoom(page);
  await expect(page.getByText("No encounter is running.")).toBeVisible();
  await expect(page.getByText("No dice have been rolled yet.")).toBeVisible();
});

test("the GM previews a sample player's screen before anyone joins, under the same visibility (AV-139)", async ({ page }) => {
  await createRoom(page);
  await page.getByRole("button", { name: "Show or hide the player preview" }).click();
  const preview = page.locator("#preview-body");
  await expect(preview).toContainText("0 dice results visible to this player.");
  await page.getByLabel("GM only").check();
  await page.getByRole("button", { name: "Roll", exact: true }).click();
  // The GM sees the roll; the sample player is told only that something is withheld.
  await expect(page.locator("#section-rolls li")).toHaveCount(1);
  await expect(preview).toContainText("0 dice results visible to this player.");
  await expect(preview).toContainText("2 events are withheld from players");
  await expect(preview).not.toContainText("rolled");
});
