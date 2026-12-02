// The handoff carries injuries, resources and consequences by the shipped
// package's policy (AV-042, decision 17, DF-AEVOR-2026-0017 v1.1.0), end to
// end through the real host on starter revision 5: the game master sees the
// effective handoff before confirming, starts the next session from it, and
// the new room has the injury under its kept condition, Resolve at the package
// value once, and the open consequence once. The normal client omits the
// revision, so the room is created through the API and the GM's device is
// seated in it (as in server-comparisons.spec.js).
import { expect, test } from "@playwright/test";
import { hostUrl, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

const r5 = { Package: "aevor-starter", Revision: 5 };

const send = async (request, created, command) => {
  const reply = await request.post(`${hostUrl}/api/rooms/${created.Room}/commands`, {
    headers: { Authorization: `Bearer ${created.Credential}` },
    data: { CommandId: crypto.randomUUID(), BasedOn: 0, Command: command }
  });
  expect(reply.status(), await reply.text()).toBe(200);
};

const events = async (request, room, credential) => {
  const reply = await request.get(`${hostUrl}/api/rooms/${room}/events?after=0&limit=1000`, { headers: { Authorization: `Bearer ${credential}` } });
  expect(reply.status()).toBe(200);
  return (await reply.json()).Events.map((e) => e.Event).filter(Boolean);
};

test("AV-042 revision 5 carries an injury, Resolve and a consequence into the next session, once", async ({ browser, request }) => {
  test.setTimeout(240_000);
  const created = await (await request.post(`${hostUrl}/api/rooms`, { data: { Name: "Ferry night", Rules: r5, DisplayName: "Marlowe" } })).json();
  const gm = await person(browser);

  await gm.page.goto("/src/kernel/index.html");
  await gm.page.evaluate(([room, seat, credential]) => localStorage.setItem(`aevor.seat.${room}`, `${seat}|${credential}`), [created.Room, created.Seat, created.Credential]);
  await ready(gm.page, `#/room/${created.Room}`);
  await expect(gm.page.getByRole("heading", { level: 1, name: "Ferry night" })).toBeVisible({ timeout: 20_000 });
  await gm.page.getByRole("button", { name: "Start the session" }).click();
  await expect(gm.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });

  // The table has a wounded character who has spent Resolve, and an open outcome.
  await send(request, created, { kind: "AddCharacter", fields: { name: "Mara", owner: null } });
  const added = (await events(request, created.Room, created.Credential)).find((e) => e.kind === "CharacterAdded");
  const mara = added.fields.Item1;
  await send(request, created, { kind: "SetCondition", fields: { Item1: mara, condition: "wounded", active: true, Item4: "Lasting" } });
  await send(request, created, { kind: "AdjustResource", fields: { entity: mara, resource: "resolve", delta: -2 } });
  await send(request, created, { kind: "RaiseChoice", fields: { Item1: "UnresolvedOutcome", text: "The ferryman remembers.", subject: null, decider: null } });

  // Before confirming, the game master reads what the package's policy will record.
  const handoff = gm.page.locator("#section-handoff");
  await expect(handoff).toBeVisible({ timeout: 15_000 });
  await handoff.getByRole("button", { name: /^Mara/ }).click();
  const effects = handoff.locator("#handoff-effects");
  await expect(effects).toContainText("Mara: injury wounded carries on.", { timeout: 15_000 });
  await expect(effects).toContainText("Mara: Resolve 1 to 3 (is reset).");
  await expect(effects).toContainText("Open consequence The ferryman remembers. carries on (seen by the table).");
  await standingBar(gm.page, "#section-handoff");

  // Confirm, then start the next session from the confirmed handoff.
  await handoff.getByRole("button", { name: "Confirm the handoff" }).click();
  await expect(handoff.locator("#handoff-list")).toContainText("Mara", { timeout: 15_000 });
  await handoff.getByLabel("Name of the next session").fill("Ferry night two");
  await handoff.getByRole("button", { name: "Start the next session" }).click();
  await expect(gm.page.getByRole("heading", { level: 1, name: "Ferry night two" })).toBeVisible({ timeout: 20_000 });
  await expect(gm.page.locator("#section-history")).toContainText("This session continues a campaign", { timeout: 15_000 });

  // The new room holds the carried state exactly once, under the package's own values.
  const next = await gm.page.evaluate((old) => {
    const key = Object.keys(localStorage).find((k) => k.startsWith("aevor.seat.") && k !== `aevor.seat.${old}`);
    const [seat, credential] = localStorage.getItem(key).split("|");
    return { room: key.slice("aevor.seat.".length), seat, credential };
  }, created.Room);
  const carried = await events(request, next.room, next.credential);
  const kinds = (kind) => carried.filter((e) => e.kind === kind);
  expect(kinds("HandoffEffectsApplied")).toHaveLength(1);
  expect(JSON.stringify(kinds("ConditionChanged"))).toContain("wounded");
  expect(JSON.stringify(kinds("ConditionChanged"))).toContain("Lasting");
  const resolve = kinds("ResourceAdjusted").filter((e) => JSON.stringify(e).includes("resolve"));
  expect(resolve).toHaveLength(1);
  expect(JSON.stringify(resolve[0])).toContain("3");
  const outcomes = kinds("ChoiceRaised").filter((e) => JSON.stringify(e).includes("The ferryman remembers."));
  expect(outcomes).toHaveLength(1);
});
