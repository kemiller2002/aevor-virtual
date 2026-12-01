// Optional initiative order (AV-037, WI-0142) on the practice table, whose
// rehearsal package has initiative, a turn timer and a narrative prompt.
// The real host's starter package is conversational: server-turns.spec.js
// checks that a real table looks and plays as before.
import { expect, test } from "@playwright/test";
import { createRoom, hook, joinAs, standingBar, watch } from "./support.js";

test("AV-037 a player sees whose turn it is and an advisory countdown, is told why an out-of-turn roll is refused, and answers the prompt before ending the turn", async ({ page }) => {
  const problems = watch(page);
  await joinAs(page, "table-7", "Bo");
  await expect(page.locator("#turns")).toHaveCount(0);
  await hook(page, "rehearseGmSetsTurns");

  const turns = page.locator("#turns");
  await expect(turns.locator("#turn-now")).toHaveText("It is Ada's turn.");
  await expect(turns.getByRole("list", { name: "Turn order" }).getByRole("listitem")).toHaveText(["Ada (acting now)", "Bo"]);
  await expect(turns.locator("#turn-countdown")).toHaveText(/^Advisory timer: 1 min (2[0-9]|30) s left in this turn\.$/);
  // The countdown moves on its own.
  const first = await turns.locator("#turn-countdown").textContent();
  await expect(turns.locator("#turn-countdown")).not.toHaveText(first, { timeout: 5_000 });
  await expect(turns.locator("#turn-prompt")).toHaveText("Prompt: What does your character do, in a sentence?");
  await expect(page.locator("#end-turn-form")).toHaveCount(0);

  // Out of turn: refused, with the reason in words.
  await page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(page.locator("#standing")).toContainText("It is Ada's turn. You can still react when a window is open.");
  await expect(page.locator("#section-rolls li")).toHaveCount(0);

  // Bo's turn: the prompt is asked for before End the turn, with the keyboard alone.
  await hook(page, "rehearseAdaEndsTurn");
  await expect(page.locator("#section-history")).toContainText("Ada ended the turn: Ada slips past the guard.");
  await expect(turns.locator("#turn-now")).toHaveText("It is your turn (Bo).");
  const answer = page.getByLabel("Your answer: What does your character do, in a sentence?");
  await expect(answer).toHaveAccessibleDescription("Required. The table reads it when you end the turn.");
  await answer.focus();
  await page.keyboard.press("Enter");
  await expect(page.locator("#standing")).toContainText("Answer the prompt before ending the turn");
  await standingBar(page, "#section-encounter");
  await answer.fill("Bo lights the lamp.");
  await answer.press("Enter");
  await expect(page.locator("#section-history")).toContainText("Bo ended the turn: Bo lights the lamp.");
  await expect(turns.locator("#turn-now")).toHaveText("It is Ada's turn.");
  expect(problems).toEqual([]);
});

test("AV-037 the game master sets the order with buttons, sees whose turn it is and may end it", async ({ page }) => {
  const problems = watch(page);
  await createRoom(page);
  await hook(page, "rehearseJoin");
  await page.getByRole("button", { name: "Start the encounter" }).click();
  const setup = page.locator("#turn-setup");
  await expect(setup).toContainText("Choose who acts, in order.");
  await setup.getByRole("button", { name: /^Ada/ }).click();
  await expect(setup.getByRole("button", { name: /^Ada/ })).toHaveAttribute("aria-pressed", "true");
  await expect(setup.getByRole("button", { name: /^Ada/ })).toContainText("Acts 1");
  await standingBar(page, "#section-encounter");
  await setup.getByRole("button", { name: "Set the turn order" }).click();
  await expect(page.locator("#turn-now")).toHaveText("It is Ada's turn.");
  await expect(page.locator("#turn-setup")).toHaveCount(0);
  await expect(page.locator("#section-history")).toContainText("Marlowe set the turn order: Ada.");
  await expect(page.getByLabel("Your answer: What does your character do, in a sentence?")).toHaveAccessibleDescription("Optional for the game master.");
  await page.getByRole("button", { name: "End the turn" }).click();
  await expect(page.locator("#section-history")).toContainText("Ada's turn ended.");
  // Ending the encounter ends its turns.
  await page.getByRole("button", { name: "End the encounter" }).click();
  await expect(page.locator("#turns")).toHaveCount(0);
  expect(problems).toEqual([]);
});
