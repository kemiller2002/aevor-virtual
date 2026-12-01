// The pilot interface requirements that shipped without a spec naming them (WI-0131):
// AV-058 (the GM runs an exchange from one view; players inspect rules text in
// place), AV-086 (type roles and legible dice numerals) and AV-091 (card-kind
// treatments and face-down cards). Each runs against the rehearsal table.
import { expect, test } from "@playwright/test";
import { createRoom, hook, joinAs, open } from "./support.js";

/** Counts the document navigations a page makes, so "one view" can be asserted. */
const watchNavigation = (page) => {
  const seen = { count: 0 };
  page.on("framenavigated", (frame) => frame === page.mainFrame() && (seen.count += 1));
  return seen;
};

test.describe("AV-058: one view for the GM, rules text in place for players", () => {
  test("the GM runs a whole exchange without leaving the table (AV-058)", async ({ page }) => {
    await createRoom(page);
    await hook(page, "rehearseJoin");
    const here = await page.evaluate(() => {
      document.querySelector("#screen-table").dataset.mark = "same-view";
      return location.hash;
    });
    const navigations = watchNavigation(page);

    const encounter = page.locator("#section-encounter");
    await encounter.getByRole("button", { name: "Start the encounter" }).click();
    await encounter.getByRole("button", { name: "Reveal its card" }).click();
    await expect(encounter).toContainText("Every seat rolls 1d6 at the start of each exchange.");
    await page.getByLabel("Location").fill("The east stair");
    await page.getByRole("button", { name: "Update the scene" }).click();
    await expect(page.locator("#section-scene")).toContainText("The east stair");
    await hook(page, "rehearseOtherRolls");
    await page.getByRole("button", { name: "Open a reaction window on the latest roll" }).click();
    await hook(page, "rehearseAdaReacts");
    const windows = page.locator("#section-reactions");
    await expect(windows).toContainText("Ada passed");
    await windows.getByRole("button", { name: "Close the window" }).click();
    await windows.getByRole("button", { name: "Mark it resolved" }).click();
    await page.locator("#ruling").fill("The stair holds.");
    await page.getByRole("button", { name: "Record the ruling" }).click();
    await encounter.getByRole("button", { name: "Advance the exchange" }).click();
    await expect(encounter).toContainText("Exchange 2");
    await expect(page.locator("#section-history")).toContainText("The reaction window was resolved.");

    // Encounter, scene, roll, reactions, handouts and history were all in reach
    // on the one screen: no route change, no reload, the same document and screen.
    expect(await page.evaluate(() => location.hash)).toBe(here);
    expect(navigations.count).toBe(0);
    await expect(page.locator("#screen-table")).toHaveAttribute("data-mark", "same-view");
    await expect(page.locator("#screen-table h2")).toHaveText(["Encounter", "Creatures and groups", "Scene", "Roll", "Reactions", "Resolve and resources", "Latest results", "Handouts", "Latest events", "Player preview", "Seats", "Invite players", "Session"]);
  });

  test("the GM sees who holds how many cards, never the cards (AV-058, AV-061)", async ({ page }) => {
    await createRoom(page);
    await hook(page, "rehearseJoin");
    await hook(page, "rehearseOtherDraws");
    const seats = page.locator("#group-seats");
    await expect(seats).toContainText("Ada");
    await expect(seats).toContainText(/\d+ cards? in hand/);
    // The GM has no hand section of its own, and the seat list shows no card.
    await expect(page.locator("#section-hand")).toHaveCount(0);
    for (const name of ["Ember Strike", "Cold Reading", "Second Wind", "Borrowed Luck", "Steady Hand"]) {
      await expect(seats).not.toContainText(name);
    }
  });

  test("a player reads a card's rules text in place, and closing it leaves focus on the card (AV-058)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    const navigations = watchNavigation(page);
    const here = await page.evaluate(() => location.hash);
    const card = page.getByRole("button", { name: /Ember Strike/ });

    await card.focus();
    await page.keyboard.press("Enter");
    const inspection = page.locator("#inspection");
    await expect(inspection).toContainText("Add 2 to the total of a roll you made this exchange.");
    await expect(inspection).toContainText("Timing: After one of your rolls");
    // The hand, the roll controls and the history stay on the screen beside the rules text.
    await expect(page.locator("#section-hand .aevor-card-button")).toHaveCount(3);
    await expect(page.getByRole("button", { name: "Roll", exact: true })).toBeVisible();
    await expect(page.locator("#section-history")).toBeVisible();
    expect(await page.evaluate(() => location.hash)).toBe(here);

    // Keyboard: the card stays focused while it is open; Close puts focus back on it.
    await expect(card).toBeFocused();
    await inspection.getByRole("button", { name: "Close" }).focus();
    await page.keyboard.press("Enter");
    await expect(inspection).toHaveCount(0);
    await expect(card).toBeFocused();
    expect(navigations.count).toBe(0);
  });

  test("playing or discarding the inspected card leaves focus in the hand (AV-058)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await page.getByRole("button", { name: /Ember Strike/ }).click();
    await page.getByRole("button", { name: "Discard it" }).focus();
    await page.keyboard.press("Enter");
    await expect(page.locator("#section-hand .aevor-card-button")).toHaveCount(2);
    const within = await page.evaluate(() => document.querySelector("#section-hand")?.contains(document.activeElement) ?? false);
    expect(within, "focus stays inside the hand section").toBe(true);
  });

  test("the rules reference opens beside the table and the inspected card is still open on return (AV-058)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await page.getByRole("button", { name: /Ember Strike/ }).click();
    await page.getByRole("link", { name: "Print view" }).click();
    await expect(page.locator("#print-rules")).toContainText("Reaction window");
    await page.getByRole("link", { name: "Back to the table" }).click();
    await expect(page.locator("#screen-table")).toBeVisible();
    await expect(page.locator("#inspection")).toContainText("Ember Strike");
    await expect(page.getByRole("button", { name: /Ember Strike/ })).toHaveAttribute("aria-pressed", "true");
  });
});

