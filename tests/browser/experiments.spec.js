// The experiments stage of the interface, in a real browser with axe:
// theme packs (AV-103), density (AV-104), the text-first hand (AV-105) and
// the Folio print view (AV-059, AV-106, AV-156).
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { expect, test } from "@playwright/test";
import { createRoom, hook, joinAs, open, openRehearsal } from "./support.js";

const axeSource = readFileSync(createRequire(import.meta.url).resolve("axe-core/axe.min.js"), "utf8");

// Wait for running CSS transitions and animations to finish, so axe measures
// the settled colours. A theme switch animates button backgrounds while text
// colours change at once; sampling mid-transition reports a contrast failure
// that no user sees once the page settles.
// Looping animations never finish, so only finite ones are awaited, and the
// wait is capped so a stuck animation cannot hang the test.
// Two frames first: a transition exists only once style is recalculated after
// the change that starts it, so reading animations too early finds none.
const settled = (page) =>
  page.evaluate(async () => {
    await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
    const finite = document.getAnimations().filter((a) => Number.isFinite(a.effect?.getComputedTiming().endTime));
    const done = Promise.all(finite.map((a) => a.finished.catch(() => undefined)));
    return Promise.race([done, new Promise((resolve) => setTimeout(resolve, 2000))]);
  });

/** WCAG 2.2 A and AA rules, over the whole page as it is. */
const violations = async (page) => {
  await settled(page);
  await page.addScriptTag({ content: axeSource });
  const result = await page.evaluate(() =>
    // eslint-disable-next-line no-undef
    axe.run(document, { runOnly: { type: "tag", values: ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"] } })
  );
  return result.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`);
};

const ratio = (a, b) => {
  const channels = (c) => (c.startsWith("#") ? [1, 3, 5].map((i) => parseInt(c.slice(i, i + 2), 16)) : c.match(/\d+/g).slice(0, 3).map(Number));
  const lum = (c) => {
    const [r, g, bl] = channels(c).map((v) => ((x) => (x <= 0.03928 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4))(v / 255));
    return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
  };
  const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
};

const token = (page, name) => page.locator(".aevor-app").evaluate((el, n) => getComputedStyle(el).getPropertyValue(`--forma-color-${n}`).trim(), name);

const prefs = async (page, label) => {
  const details = page.locator("#prefs");
  if ((await details.getAttribute("open")) === null) await page.locator("#prefs summary").click();
  await page.getByLabel(label, { exact: true }).check();
};

test.describe("theme packs (AV-103)", () => {
  test("a pack supplies its tokens, logo, frame and art, and meets contrast in every theme", async ({ page }) => {
    await open(page);
    await prefs(page, "Lanternlit 1.0.0");
    await expect(page.locator(".aevor-app")).toHaveAttribute("data-forma-brand", "lanternlit");
    expect(await token(page, "surface-primary")).toBe("#eef3f2");
    // The pack's own assets replace the base emblem and rule, and actually load.
    for (const selector of [".aevor-emblem--pack", ".aevor-frame", ".aevor-art"]) {
      const img = page.locator(`#screen-landing ${selector}`).first();
      await expect(img).toBeVisible();
      // Visible is not loaded: wait for the image to finish loading, then require real pixels.
      await expect.poll(() => img.evaluate((el) => el.complete && el.naturalWidth > 0)).toBe(true);
    }
    for (const [label, name] of [["Light", "light"], ["Dark", "dark"], ["High contrast", "high"]]) {
      await prefs(page, label);
      await expect(page.locator(".aevor-app")).toHaveAttribute("data-aevor-theme", name);
      const [text, surface, accent] = [await token(page, "text-primary"), await token(page, "surface-primary"), await token(page, "accent-primary")];
      expect(ratio(text, surface)).toBeGreaterThanOrEqual(4.5);
      expect(ratio(accent, surface)).toBeGreaterThanOrEqual(4.5);
      expect(await violations(page), `${name} under lanternlit`).toEqual([]);
    }
  });

  test("a pack without assets falls back to the base emblem and rule", async ({ page }) => {
    await open(page);
    await prefs(page, "Slate Hall 1.0.0");
    await expect(page.locator(".aevor-app")).toHaveAttribute("data-forma-brand", "slate-hall");
    expect(await token(page, "surface-primary")).toBe("#f1f2f5");
    await expect(page.locator("#screen-landing svg.aevor-emblem")).toBeVisible();
    await expect(page.locator("#screen-landing .aevor-rule")).toBeVisible();
    await expect(page.locator(".aevor-frame, .aevor-art, .aevor-emblem--pack")).toHaveCount(0);
    expect(await violations(page)).toEqual([]);
  });

  test("the choice is remembered, personal, and an unavailable pack returns to the base theme with a reason", async ({ browser }) => {
    const mine = await browser.newContext();
    const yours = await browser.newContext();
    const a = await mine.newPage();
    const b = await yours.newPage();
    await open(a);
    await open(b);
    await prefs(a, "Lanternlit 1.0.0");
    await a.reload();
    await expect(a.locator("html")).toHaveAttribute("data-kernel", "running");
    await expect(a.locator(".aevor-app")).toHaveAttribute("data-forma-brand", "lanternlit");
    await expect(b.locator(".aevor-app")).toHaveAttribute("data-forma-brand", "aevor");
    // A stored choice for a version this device does not have: the base theme, and a stated reason.
    await a.evaluate(() => localStorage.setItem("aevor.prefs", "theme=system;pack=lanternlit@0.9.0"));
    await a.reload();
    await expect(a.locator("html")).toHaveAttribute("data-kernel", "running");
    await expect(a.locator(".aevor-app")).toHaveAttribute("data-forma-brand", "aevor");
    await a.locator("#prefs summary").click();
    await expect(a.locator("#pack-note")).toContainText("not installed");
    await mine.close();
    await yours.close();
  });

  test("a pack carries across the table and a theme's contrast holds there", async ({ page }) => {
    await createRoom(page);
    await prefs(page, "Lanternlit 1.0.0");
    await prefs(page, "Dark");
    expect(await violations(page)).toEqual([]);
  });
});

