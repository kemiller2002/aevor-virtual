// A player leaves their own group against the real host (DF-AEVOR-2026-0020 item 11, AV-038).
//
// Starter revision 5 sets `groups.playersMayLeave`; the default (revision 2) does not. The room is
// created through the API on the revision under test, because the page's own create form always
// asks for the host's default. Participants are synthetic.
import { expect, test } from "@playwright/test";
import { clickWhenReady, hostUrl, serverPerson as person, serverReady as ready, standingBar } from "./support.js";

const starter = { Package: "aevor-starter" };
const seatKey = (room) => `aevor.seat.${room}`;

/** Creates a room on `revision` through the API and returns what the host gave the game master. */
const createRoom = async (request, revision, name) => {
  const response = await request.post(`${hostUrl}/api/rooms`, { data: { Name: name, DisplayName: "Marlowe", Rules: { ...starter, Revision: revision } } });
  expect(response.status(), await response.text()).toBe(201);
  return response.json();
};

/** Puts the game master's seat in a page's storage, as taking the seat would have, and opens the table. */
const seatAsGameMaster = async (page, created) => {
  await ready(page, "#/");
  await page.evaluate(([key, value]) => localStorage.setItem(key, value), [seatKey(created.Room), `${created.Seat}|${created.Credential}`]);
  await page.goto(`/src/kernel/index.html#/room/${created.Room}`);
  await page.reload();
};

const join = async (who, created, name) => {
  await ready(who.page, `#/join/${created.Room}?invite=${created.Invite}`);
  await who.page.getByLabel("Your display name").fill(name);
  await who.page.getByRole("button", { name: "Take a seat" }).click();
  await expect(who.page.getByText(`${name}, Player`)).toBeVisible({ timeout: 15_000 });
};

/** Two players with a character each and a group of both, on a started table. */
const tableWithGroup = async (browser, request, revision, name) => {
  const created = await createRoom(request, revision, name);
  const gm = await person(browser);
  const ann = await person(browser);
  const bo = await person(browser);
  await seatAsGameMaster(gm.page, created);
  await expect(gm.page.getByRole("heading", { level: 1, name })).toBeVisible({ timeout: 15_000 });
  await join(ann, created, "Ann");
  await join(bo, created, "Bo");

  const scenario = gm.page.locator("#section-scenario");
  for (const [character, who] of [["First pregenerated character", "Ann"], ["Second pregenerated character", "Bo"]]) {
    await clickWhenReady(scenario.getByRole("button", { name: `${character}: ${who}` }));
  }
  await clickWhenReady(scenario.getByRole("button", { name: "Launch the scenario" }));
  await expect(gm.page.locator("#scenario-launched")).toContainText("Starter scenario", { timeout: 15_000 });
  await clickWhenReady(gm.page.getByRole("button", { name: "Start the session" }));
  await expect(gm.page.locator("#section-history")).toContainText("The session started.", { timeout: 15_000 });

  const section = gm.page.locator("#section-creatures");
  const members = section.getByRole("list", { name: "Members" });
  await expect(members.getByRole("button")).toHaveCount(2, { timeout: 15_000 });
  await gm.page.getByLabel("Group name").fill("The party");
  for (const button of await members.getByRole("button").all()) await button.click();
  await clickWhenReady(section.getByRole("button", { name: "Form the group" }));
  for (const who of [gm, ann, bo]) {
    await expect(who.page.getByRole("list", { name: "Groups" })).toContainText("The party", { timeout: 15_000 });
  }
  return { created, gm, ann, bo };
};

// A refused command is a 422 by design: the browser logs it. Only the seat that sent one may show it.
const unexpected = (who, refused = false) =>
  who.problems.filter((p) => !p.includes("favicon") && !(refused && (p.includes("422") || p.includes("Unprocessable"))));

const groupsOf = (page) => page.getByRole("list", { name: "Groups" });

