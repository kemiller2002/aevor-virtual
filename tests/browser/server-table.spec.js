// Reaction windows (AV-131..AV-133) and the scene (AV-144) against the real session host (EQ-090): the
// same flows table-extras.spec.js drives on the practice table, here with a GM
// and two players in separate browser contexts, so every result has crossed
// the host's pipeline, its visibility rules and each seat's catch-up.
import { expect, test } from "@playwright/test";
import { hostUrl, serverPerson as person, serverReady as ready } from "./support.js";

/** The seat and credential this device stored for the room (never in the URL). */
const seatOf = async (page, room) => {
  const stored = await page.evaluate((key) => localStorage.getItem(key), `aevor.seat.${room}`);
  const [seat, credential] = (stored ?? "").split("|");
  return { seat, credential };
};

/**
 * The client has no control yet for launching a scenario (captured as a work
 * item), so the GM's device launches the starter scenario through the host's
 * command endpoint with its own stored credential, as the client would.
 */
const launchStarterScenario = async (request, gm, assignments) => {
  const reply = await request.post(`${hostUrl}/api/rooms/${gm.room}/commands`, {
    headers: { authorization: `Bearer ${gm.credential}` },
    data: {
      CommandId: crypto.randomUUID(),
      BasedOn: 0,
      Command: { kind: "LaunchScenario", fields: { Item1: { Id: "starter-scenario", Revision: 1 }, assignments } }
    }
  });
  expect(await reply.json()).toMatchObject({ kind: "Accepted" });
};

test("a GM and two players change the scene and react to a roll through the real host", async ({ browser, request }) => {
  test.setTimeout(180_000);
  const gm = await person(browser);
  const ann = await person(browser);
  const bo = await person(browser);

  await ready(gm.page, "#/create");
  await gm.page.getByLabel("Session name").fill("Gallery night");
  await gm.page.getByRole("button", { name: "Create the room" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Gallery night" })).toBeVisible();
  await gm.page.getByRole("button", { name: "Copy the join link" }).click();
  await expect(gm.page.locator("#link-note")).toHaveText("Join link copied.");
  const joinHash = new URL(await gm.page.evaluate(() => navigator.clipboard.readText())).hash;
  const room = joinHash.match(/^#\/join\/([^?]+)/)[1];

  for (const [who, name] of [[ann, "Ann"], [bo, "Bo"]]) {
    await ready(who.page, joinHash);
    await who.page.getByLabel("Your display name").fill(name);
    await who.page.getByRole("button", { name: "Take a seat" }).click();
    await expect(who.page.getByText(`${name}, Player`)).toBeVisible();
  }

  const gmSeat = { room, ...(await seatOf(gm.page, room)) };
  const annSeat = await seatOf(ann.page, room);
  const boSeat = await seatOf(bo.page, room);
  await launchStarterScenario(request, gmSeat, [["first", annSeat.seat], ["second", boSeat.seat]]);

  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(gm.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Deal the opening hands" }).click();
  await expect(ann.page.locator("#section-hand .aevor-card-button")).toHaveCount(3, { timeout: 15_000 });
  await expect(bo.page.locator("#section-hand .aevor-card-button")).toHaveCount(3, { timeout: 15_000 });

  // The launched scenario's handout and GM notes never reach a player's device (AV-142).
  for (const who of [ann, bo]) {
    await expect(who.page.locator("#section-handouts")).toHaveCount(0);
    for (const secret of ["Placeholder front of the telegram.", "Placeholder back of the telegram.", "Placeholder game master notes."]) {
      await expect(who.page.locator("body")).not.toContainText(secret);
    }
  }

  // Revealing handouts (AV-142, AV-143) is not driven here: the host decides the
  // scenario's HandoutPrepared event for the server only, so the GM's client
  // never learns the portions it could reveal, and the client has no other way
  // to name one. Captured as WI-0070 (Package A audience, Package C control);
  // table-extras.spec.js covers the view on the practice table meanwhile.

  // The scene (AV-144): the GM changes two parts in one action; both players see them.
  await gm.page.getByLabel("Location").fill("The east stair");
  await gm.page.getByLabel("The pressure").fill("The third bell is close");
  await gm.page.getByRole("button", { name: "Update the scene" }).click();
  for (const who of [ann, bo]) {
    await expect(who.page.locator("#section-scene")).toContainText("The east stair", { timeout: 15_000 });
    await expect(who.page.locator("#section-scene")).toContainText("The third bell is close");
  }

  // Offers (AV-116) are not driven here: the client asks for the package's
  // "offer" rule, which the practice table's package has and the starter
  // preset the host pins does not, so the host rightly refuses ("That is not a
  // game master offer rule of this package"). Captured as WI-0071;
  // table-extras.spec.js covers the offer view on the practice table.

  // A reaction window (AV-131..AV-133): on Bo's roll, Ann plays a card and
  // Bo passes; every intention survives; the GM closes and
  // settles it, and the closed window offers no more reactions.
  await bo.page.getByRole("button", { name: "Roll", exact: true }).click();
  await expect(gm.page.locator("#section-rolls li")).toHaveCount(1, { timeout: 15_000 });
  await gm.page.getByRole("button", { name: "Open a reaction window on the latest roll" }).click();
  const annWindow = ann.page.locator("#section-reactions");
  await expect(annWindow).toContainText("Open", { timeout: 15_000 });
  await ann.page.locator("#section-hand .aevor-card-button").first().click();
  await annWindow.getByRole("button", { name: "React with the card you are inspecting" }).click();
  await expect(annWindow).toContainText("Ann played", { timeout: 15_000 });
  // Spending Resolve is not driven here: the client names the seat id as the
  // spending entity and "Resolve" as the resource, while the host's character
  // is its own entity holding "resolve", so the host refuses it. Captured as
  // WI-0072; table-extras.spec.js covers the spend on the practice table.
  await bo.page.locator("#section-reactions").getByRole("button", { name: "Pass" }).click();
  const gmWindow = gm.page.locator("#section-reactions");
  for (const text of ["Ann played", "Bo passed"]) {
    await expect(gmWindow).toContainText(text, { timeout: 15_000 });
  }
  await gmWindow.getByRole("button", { name: "Close the window" }).click();
  await expect(bo.page.locator("#section-reactions")).toContainText("Closed", { timeout: 15_000 });
  await expect(bo.page.locator("#section-reactions").getByRole("button", { name: "Pass" })).toHaveCount(0);
  await gmWindow.getByRole("button", { name: "Mark it resolved" }).click();
  await expect(ann.page.locator("#section-history")).toContainText("The reaction window was resolved.", { timeout: 15_000 });

  for (const who of [gm, ann, bo]) {
    expect(who.problems.filter((p) => !p.includes("favicon"))).toEqual([]);
    await who.context.close();
  }
});
