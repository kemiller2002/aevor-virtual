// Accessibility and presentation (AV-052..AV-057, AV-095..AV-102): a phone in
// portrait, the keyboard alone, accessible names, 320 CSS px at 200% text,
// reduced motion, and the three themes with their privacy labels in grayscale.
import { expect, test } from "@playwright/test";
import { createRoom, hook, joinAs, open, openRehearsal, rehearse } from "./support.js";

const phone = { width: 390, height: 844 };

/** The interactive controls that are on screen, with where they are. */
const controls = (page) =>
  page.evaluate(() =>
    [...document.querySelectorAll("button, a[href], input, summary, [role=button]")]
      .filter((el) => el.getClientRects().length > 0 && getComputedStyle(el).visibility !== "hidden")
      .map((el) => {
        const r = el.getBoundingClientRect();
        const label = el.getAttribute("aria-label") || el.textContent.trim().slice(0, 40) || el.id || el.tagName;
        return { label, left: r.left, right: r.right, width: r.width, height: r.height, tag: el.tagName, type: el.type || "" };
      })
  );

test.describe("a phone in portrait (AV-052, AV-088)", () => {
  test.use({ viewport: phone });

  test("a player reaches roll, draw, hand, play and Resolve in one column without sideways scroll", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(0);
    for (const name of ["Roll", "Draw a card"]) await expect(page.getByRole("button", { name, exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: /Ember Strike/ })).toBeVisible();
    // The roll control sits within the first two screens of the table.
    const roll = await page.getByRole("button", { name: "Roll", exact: true }).boundingBox();
    expect(roll.y).toBeLessThan(phone.height * 2);
    const x = await page.locator("#screen-table").boundingBox();
    expect(x.width).toBeLessThanOrEqual(phone.width);
  });

  test("a complete exchange on one phone: roll, react with a card, draw, and read the history", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await page.getByRole("button", { name: "Roll", exact: true }).click();
    await page.getByRole("button", { name: /Ember Strike/ }).click();
    await page.getByRole("button", { name: "Play this card" }).click();
    await page.getByRole("button", { name: "Draw a card" }).click();
    const history = page.getByRole("list", { name: "Table history, newest first" });
    await expect(history).toContainText("Bo rolled");
    await expect(history).toContainText("Bo played Ember Strike.");
    await expect(history).toContainText("Bo drew Cold Reading.");
  });

  test("the GM groups keep their order on a phone (AV-089)", async ({ page }) => {
    await createRoom(page);
    const order = await page.locator("#screen-table h2").allTextContents();
    expect(order.indexOf("Encounter")).toBeLessThan(order.indexOf("Seats"));
    expect(order.indexOf("Seats")).toBeLessThan(order.indexOf("Session"));
    const tops = await page.evaluate(() => ["section-encounter", "group-seats", "group-session"].map((id) => document.getElementById(id).getBoundingClientRect().top));
    expect([...tops].sort((a, b) => a - b)).toEqual(tops);
  });
});

test.describe("keyboard and touch parity (AV-053)", () => {
  test("joining, rolling, inspecting and playing a card work with the keyboard alone", async ({ page }) => {
    await open(page, "#/join/table-7");
    await page.getByLabel("Your display name").focus();
    await page.keyboard.type("Keys");
    await page.keyboard.press("Enter");
    await expect(page.locator("#screen-table")).toBeVisible();
    // Reach a card by Tab and open it with Enter.
    await page.locator("#section-hand .aevor-card-button").first().focus();
    await page.keyboard.press("Enter");
    await expect(page.locator("#inspection")).toBeVisible();
    await page.getByRole("button", { name: "Play this card" }).focus();
    await page.keyboard.press("Space");
    await expect(page.locator("#section-history")).toContainText("Keys played Ember Strike.");
    await page.getByRole("button", { name: "Roll", exact: true }).focus();
    await page.keyboard.press("Enter");
    await expect(page.locator("#section-rolls li")).toHaveCount(1);
  });

  test("every control is a real button, link or field: nothing needs a drag or a hover", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    const unlabeled = await page.evaluate(() =>
      [...document.querySelectorAll("[draggable=true], [onmouseover], [onmouseenter]")].length);
    expect(unlabeled).toBe(0);
    const clickables = await page.evaluate(() =>
      [...document.querySelectorAll("[data-event]")].filter((el) => !["BUTTON", "INPUT", "FORM", "A", "SELECT"].includes(el.tagName)).length);
    expect(clickables).toBe(0);
  });

  test("a disabled action stays focusable and says why (AV-095)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await openRehearsal(page);
    await rehearse(page, "Hold the table's answers");
    await page.getByRole("button", { name: "Roll", exact: true }).click();
    const roll = page.getByRole("button", { name: "Roll", exact: true });
    await roll.focus();
    await expect(roll).toBeFocused();
    await expect(roll).toHaveAttribute("aria-disabled", "true");
    await expect(roll).toHaveAccessibleDescription(/Waiting for the table to confirm/);
  });

  test("focus is visible on every kind of control (AV-055, AV-098)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    for (const locator of [page.getByRole("button", { name: "Roll", exact: true }), page.getByRole("button", { name: /Ember Strike/ }), page.getByLabel("Public: everyone")]) {
      await locator.focus();
      // Keyboard modality: the browser shows focus rings after a key, not after a click.
      await page.keyboard.press("Tab");
      await page.keyboard.press("Shift+Tab");
      const outline = await locator.evaluate((el) => {
        const s = getComputedStyle(el);
        return { width: parseFloat(s.outlineWidth), style: s.outlineStyle };
      });
      expect(outline.style, await locator.evaluate((el) => el.outerHTML.slice(0, 80))).not.toBe("none");
      expect(outline.width).toBeGreaterThanOrEqual(2);
    }
  });
});