/** The computed font family, size and weight of the first match. */
const typeOf = (page, selector) =>
  page.locator(selector).first().evaluate((el) => {
    const s = getComputedStyle(el);
    return { family: s.fontFamily, size: parseFloat(s.fontSize), weight: s.fontWeight };
  });

test.describe("AV-086: type roles and dice numerals", () => {
  test("display type is for the wordmark and short headings; the body face carries card effects, choices and history (AV-086)", async ({ page }) => {
    await open(page);
    const display = (await typeOf(page, ".aevor-wordmark__name")).family;
    for (const selector of ["h1"]) expect((await typeOf(page, selector)).family, selector).toBe(display);

    await joinAs(page, "table-7", "Bo");
    await page.getByRole("button", { name: "Roll", exact: true }).click();
    await page.getByRole("button", { name: /Ember Strike/ }).click();
    const body = (await typeOf(page, "#insp-effect")).family;
    expect(body).not.toBe(display);
    for (const selector of ["h1", "#section-hand h2", ".aevor-card__name"]) expect((await typeOf(page, selector)).family, selector).toBe(display);
    for (const selector of ["#insp-effect", ".aevor-choice span", "#section-history li", ".aevor-hint", ".aevor-button"]) {
      expect((await typeOf(page, selector)).family, selector).toBe(body);
    }
    // The display face is a serif stack and the body face a sans stack, so the roles read as different at a glance.
    expect(display).toMatch(/serif/);
    expect(body).toMatch(/sans-serif/);
  });

  test("1, 7, 6 and 9 stay apart in the dice face at the smallest size (AV-086)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await page.getByRole("button", { name: "Roll", exact: true }).click();
    await page.locator("#prefs summary").click();
    await page.getByLabel("Compact", { exact: true }).check();

    // The smallest size the dice face is set at, in the densest supported layout.
    const smallest = await page.evaluate(() => {
      const sizes = [".aevor-roll__total", ".aevor-roll__faces", ".aevor-resource__value"].flatMap((selector) =>
        [...document.querySelectorAll(selector)].map((el) => ({ family: getComputedStyle(el).fontFamily, weight: getComputedStyle(el).fontWeight, size: parseFloat(getComputedStyle(el).fontSize) })));
      return sizes.reduce((least, now) => (now.size < least.size ? now : least));
    });
    expect(smallest.size).toBeGreaterThanOrEqual(16);
    expect(smallest.family).toMatch(/serif/);

    const shapes = await page.evaluate(({ family, weight, size }) => {
      const side = 64;
      const draw = (digit) => {
        const canvas = document.createElement("canvas");
        canvas.width = side;
        canvas.height = side;
        const ctx = canvas.getContext("2d", { willReadFrequently: true });
        ctx.fillStyle = "#fff";
        ctx.fillRect(0, 0, side, side);
        ctx.fillStyle = "#000";
        ctx.font = `${weight} ${size}px ${family}`;
        ctx.textBaseline = "alphabetic";
        ctx.fillText(digit, 16, 40);
        const { data } = ctx.getImageData(0, 0, side, side);
        const ink = [];
        for (let i = 0; i < side * side; i += 1) ink.push(data[i * 4] < 128 ? 1 : 0);
        return ink;
      };
      const turned = (ink) => ink.slice().reverse();
      const digits = Object.fromEntries(["1", "7", "6", "9"].map((d) => [d, draw(d)]));
      const rows = (ink) => Array.from({ length: side }, (_, y) => ink.slice(y * side, (y + 1) * side).reduce((a, b) => a + b, 0)).filter((n) => n > 0);
      return { side, digits, turned9: turned(digits["9"]), oneRows: rows(digits["1"]) };
    }, smallest);

    const differ = (a, b) => {
      const ink = a.reduce((n, v, i) => n + (v || b[i] ? 1 : 0), 0);
      return a.reduce((n, v, i) => n + (v !== b[i] ? 1 : 0), 0) / ink;
    };
    const names = ["1", "7", "6", "9"];
    for (let i = 0; i < names.length; i += 1) {
      expect(shapes.digits[names[i]].some(Boolean), `${names[i]} has ink`).toBe(true);
      for (let j = i + 1; j < names.length; j += 1) {
        expect(differ(shapes.digits[names[i]], shapes.digits[names[j]]), `${names[i]} against ${names[j]}`).toBeGreaterThan(0.25);
      }
    }
    // 9 is not a 6 turned upside down, and 1 carries a foot serif (its base is wider than its stem).
    expect(differ(shapes.digits["6"], shapes.turned9)).toBeGreaterThan(0.1);
    expect(shapes.oneRows[shapes.oneRows.length - 1]).toBeGreaterThan(Math.min(...shapes.oneRows));
  });
});

