// Themes, contrast and privacy marks (AV-084, AV-092, AV-097, AV-098, AV-101, AV-102).
import { expect, test } from "@playwright/test";
import { createRoom, open } from "./support.js";

const tokens = [
  "text-primary", "text-secondary", "text-inverse", "surface-primary", "surface-secondary", "surface-elevated",
  "accent-primary", "accent-secondary", "accent-hover", "border-functional", "focus-ring", "status-success",
  "status-warning", "status-danger", "status-info"
];

/** WCAG contrast ratio of two #rrggbb or rgb() colours. */
const ratio = (a, b) => {
  const channels = (c) => (c.startsWith("#") ? [1, 3, 5].map((i) => parseInt(c.slice(i, i + 2), 16)) : c.match(/\d+/g).slice(0, 3).map(Number));
  const lum = (c) => {
    const [r, g, bl] = channels(c).map((v) => ((x) => (x <= 0.03928 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4))(v / 255));
    return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
  };
  const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
};

const readTokens = (page) =>
  page.locator(".aevor-app").evaluate((el, names) => {
    const s = getComputedStyle(el);
    return Object.fromEntries(names.map((n) => [n, s.getPropertyValue(`--forma-color-${n}`).trim()]));
  }, tokens);

const choose = async (page, label) => {
  await page.locator("#prefs summary").click();
  await page.getByLabel(label, { exact: true }).check();
};

test.describe("the first use follows the system (AV-097)", () => {
  test("a dark system gets the dark theme", async ({ page }) => {
    await page.emulateMedia({ colorScheme: "dark" });
    await open(page);
    expect((await readTokens(page))["surface-primary"]).toBe("#1c1b19");
    await expect(page.locator(".aevor-app")).toHaveCSS("background-color", "rgb(28, 27, 25)");
  });

  test("a light system gets the light theme", async ({ page }) => {
    await page.emulateMedia({ colorScheme: "light" });
    await open(page);
    expect((await readTokens(page))["surface-primary"]).toBe("#f3eee4");
  });

  test("a high-contrast system gets the high-contrast theme", async ({ page }) => {
    await page.emulateMedia({ contrast: "more" });
    await open(page);
    expect((await readTokens(page))["surface-primary"]).toBe("#000000");
  });
});

test.describe("a personal override (AV-097)", () => {
  test("is applied at once, remembered across a reload, and affects only this participant", async ({ browser }) => {
    const mine = await browser.newContext({ colorScheme: "light" });
    const yours = await browser.newContext({ colorScheme: "light" });
    const a = await mine.newPage();
    const b = await yours.newPage();
    await open(a);
    await open(b);
    await choose(a, "Dark");
    await expect(a.locator(".aevor-app")).toHaveAttribute("data-aevor-theme", "dark");
    expect((await readTokens(a))["surface-primary"]).toBe("#1c1b19");
    await a.reload();
    await expect(a.locator("html")).toHaveAttribute("data-kernel", "running");
    await expect(a.locator(".aevor-app")).toHaveAttribute("data-aevor-theme", "dark");
    expect((await readTokens(b))["surface-primary"]).toBe("#f3eee4");
    // And back to following the system.
    await choose(a, "Follow my device");
    expect((await readTokens(a))["surface-primary"]).toBe("#f3eee4");
    await mine.close();
    await yours.close();
  });

  test("an unreadable stored value never blocks the page (AV-101)", async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("aevor.prefs", "%%%;theme=;=="));
    await open(page);
    await expect(page.getByRole("link", { name: "Create a room" })).toBeVisible();
  });
});

