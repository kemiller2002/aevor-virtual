// Real-browser checks for the application pages.
//
// The .NET tests prove the engine decides correctly; they cannot prove a page
// loads. These tests serve the repository root (the pages reach into
// node_modules/ for Forma and Folio) and drive the pages in Chromium.
import { existsSync } from "node:fs";
import { defineConfig, devices } from "@playwright/test";

// Ports are overridable so two checkouts on one machine do not share (and
// silently reuse) each other's servers: AEVOR_PAGE_PORT, AEVOR_HOST_PORT.
const port = Number(process.env.AEVOR_PAGE_PORT ?? 4321);
const origin = `http://127.0.0.1:${port}`;
const hostPort = Number(process.env.AEVOR_HOST_PORT ?? 5088);
process.env.AEVOR_HOST_PORT = String(hostPort);

// Some environments ship a Chromium that Playwright did not download itself.
// Where that binary exists it is used as-is; everywhere else Playwright
// resolves its own, so CI needs no special case.
const preinstalledChromium = "/opt/pw-browsers/chromium";
const launchOptions = existsSync(preinstalledChromium) ? { executablePath: preinstalledChromium } : {};

export default defineConfig({
  testDir: "./tests/browser",
  globalSetup: "./tests/browser/global-setup.js",
  fullyParallel: false,
  workers: 1,
  forbidOnly: !!process.env.CI,
  retries: 0,
  timeout: 60_000,
  reporter: process.env.CI ? [["github"], ["list"]] : [["list"]],
  use: { baseURL: origin, trace: "retain-on-failure" },
  // Chromium always; `AEVOR_BROWSERS=firefox,webkit` adds the others (the
  // server spec runs once, in Chromium).
  projects: [
    { name: "chromium", use: { ...devices["Desktop Chrome"], launchOptions } },
    ...(process.env.AEVOR_BROWSERS ?? "")
      .split(",")
      .filter((name) => ["firefox", "webkit"].includes(name))
      .map((name) => ({ name, testIgnore: /server(-[a-z]+)?\.spec\.js/, use: { ...(name === "firefox" ? devices["Desktop Firefox"] : devices["Desktop Safari"]) } }))
  ],
  webServer: [
    {
      command: `python3 -m http.server ${port} --bind 127.0.0.1`,
      url: `${origin}/src/kernel/index.html`,
      stdout: "ignore",
      stderr: "ignore",
      reuseExistingServer: !process.env.CI,
      timeout: 60_000
    },
    // The real session host, over the in-memory event store: the same
    // pipeline, access and visibility rules as the PostgreSQL store, with
    // nothing to provision. tests/browser/server.spec.js drives it.
    {
      command: "dotnet run --project src/Aevor.Server/Aevor.Server.fsproj -c Release --no-launch-profile",
      url: `http://127.0.0.1:${hostPort}/health`,
      env: { ASPNETCORE_URLS: `http://127.0.0.1:${hostPort}`, Aevor__Store: "memory", DOTNET_NOLOGO: "1",
        // Synthetic research settings for the specs only: a throwaway salt, and a designated reviewer with a throwaway token.
        Aevor__Research__ExportSalt: "browser-spec-salt-0123456789", Aevor__Research__ExportDestination: "synthetic spec storage (not real)", Aevor__Research__BackupLifecycle: "synthetic: none kept", Aevor__Research__RegisterPath: "test-results/spec-export-register.json", Aevor__Research__Reviewer: "Spec Reviewer", Aevor__Research__ReviewerToken: "browser-spec-reviewer-token-0123456789abcdef" },
      stdout: "ignore",
      stderr: "ignore",
      reuseExistingServer: !process.env.CI,
      timeout: 180_000
    }
  ]
});