test.describe("density (AV-104)", () => {
  test.use({ viewport: { width: 390, height: 844 }, hasTouch: true });

  const targets = (page) =>
    page.evaluate(() =>
      [...document.querySelectorAll("button, a[href], input, summary")]
        .filter((el) => el.getClientRects().length > 0 && getComputedStyle(el).visibility !== "hidden" && !el.closest("[hidden]"))
        .map((el) => {
          const r = el.getBoundingClientRect();
          // A radio or checkbox is operated through its whole label.
          const box = el.matches("input[type=radio], input[type=checkbox]") && el.closest("label") ? el.closest("label").getBoundingClientRect() : r;
          return { label: el.textContent.trim().slice(0, 30) || el.id || el.tagName, w: box.width, h: box.height };
        })
    );

  test("compact mode is tighter but every touch target stays 44 CSS px and rules text stays complete", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    const comfortable = await page.locator("#section-hand").evaluate((el) => el.getBoundingClientRect().height);
    await prefs(page, "Compact");
    await expect(page.locator(".aevor-app")).toHaveAttribute("data-aevor-density", "compact");
    const compact = await page.locator("#section-hand").evaluate((el) => el.getBoundingClientRect().height);
    expect(compact).toBeLessThan(comfortable);
    // Draw until the longest rules text is held, then read it in full.
    for (let i = 0; i < 4; i += 1) {
      await page.getByRole("button", { name: "Draw a card" }).click();
      await expect(page.locator("#standing")).toContainText("confirmed");
    }
    await page.getByRole("button", { name: /Borrowed Luck/ }).click();
    const effect = page.locator("#insp-effect");
    await expect(effect).toContainText("even if the card was face down.");
    expect(await effect.evaluate((el) => el.scrollHeight <= el.clientHeight + 1 && getComputedStyle(el).overflow === "visible" && getComputedStyle(el).textOverflow !== "ellipsis")).toBe(true);
    for (const t of await targets(page)) {
      expect(t.h, `${t.label} is ${t.h} px tall`).toBeGreaterThanOrEqual(44);
      expect(t.w, `${t.label} is ${t.w} px wide`).toBeGreaterThanOrEqual(44);
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
    expect(await violations(page)).toEqual([]);
  });

  test("compact reflows at 320 CSS px and at 200% text without losing any control", async ({ page }) => {
    await page.setViewportSize({ width: 320, height: 640 });
    await joinAs(page, "table-7", "Bo");
    await prefs(page, "Compact");
    await page.addStyleTag({ content: "html { font-size: 200% !important; }" });
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
    for (const name of ["Roll", "Draw a card"]) await expect(page.getByRole("button", { name, exact: true })).toBeVisible();
  });
});

