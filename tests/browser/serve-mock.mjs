// Starts the mock-table host for the browser suite (WI-0210).
//
// Playwright starts its web servers side by side, and the ordinary host's
// `dotnet run` is what builds the host; a second `dotnet run` would race it on
// the same obj/ directory. This waits until that host answers, so the build is
// complete and stable, then starts the same build as the mock table: the real
// host, in-memory store, Aevor:Mock on, serving the repository root as its
// site so the page and /api share one origin.
import { spawn } from "node:child_process";
import { existsSync } from "node:fs";
import { setTimeout as sleep } from "node:timers/promises";

const hostPort = process.env.AEVOR_HOST_PORT ?? "5088";
const mockPort = process.env.AEVOR_MOCK_PORT;
if (!mockPort) throw new Error("AEVOR_MOCK_PORT is not set");
const dll = "src/Aevor.Server/bin/Release/net10.0/Aevor.Server.dll";

const answered = async () => {
  try {
    return (await fetch(`http://127.0.0.1:${hostPort}/health`)).ok;
  } catch {
    return false;
  }
};
for (let waited = 0; !(await answered()); waited += 1) {
  if (waited > 170) throw new Error(`the ordinary host never answered on ${hostPort}, so the build is not finished`);
  await sleep(1000);
}
if (!existsSync(dll)) throw new Error(`${dll} is missing after the build`);

const child = spawn("dotnet", [dll], {
  stdio: "inherit",
  env: {
    ...process.env,
    ASPNETCORE_URLS: `http://127.0.0.1:${mockPort}`,
    Aevor__Store: "memory",
    Aevor__Mock: "1",
    Aevor__Site__Root: process.cwd(),
    AEVOR__DATABASE: "",
    DOTNET_NOLOGO: "1"
  }
});
for (const signal of ["SIGINT", "SIGTERM"]) process.on(signal, () => child.kill(signal));
child.on("exit", (code) => process.exit(code ?? 0));