for (const [name, label] of [["light", "Light"], ["dark", "Dark"], ["high", "High contrast"]]) {
  test.describe(`${name} theme`, () => {
    test(`meets the contrast targets for each pair it uses (AV-084, AV-098)`, async ({ page }) => {
      await open(page);
      await choose(page, label);
      await expect(page.locator(".aevor-app")).toHaveAttribute("data-aevor-theme", name);
      const t = await readTokens(page);
      const text = [
        ["primary text on page", "text-primary", "surface-primary"],
        ["primary text on section", "text-primary", "surface-secondary"],
        ["primary text on card", "text-primary", "surface-elevated"],
        ["secondary text on page", "text-secondary", "surface-primary"],
        ["secondary text on section", "text-secondary", "surface-secondary"],
        ["bronze accent text and links on page", "accent-primary", "surface-primary"],
        ["bronze accent on section", "accent-primary", "surface-secondary"],
        ["bronze accent on card", "accent-primary", "surface-elevated"],
        ["hovered accent on page", "accent-hover", "surface-primary"],
        ["success", "status-success", "surface-primary"],
        ["warning", "status-warning", "surface-primary"],
        ["danger", "status-danger", "surface-primary"],
        ["info", "status-info", "surface-primary"],
        ["success on section", "status-success", "surface-secondary"],
        ["warning on section", "status-warning", "surface-secondary"],
        ["danger on section", "status-danger", "surface-secondary"],
        ["page text on the primary button", "surface-primary", "accent-primary"]
      ];
      for (const [what, fg, bg] of text) expect(ratio(t[fg], t[bg]), `${name}: ${what}`).toBeGreaterThanOrEqual(4.5);
      // Control boundaries, focus indicators and meaningful icons: 3 to 1.
      for (const bg of ["surface-primary", "surface-secondary", "surface-elevated"]) {
        expect(ratio(t["border-functional"], t[bg]), `${name}: control border on ${bg}`).toBeGreaterThanOrEqual(3);
        expect(ratio(t["focus-ring"], t[bg]), `${name}: focus ring on ${bg}`).toBeGreaterThanOrEqual(3);
        expect(ratio(t["accent-primary"], t[bg]), `${name}: emblem on ${bg}`).toBeGreaterThanOrEqual(3);
      }
    });

    test(`its wordmark and emblem are one colour, and the page works without the display font (AV-083, AV-101)`, async ({ page }) => {
      await open(page);
      await choose(page, label);
      const emblem = page.locator("#screen-landing .aevor-emblem");
      await expect(emblem).toBeVisible();
      // One colour: every paint in the emblem is currentColor, so it takes the text colour of any theme.
      const paints = await page.evaluate(() =>
        [...document.querySelectorAll("#aevor-emblem, #aevor-emblem *")].flatMap((el) => ["stroke", "fill"].map((a) => el.getAttribute(a)).filter(Boolean)));
      expect(new Set(paints)).toEqual(new Set(["currentColor", "none"]));
      expect(await emblem.evaluate((el) => getComputedStyle(el).color)).not.toBe("rgba(0, 0, 0, 0)");
      // No web font is loaded: the display face falls back to an installed serif and stays legible.
      const fonts = await page.evaluate(() => [...document.fonts].length);
      expect(fonts).toBe(0);
      await expect(page.getByRole("heading", { level: 1, name: "Aevor Virtual" })).toBeVisible();
    });
  });
}

test.describe("audience labels in grayscale (AV-092)", () => {
  for (const [name, label] of [["light", "Light"], ["dark", "Dark"], ["high", "High contrast"]]) {
    test(`public, personal and GM-only stay distinct with all colour removed: ${name}`, async ({ page, browserName }) => {
      test.skip(browserName !== "chromium", "colour removal is emulated through Chromium's DevTools protocol");
      await createRoom(page);
      await choose(page, label);
      const cdp = await page.context().newCDPSession(page);
      await cdp.send("Emulation.setEmulatedVisionDeficiency", { type: "achromatopsia" });
      for (const [choice, mark] of [["Public: everyone", "●"], ["Personal: only you", "▲"], ["GM only", "■"]]) {
        await page.getByRole("radio", { name: choice }).check();
        await page.getByRole("button", { name: "Roll", exact: true }).click();
        await expect(page.locator("#section-rolls li")).toHaveCount([1, 2, 3][["Public: everyone", "Personal: only you", "GM only"].indexOf(choice)]);
      }
      const kinds = await page.locator("#section-rolls .aevor-audience").evaluateAll((els) =>
        els.map((el) => ({ code: el.dataset.audience, text: el.textContent.trim(), style: getComputedStyle(el).borderTopStyle, width: getComputedStyle(el).borderTopWidth }))
      );
      const byCode = Object.fromEntries(kinds.map((k) => [k.code, k]));
      expect(Object.keys(byCode).sort()).toEqual(["gm", "personal", "public"]);
      // Each carries its own words, its own shape mark and its own border treatment.
      expect(new Set(kinds.map((k) => k.text)).size).toBe(3);
      expect(new Set(kinds.map((k) => k.style)).size).toBe(3);
      expect(byCode.public.text).toContain("●");
      expect(byCode.personal.text).toContain("▲");
      expect(byCode.gm.text).toContain("■");
      expect(byCode.gm.text).toContain("GM only");
      await cdp.send("Emulation.setEmulatedVisionDeficiency", { type: "none" });
    });
  }
});