test.describe("the text-first hand (AV-105)", () => {
  const read = (page, selector) =>
    page.locator(`${selector} > li`).evaluateAll((items) =>
      items.map((li) => ({
        name: li.querySelector(".aevor-card__name").textContent,
        cost: li.querySelector(".aevor-card__cost").textContent,
        timing: li.querySelector(".aevor-card__timing").textContent,
        eligibility: li.querySelector(".aevor-card__eligibility").textContent,
        pressed: li.querySelector("button").getAttribute("aria-pressed")
      }))
    );

  test("shows the same cards in the same order with the same facts and controls, and keeps the selection", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    const illustrated = await read(page, "#hand-illustrated");
    expect(illustrated.length).toBeGreaterThan(1);
    await page.getByRole("button", { name: /Steady Hand/ }).click();
    await prefs(page, "Text first");
    await expect(page.locator("#hand-text")).toBeVisible();
    await expect(page.locator("#hand-illustrated")).toHaveCount(0);
    const text = await read(page, "#hand-text");
    expect(text.map(({ pressed, ...rest }) => rest)).toEqual(illustrated.map(({ pressed, ...rest }) => rest));
    // The selection and its play controls survive the switch.
    expect(text.find((c) => c.name === "Steady Hand").pressed).toBe("true");
    await expect(page.locator("#inspection")).toBeVisible();
    // The complete rules text is in the list itself.
    await expect(page.locator("#hand-text")).toContainText("Reroll one die of your latest roll.");
    expect(await violations(page)).toEqual([]);
    // And back again: still selected.
    await prefs(page, "Illustrated cards");
    expect((await read(page, "#hand-illustrated")).find((c) => c.name === "Steady Hand").pressed).toBe("true");
  });

  test("is operated with the keyboard alone and says why a card cannot be played", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await prefs(page, "Text first");
    await page.locator("#hand-text button").first().focus();
    await page.keyboard.press("Enter");
    await expect(page.locator("#inspection")).toBeVisible();
    await page.getByRole("button", { name: "Play this card" }).focus();
    await page.keyboard.press("Space");
    await expect(page.locator("#section-history")).toContainText("Bo played");
    // With the table holding an answer, eligibility explains the wait.
    await openRehearsal(page);
    await page.getByRole("button", { name: "Hold the table's answers" }).click();
    await page.getByRole("button", { name: "Roll", exact: true }).click();
    await expect(page.locator("#hand-text li").first()).toContainText("Not playable now.");
    await expect(page.locator("#hand-reason")).toContainText("Waiting for the table to confirm your last action.");
  });
});

