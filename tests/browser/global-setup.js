// The browser suite drives the real engine, so the WebAssembly build must be
// current. Published here when absent or older than the engine's sources, so
// `npx playwright test` works from a clean checkout.
import { execFileSync } from "node:child_process";
import { existsSync, readdirSync, statSync } from "node:fs";
import { join } from "node:path";

const newest = (dir) =>
  readdirSync(dir, { withFileTypes: true }).reduce((latest, entry) => {
    if (entry.name === "bin" || entry.name === "obj") return latest;
    const path = join(dir, entry.name);
    return Math.max(latest, entry.isDirectory() ? newest(path) : statSync(path).mtimeMs);
  }, 0);

export default function globalSetup() {
  const marker = "build/wasm/wwwroot/_framework/dotnet.js";
  const sources = Math.max(newest("src/engine"), newest("src/kernel/wasm"), newest("src/Aevor.Contracts"));
  if (existsSync(marker) && statSync(marker).mtimeMs >= sources) return;
  execFileSync("dotnet", ["publish", "src/kernel/wasm/Aevor.Wasm.csproj", "-c", "Release", "-o", "build/wasm"], { stdio: "inherit" });
}