test.describe("screen readers (AV-054, AV-056)", () => {
  test("cards, results and sections are exposed as text with names", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await page.getByRole("button", { name: "Roll", exact: true }).click();
    await expect(page.getByRole("button", { name: "Ember Strike Personal Cost: 1 Resolve" })).toBeVisible();
    await expect(page.getByRole("list", { name: "Cards in your hand" })).toBeVisible();
    await expect(page.getByRole("list", { name: "Dice results, newest first" })).toBeVisible();
    await expect(page.getByRole("region", { name: "Your hand" })).toBeVisible();
    await expect(page.getByRole("group", { name: "Who sees the result" })).toBeVisible();
    await expect(page.getByRole("radio", { name: "Personal: only you" })).toBeVisible();
    // Colour, artwork and shape marks have a text equivalent: the mark is hidden, the words are not.
    const marks = await page.locator(".aevor-audience [aria-hidden=true]").count();
    expect(marks).toBeGreaterThan(0);
    await expect(page.locator("#section-rolls li").first()).toContainText("Public: everyone at the table");
  });

  test("announcements come through one polite live region and never interrupt", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    const live = page.locator("#announcer");
    await expect(live).toHaveAttribute("aria-live", "polite");
    await expect(live).toHaveAttribute("role", "status");
    await hook(page, "rehearseOtherRolls");
    await expect(live).toContainText("Ada rolled");
    await expect(page.locator("[aria-live=assertive]")).toHaveCount(0);
  });

  test("inspecting a card holds announcements and says what happened afterwards (AV-056)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await page.getByRole("button", { name: /Ember Strike/ }).click();
    await hook(page, "rehearseOtherRolls");
    await expect(page.locator("#inspection")).toBeVisible();
    await expect(page.locator("#announcer")).toHaveText("");
    await page.getByRole("button", { name: "Close" }).click();
    await expect(page.locator("#announcer")).toContainText("Ada rolled");
  });

  test("muted announcements stay silent and the history stays complete", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await page.locator("#prefs summary").click();
    await page.getByLabel(/Mute screen-reader announcements/).check();
    await hook(page, "rehearseOtherRolls");
    await expect(page.locator("#section-history")).toContainText("Ada rolled");
    await expect(page.locator("#announcer")).toHaveText("");
  });
});

test.describe("other players act while you are looking (AV-052, AV-057, AV-088)", () => {
  test("focus, the inspected card, a drafted choice and the scroll position survive", async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 500 });
    await joinAs(page, "table-7", "Bo");
    await page.getByLabel("GM only").check();
    const card = page.getByRole("button", { name: /Second Wind/ });
    await card.click();
    await card.focus();
    await page.evaluate(() => window.scrollTo(0, 120));
    const before = await page.evaluate(() => window.scrollY);
    await hook(page, "rehearseOtherRolls");
    await hook(page, "rehearseOtherDraws");
    await expect(page.locator("#section-rolls")).toContainText("Ada");
    await expect(page.locator("#inspection")).toBeVisible();
    await expect(card).toBeFocused();
    await expect(page.getByLabel("GM only")).toBeChecked();
    expect(await page.evaluate(() => window.scrollY)).toBe(before);
  });

  test("a roll the GM keeps secret reaches the player as nothing at all (AV-061)", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await hook(page, "rehearseGmRolls");
    await expect(page.getByText("No dice have been rolled yet.")).toBeVisible();
    await expect(page.locator("#section-history")).not.toContainText("Marlowe rolled");
    await expect(page.locator("#section-rolls")).not.toContainText("GM only");
  });
});

