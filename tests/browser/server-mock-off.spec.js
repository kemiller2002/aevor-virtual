// On an ordinary host the mock does not exist (WI-0210, DF-AEVOR-2026-0021).
import { expect, test } from "@playwright/test";
import { hostUrl } from "./support.js";

test("the ordinary host has no mock address and says it is not a mock", async ({ request }) => {
  for (const path of ["/api/mock/scenarios", "/api/mock/scenarios/table/state", "/api/mock/faults"]) {
    expect((await request.get(`${hostUrl}${path}`)).status(), path).toBe(404);
  }
  expect((await request.post(`${hostUrl}/api/mock/scenarios/table/reset`)).status()).toBe(404);
  const launcher = await request.get(`${hostUrl}/?mock=table&seat=gm`);
  expect(await launcher.text()).not.toContain("aevor.seat.");
  const version = await (await request.get(`${hostUrl}/api/version`)).json();
  expect(version.Mock ?? null).toBeNull();
});