/** The border a card kind is drawn with: style, width and corner shape, which survive forced colours. */
const borderOf = (locator) =>
  locator.evaluate((el) => {
    const s = getComputedStyle(el);
    return `${s.borderTopStyle} ${s.borderTopWidth} ${s.borderTopLeftRadius === "0px" ? "square" : "rounded"}`;
  });

test.describe("AV-091: card kinds and face-down cards", () => {
  test("personal, selected, encounter and printed kinds differ by text and by border shape (AV-091)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    const hand = page.locator("#section-hand .aevor-card-button");
    const personal = await borderOf(hand.first());
    await expect(hand.first()).toContainText("Personal");
    await hand.first().click();
    await expect(hand.first()).toHaveAttribute("aria-pressed", "true");
    await expect(hand.first()).toContainText("Selected");
    const selected = await borderOf(hand.first());
    const inspected = await borderOf(page.locator("#inspection"));
    await expect(page.locator("#inspection")).toContainText("Personal");

    const gm = await page.context().newPage();
    await createRoom(gm);
    await gm.getByRole("button", { name: "Start the encounter" }).click();
    await gm.getByRole("button", { name: "Reveal its card" }).click();
    const encounterCard = gm.locator("#section-encounter .aevor-card--encounter");
    await expect(encounterCard).toContainText("Encounter card");
    const encounter = await borderOf(encounterCard);

    expect(selected, "selected differs from personal").not.toBe(personal);
    expect(encounter, "encounter differs from personal").not.toBe(personal);
    expect(encounter, "encounter differs from the plain card in hand").not.toBe(inspected);
    expect(new Set([personal, selected, encounter]).size).toBe(3);
  });

  test("printed categories carry a word, a mark and a border of their own, and survive forced colours (AV-091)", async ({ page }) => {
    await createRoom(page);
    await page.emulateMedia({ forcedColors: "active" });
    await page.getByRole("link", { name: "Print view" }).click();
    const cards = page.locator(".aevor-printcard[data-category]");
    await expect(cards.first()).toBeVisible();
    const kinds = await cards.evaluateAll((els) =>
      els.map((el) => {
        const s = getComputedStyle(el);
        return { category: el.dataset.category, label: el.querySelector(".aevor-card__type")?.textContent.trim(), border: `${s.borderTopStyle} ${s.borderTopWidth}` };
      }));
    const byCategory = new Map(kinds.map((k) => [k.category, k]));
    expect(byCategory.size).toBeGreaterThanOrEqual(2);
    expect(new Set([...byCategory.values()].map((k) => k.border)).size, "one border per category").toBe(byCategory.size);
    expect(new Set([...byCategory.values()].map((k) => k.label)).size, "one label per category").toBe(byCategory.size);
    for (const k of byCategory.values()) expect(k.label.length).toBeGreaterThan(2);
  });

  test("a secret card is never given a face, and other seats' hands are only counted (AV-091, AV-061)", async ({ page }) => {
    await createRoom(page);
    await page.getByRole("button", { name: "Start the encounter" }).click();
    // The unrevealed encounter card has no face anywhere on the page.
    await expect(page.locator("#section-encounter .aevor-card")).toHaveCount(0);
    await expect(page.locator("#screen-table")).not.toContainText("Every seat rolls 1d6 at the start of each exchange.");
    await hook(page, "rehearseJoin");
    await hook(page, "rehearseOtherDraws");
    // Every secret card the page does show would be a back; the only such surface is the count.
    await expect(page.locator("#group-seats")).toContainText(/\d+ cards? in hand/);
    await expect(page.locator(".aevor-card--back, [data-card-back]")).toHaveCount(0);
  });
});