test.describe("320 CSS px at 200% text (AV-055, AV-099)", () => {
  test.use({ viewport: { width: 320, height: 640 } });

  const zoom = (page) => page.addStyleTag({ content: "html { font-size: 200% !important; }" });
  const longName = "Bartholomew-Alexander von Wolkenstein-Hohenzollern the Third";

  const assertFits = async (page, where) => {
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow, `${where}: no sideways scroll`).toBeLessThanOrEqual(0);
    const all = await controls(page);
    for (const c of all.filter((c) => c.type !== "radio" && c.type !== "checkbox")) {
      expect(c.left, `${where}: ${c.label} starts inside the page`).toBeGreaterThanOrEqual(-0.5);
      expect(c.right, `${where}: ${c.label} ends inside the page`).toBeLessThanOrEqual(320.5);
    }
  };

  test("landing, create and join reflow", async ({ page }) => {
    await open(page);
    await zoom(page);
    await assertFits(page, "landing");
    await open(page, "#/create");
    await zoom(page);
    await page.getByLabel("Session name").fill(longName);
    await assertFits(page, "create");
    await open(page, "#/join/table-7");
    await zoom(page);
    await page.getByLabel("Your display name").fill(longName);
    await assertFits(page, "join");
  });

  test("the player table, a long name, a long card effect and a roll result stay whole", async ({ page }) => {
    await open(page, "#/join/table-7");
    await zoom(page);
    await page.getByLabel("Your display name").fill(longName);
    await page.getByRole("button", { name: "Take a seat" }).click();
    await expect(page.locator("#screen-table")).toBeVisible();
    await page.getByRole("button", { name: "Draw a card" }).click();
    await page.getByRole("button", { name: "Draw a card" }).click();
    await page.getByRole("button", { name: /Borrowed Luck/ }).click();
    await page.getByRole("button", { name: "Roll", exact: true }).click();
    await assertFits(page, "table");
    // The whole of the long effect is on the page and not clipped by its box.
    const effect = page.locator("#insp-effect");
    await expect(effect).toContainText("even if the card was face down.");
    const clipped = await effect.evaluate((el) => el.scrollHeight > el.clientHeight + 1 || el.scrollWidth > el.clientWidth + 1);
    expect(clipped).toBe(false);
    // The roll total is readable and inside the page.
    const total = await page.locator(".aevor-roll__total").first().boundingBox();
    expect(total.x + total.width).toBeLessThanOrEqual(320.5);
  });

  test("the GM table reflows with its groups", async ({ page }) => {
    await open(page, "#/create");
    await zoom(page);
    await page.getByLabel("Session name").fill(longName);
    await page.getByLabel("Your display name").fill(longName);
    await page.getByRole("button", { name: "Create the room" }).click();
    await expect(page.locator("#screen-table")).toBeVisible();
    await assertFits(page, "gm table");
    await page.getByRole("button", { name: "Start the encounter" }).click();
    await assertFits(page, "gm encounter");
  });
});

test.describe("targets (AV-099)", () => {
  test("primary touch controls are at least 44 by 44 CSS px", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    for (const c of await controls(page)) {
      if (c.type === "radio" || c.type === "checkbox") continue;
      expect(c.height, `${c.label} height`).toBeGreaterThanOrEqual(44);
      expect(c.width, `${c.label} width`).toBeGreaterThanOrEqual(44);
    }
  });
});

test.describe("motion (AV-055, AV-100)", () => {
  test("the system's reduced-motion setting stops every animation", async ({ page }) => {
    await page.emulateMedia({ reducedMotion: "reduce" });
    await page.route("**/_framework/dotnet.js", () => new Promise(() => {}));
    await page.goto("/src/kernel/index.html?practice", { waitUntil: "domcontentloaded" });
    const bar = await page.locator(".aevor-loading__bar").evaluate((el) => getComputedStyle(el, "::after").animationName);
    expect(bar).toBe("none");
  });

  test("a personal switch removes decorative movement and is remembered", async ({ page }) => {
    await open(page);
    await page.locator("#prefs summary").click();
    await page.getByLabel("Remove all decorative movement").check();
    await expect(page.locator(".aevor-app")).toHaveAttribute("data-aevor-motion", "reduce");
    const transition = await page.getByRole("link", { name: "Create a room" }).evaluate((el) => getComputedStyle(el).transitionDuration);
    expect(parseFloat(transition)).toBe(0);
    await page.reload();
    await expect(page.locator("html")).toHaveAttribute("data-kernel", "running");
    await expect(page.locator(".aevor-app")).toHaveAttribute("data-aevor-motion", "reduce");
  });

  test("results appear at once: no wait, no flashing element", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await page.getByRole("button", { name: "Roll", exact: true }).click();
    await expect(page.locator("#section-rolls li")).toHaveCount(1, { timeout: 1000 });
    const animated = await page.evaluate(() => document.getAnimations().filter((a) => a instanceof CSSAnimation).length);
    expect(animated).toBe(0);
  });
});