test.describe("the print view with Folio (AV-059, AV-106, AV-156)", () => {
  const openPrint = async (page) => {
    await page.locator("#print-link").click();
    await expect(page.locator("#screen-print")).toBeVisible();
    await expect(page.locator("ef-print-document")).toHaveCount(1);
  };

  test("a player's printout holds the rules reference and only the cards they may see", async ({ page }) => {
    await joinAs(page, "table-7", "Bo");
    await openRehearsal(page);
    await hook(page, "rehearseJoin");
    await hook(page, "rehearseGmRevealsPortion");
    await openPrint(page);
    // Folio's own elements are registered and laid out the document.
    expect(await page.evaluate(() => ["ef-print-document", "ef-print-section", "ef-print-table", "ef-print-keep", "ef-print-columns"].every((n) => customElements.get(n) !== undefined))).toBe(true);
    const printed = await page.locator("#screen-print").innerText();
    // Their own hand, in full.
    for (const effect of ["Add 2 to the total of a roll you made this exchange.", "Reroll one die of your latest roll."]) expect(printed).toContain(effect);
    await expect(page.locator("#print-rules table tbody tr")).not.toHaveCount(0);
    // Excluded, not hidden: not in the document at all.
    const html = await page.locator("#screen-print").innerHTML();
    for (const hidden of ["The Collapsing Gallery", "Plaster dust", "brass key", "curator", "Ada"]) expect(html, hidden).not.toContain(hidden);
    expect(printed).toContain("To whoever reads this by lamplight");
    expect(await violations(page)).toEqual([]);
  });

  test("a game master may print the package's whole card list", async ({ page }) => {
    await createRoom(page);
    await openPrint(page);
    await expect(page.locator("#print-cards")).toContainText("The Collapsing Gallery");
    // The practice table's own reference package: seven cards in three categories
    // (until WI-0060 this list also held a copy of the starter package's ten).
    await expect(page.locator("#print-cards .aevor-printcard")).toHaveCount(7);
  });

  test("on paper: no clipped text, cards whole on one page, boundaries and categories survive grayscale, in Letter and A4", async ({ page, browserName }) => {
    test.skip(browserName !== "chromium", "page.pdf and the print preview are Chromium's");
    await createRoom(page);
    await openPrint(page);
    await page.emulateMedia({ media: "print" });
    // Only the document prints: no preferences, no rehearsal controls, no back link.
    for (const id of ["#prefs", "#rehearsal", "#print-back"]) await expect(page.locator(id)).toBeHidden();
    // Physical size: lay the document out at Letter's printable width (8.5in less 0.7in margins).
    await page.setViewportSize({ width: Math.round(7.1 * 96), height: 1056 });
    const clipped = await page.evaluate(() =>
      [...document.querySelectorAll("#screen-print *")]
        .filter((el) => el.getClientRects().length > 0)
        .filter((el) => el.scrollWidth > el.clientWidth + 1 && getComputedStyle(el).overflowX !== "visible")
        .map((el) => el.tagName + "." + el.className)
    );
    expect(clipped).toEqual([]);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(0);
    // Every card has a visible boundary on all four sides and complete text.
    const cards = await page.locator(".aevor-printcard").evaluateAll((els) =>
      els.map((el) => {
        const s = getComputedStyle(el);
        return {
          widths: ["Top", "Right", "Bottom", "Left"].map((side) => parseFloat(s[`border${side}Width`])),
          style: s.borderTopStyle,
          category: el.dataset.category ?? "",
          mark: el.querySelector(".aevor-card__type")?.textContent.trim() ?? "",
          cut: el.scrollHeight > el.clientHeight + 1,
          size: parseFloat(getComputedStyle(el.querySelector(".aevor-card__effect") ?? el).fontSize) * 0.75
        };
      })
    );
    expect(cards.length).toBeGreaterThan(0);
    for (const c of cards) {
      expect(c.widths.every((w) => w >= 1)).toBe(true);
      expect(c.cut).toBe(false);
      expect(c.size).toBeGreaterThanOrEqual(9);
    }
    // Categories stay apart in grayscale: a different word, mark and border for each.
    const byCategory = new Map(cards.filter((c) => c.category).map((c) => [c.category, c]));
    expect(byCategory.size).toBe(3);
    expect(new Set([...byCategory.values()].map((c) => c.style)).size).toBe(3);
    expect(new Set([...byCategory.values()].map((c) => c.mark.split(" ")[0])).size).toBe(3);
    for (const size of [{ format: "Letter", width: 8.5, height: 11 }, { format: "A4", width: 8.27, height: 11.69 }]) {
      const pdf = await page.pdf({ format: size.format, printBackground: false, preferCSSPageSize: false });
      const text = pdf.toString("latin1");
      const pages = Number(/\/Type\s*\/Pages[^>]*?\/Count (\d+)/.exec(text)?.[1] ?? /\/Count (\d+)/.exec(text)?.[1]);
      // Title page, rules, cards and handouts are separate pages: the document paginates.
      expect(pages, `${size.format} pages`).toBeGreaterThanOrEqual(3);
      const box = /\/MediaBox\s*\[\s*0 0 ([\d.]+) ([\d.]+)/.exec(text);
      expect(Number(box[1]) / 72).toBeCloseTo(size.width, 1);
      expect(Number(box[2]) / 72).toBeCloseTo(size.height, 1);
    }
  });
});