test("starter r5: a player leaves their own group and the table sees who left; the last member is refused", async ({ browser, request }) => {
  test.setTimeout(240_000);
  const { gm, ann, bo } = await tableWithGroup(browser, request, 5, "Leaving night");

  // Both players hold a character in the group and the package permits leaving: the control is theirs, not the game master's.
  for (const who of [ann, bo]) await expect(groupsOf(who.page).getByRole("button", { name: "Leave this group" })).toBeVisible({ timeout: 15_000 });
  await expect(groupsOf(gm.page).getByRole("button", { name: "Leave this group" })).toHaveCount(0);
  await expect(groupsOf(gm.page).getByRole("button", { name: "End this group" })).toBeVisible();
  await standingBar(ann.page, "#section-creatures");

  await clickWhenReady(groupsOf(ann.page).getByRole("button", { name: "Leave this group" }));

  // Every seat is told, by name, and Ann no longer holds the control. Bo, the last member, still does.
  for (const who of [gm, ann, bo]) {
    await expect(who.page.locator("#section-history")).toContainText("Ann took First pregenerated character out of the group The party.", { timeout: 15_000 });
    await expect(groupsOf(who.page)).toContainText("Members: Second pregenerated character.");
    await expect(groupsOf(who.page)).not.toContainText("First pregenerated character");
  }
  await expect(groupsOf(ann.page).getByRole("button", { name: "Leave this group" })).toHaveCount(0);
  await expect(groupsOf(bo.page).getByRole("button", { name: "Leave this group" })).toBeVisible();

  // The last member cannot leave: the host says why, in words, and the group stays.
  await clickWhenReady(groupsOf(bo.page).getByRole("button", { name: "Leave this group" }));
  await expect(bo.page.locator("#standing")).toContainText("last member", { timeout: 15_000 });
  await expect(groupsOf(gm.page)).toContainText("Members: Second pregenerated character.");
  await standingBar(bo.page, "#section-creatures");

  // The game master can still end it; both players see it go.
  await clickWhenReady(groupsOf(gm.page).getByRole("button", { name: "End this group" }));
  // A player with no creature and no group is shown no creatures section at all, so count the group's row, not the list.
  for (const who of [gm, ann, bo]) await expect(groupsOf(who.page).getByText("The party")).toHaveCount(0, { timeout: 15_000 });

  for (const who of [gm, ann, bo]) {
    expect(unexpected(who, who === bo)).toEqual([]);
    await who.context.close();
  }
});

test("starter r4: the package does not let players leave; there is no control and the host refuses a direct command", async ({ browser, request }) => {
  test.setTimeout(240_000);
  const { created, gm, ann, bo } = await tableWithGroup(browser, request, 4, "Staying night");

  // The group is on every page, but no player is offered a way out.
  for (const who of [gm, ann, bo]) await expect(groupsOf(who.page)).toContainText("Members: First pregenerated character, Second pregenerated character.", { timeout: 15_000 });
  for (const who of [ann, bo]) await expect(groupsOf(who.page).getByRole("button", { name: "Leave this group" })).toHaveCount(0);

  // A player who sends the command anyway is refused by the host, with the reason.
  const leads = { Authorization: `Bearer ${created.Credential}` };
  const events = await (await request.get(`${hostUrl}/api/rooms/${created.Room}/events?after=0&limit=500`, { headers: leads })).json();
  const bodyOf = (kind) => events.Events.map((e) => e.Event).filter((e) => e && e.kind === kind);
  const group = bodyOf("GroupFormed")[0].fields.group;
  const annsSeat = await ann.page.evaluate((prefix) => localStorage.getItem(Object.keys(localStorage).find((k) => k.startsWith(prefix))).split("|"), "aevor.seat.");
  const annsCharacter = bodyOf("CharacterAdded").find((e) => e.fields.owner === annsSeat[0]).fields.Item1;
  const refused = await request.post(`${hostUrl}/api/rooms/${created.Room}/commands`, {
    headers: { Authorization: `Bearer ${annsSeat[1]}` },
    data: { CommandId: crypto.randomUUID(), BasedOn: 0, Command: { kind: "LeaveGroup", fields: { group, entity: annsCharacter } } }
  });
  expect(await refused.text()).toContain("do not let players leave a group");
  await expect(groupsOf(gm.page)).toContainText("Members: First pregenerated character, Second pregenerated character.");

  for (const who of [gm, ann, bo]) {
    expect(unexpected(who)).toEqual([]);
    await who.context.close();
  }
});
