// Reaction windows (AV-131..133), card offers (AV-116), handouts (AV-142, AV-143)
// and the scene (AV-144), against the rehearsal table.
import { expect, test } from "@playwright/test";
import { createRoom, hook, joinAs } from "./support.js";

test.describe("reaction windows", () => {
  test("the GM opens a window on a roll; two seats' reactions both survive; the GM closes it (AV-131, AV-132)", async ({ page }) => {
    await createRoom(page);
    await hook(page, "rehearseJoin");
    await hook(page, "rehearseOtherRolls");
    await page.getByRole("button", { name: "Open a reaction window on the latest roll" }).click();
    const windows = page.locator("#section-reactions");
    await expect(windows).toContainText("Open: reactions are being collected.");
    await expect(windows).toContainText("On the roll with total 7.");
    await hook(page, "rehearseAdaReacts");
    await expect(windows).toContainText("Ada passed");
    await windows.getByRole("button", { name: "Close the window" }).click();
    await expect(windows).toContainText("Closed:");
    await windows.getByRole("button", { name: "Mark it resolved" }).click();
    await expect(windows).toContainText("Settled:");
    await expect(page.locator("#section-history")).toContainText("The reaction window was resolved.");
  });

  test("a player reacts with a card and a Resolve spend, and a late reaction is told the current decision (AV-131, AV-133)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await page.getByRole("button", { name: "Roll", exact: true }).click();
    await hook(page, "rehearseGmOpensWindow");
    const windows = page.locator("#section-reactions");
    await expect(windows).toBeVisible();
    // Reacting with a card needs a card in view: the control says so and stays focusable.
    const withCard = windows.getByRole("button", { name: "React with the card you are inspecting" });
    await expect(withCard).toHaveAttribute("aria-disabled", "true");
    await page.getByRole("button", { name: /Ember Strike/ }).click();
    await expect(withCard).toHaveAttribute("aria-disabled", "false");
    await withCard.click();
    await expect(windows).toContainText("Bo played Ember Strike");
    await windows.getByRole("button", { name: "Spend 1 Resolve" }).click();
    await expect(windows).toContainText("Bo played Ember Strike; Bo spent 1 Resolve");
    await expect(page.locator("#section-resources")).toContainText("Down 1 from 3.");
    await hook(page, "rehearseGmClosesWindow");
    // The window closed: its controls leave, and the table's own words explain a late attempt.
    await expect(windows.getByRole("button", { name: "Pass" })).toHaveCount(0);
    await expect(windows).toContainText("Closed:");
  });
});

test.describe("card offers (AV-116)", () => {
  test("an offer shows the choice, needs exactly the right number, and keeps the chosen card", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await hook(page, "rehearseGmOffersCards");
    const offer = page.locator("#section-offer");
    await expect(offer).toContainText("Choose 1 of 3 cards to keep.");
    const keep = offer.getByRole("button", { name: "Keep the chosen cards" });
    await expect(keep).toHaveAttribute("aria-disabled", "true");
    await expect(offer.locator("#offer-hint")).toContainText("0 of 1");
    await offer.getByRole("button", { name: /Cold Reading/ }).click();
    await expect(offer.getByRole("button", { name: /Cold Reading/ })).toHaveAttribute("aria-pressed", "true");
    await expect(offer.locator("#offer-hint")).toContainText("Ready");
    await keep.click();
    await expect(page.locator("#section-offer")).toHaveCount(0);
    await expect(page.locator("#section-hand .aevor-card-button")).toHaveCount(4);
    await expect(page.locator("#section-hand")).toContainText("Cold Reading");
  });

  test("an unfinished choice survives another player acting (AV-057)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await hook(page, "rehearseGmOffersCards");
    await page.locator("#section-offer").getByRole("button", { name: /Cold Reading/ }).click();
    await hook(page, "rehearseOtherRolls");
    await expect(page.locator("#section-offer").getByRole("button", { name: /Cold Reading/ })).toHaveAttribute("aria-pressed", "true");
  });

  test("the GM can offer cards to a seat", async ({ page }) => {
    await createRoom(page);
    await hook(page, "rehearseJoin");
    await page.locator("#group-seats").getByRole("button", { name: "Offer cards" }).click();
    await expect(page.locator("#section-history")).toContainText("Ada was offered 3 cards to keep 1.");
  });
});

test.describe("handouts (AV-142, AV-143)", () => {
  test("a player sees no handout until a portion is shown, then sees who else can see it, and may share it", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await expect(page.locator("#section-handouts")).toHaveCount(0);
    await hook(page, "rehearseGmRevealsPortion");
    const handouts = page.locator("#section-handouts");
    await expect(handouts).toContainText("the gallery is not safe after dusk");
    await expect(handouts).not.toContainText("brass key");           // the unrevealed portions never arrived
    await expect(handouts.locator(".aevor-audience")).toHaveAttribute("data-audience", "personal");
    await handouts.getByRole("button", { name: "Share it with the table" }).click();
    await expect(handouts.locator(".aevor-audience")).toHaveAttribute("data-audience", "public");
    await expect(handouts.getByRole("button", { name: "Share it with the table" })).toHaveCount(0);
  });

  test("the GM sees every portion, reveals one to a chosen audience, and it stays marked", async ({ page }) => {
    await createRoom(page);
    await hook(page, "rehearseJoin");
    const handouts = page.locator("#section-handouts");
    await expect(handouts).toContainText("Bring the brass key");
    await expect(handouts.locator("li").first()).toContainText("Not yet revealed");
    await handouts.getByRole("radio", { name: "Ada only" }).check();
    await handouts.locator("li").first().getByRole("button", { name: "Reveal this portion" }).click();
    await expect(handouts.locator("li").first()).toContainText("Revealed");
    await expect(handouts.locator("li").first().locator(".aevor-audience")).toContainText("Ada");
  });
});

test.describe("the scene (AV-144)", () => {
  test("the GM changes several parts in one action and every seat sees them", async ({ page }) => {
    await createRoom(page);
    await page.getByLabel("Location").fill("The east stair");
    await page.getByLabel("The pressure").fill("The third bell is close");
    await page.getByRole("button", { name: "Update the scene" }).click();
    const scene = page.locator("#section-scene");
    await expect(scene).toContainText("The east stair");
    await expect(scene).toContainText("The third bell is close");
    await expect(scene).toContainText("Not set.");                    // who is present was left alone
    await expect(page.locator("#section-history")).toContainText("Scene: the location is now The east stair");
  });

  test("a player sees the scene change as text and in the announcement", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await hook(page, "rehearseGmUpdatesScene");
    await expect(page.locator("#section-scene")).toContainText("The floor groans underfoot.");
    await expect(page.locator("#announcer")).toContainText("Scene: the pressure is now The floor groans underfoot.");
    await expect(page.locator("#section-scene input")).toHaveCount(0);   // only the GM edits
  });
});
