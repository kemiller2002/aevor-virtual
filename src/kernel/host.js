// Limen kernel side: browser interop only, for the Aevor page.
//
// Loads the published .NET WebAssembly runtime, hands each Limen message, as
// JSON, to the [JSExport] in the Aevor.Wasm shim and starts Limen's
// BrowserKernel. It never inspects a message: every application decision is
// made by the F# engine on the far side of the transport (src/engine).
import { BrowserKernel } from "../../node_modules/@echelon-foundry/limen/dist/kernel/browser-kernel.js";
import { focusCapability } from "../../node_modules/@echelon-foundry/limen/dist/capabilities/focus/index.js";
import { scheduleCapability } from "../../node_modules/@echelon-foundry/limen/dist/capabilities/schedule/index.js";

// Relative to this module, so it resolves the same in a checkout and over HTTP.
const FRAMEWORK = "../../build/wasm/wwwroot/_framework";

class WasmEngineTransport {
  #dispatch = null;

  async start() {
    const { dotnet } = await import(`${FRAMEWORK}/dotnet.js`);
    const runtime = await dotnet.withDiagnosticTracing(false).create();
    const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    const dispatch = exports.AevorWasm?.Dispatch;
    if (typeof dispatch !== "function") {
      throw new Error("AevorWasm.Dispatch export not found; run `npm run build:wasm` to republish the engine.");
    }
    this.#dispatch = dispatch;
  }

  async dispatch(message) {
    if (this.#dispatch === null) throw new Error("dispatch() called before start()");
    return JSON.parse(this.#dispatch(JSON.stringify(message)));
  }
}

// Limen reports a bridge failure to its diagnostics sink rather than throwing,
// so the default no-op sink would make a broken engine look like an empty page.
const diagnostics = {
  report(event) {
    if (event.kind === "BridgeError") {
      console.error(`[limen] bridge error during ${event.phase}: ${event.detail}`);
    } else if (event.kind === "Handshake" && event.verdict.kind === "Incompatible") {
      console.error(`[limen] engine and kernel are incompatible: ${JSON.stringify(event.verdict.reason)}`);
    } else {
      console.debug("[limen]", event.kind);
    }
  }
};

// The room named by the address and the name this device remembers for it:
// read without the engine, because a failed load has no engine to ask
// (AV-087). Mechanism only: the engine wrote the name, the page only shows it.
const rememberedRoom = () => {
  const match = /^#\/(?:join|room)\/([^/?]+)/.exec(location.hash);
  if (match === null) return null;
  const room = decodeURIComponent(match[1]);
  let name = null;
  try {
    name = localStorage.getItem(`aevor.room.${room}`);
  } catch {
    name = null;
  }
  return { room, name };
};

const showFailure = (error) => {
  console.error("[aevor] the engine did not start:", error);
  document.documentElement.dataset.kernel = "failed";
  const panel = document.getElementById("load-failed");
  if (panel === null) return;
  const remembered = rememberedRoom();
  const name = document.getElementById("load-failed-room");
  if (name !== null && remembered !== null) {
    name.textContent = remembered.name ? `${remembered.name} (room ${remembered.room})` : `Room ${remembered.room}`;
    document.getElementById("load-failed-room-line")?.removeAttribute("hidden");
  }
  document.getElementById("loading")?.setAttribute("hidden", "");
  panel.removeAttribute("hidden");
  document.getElementById("load-retry")?.addEventListener("click", () => location.reload());
};

// Starts the kernel. Its status is published on <html data-kernel> so the page
// and its browser tests can tell "running" from a failed start.
export async function startApp() {
  try {
    const kernel = new BrowserKernel(new WasmEngineTransport(), document, diagnostics, { requireHandshake: true, capabilities: [scheduleCapability(), focusCapability()] });
    // start() resolves once every effect of the first reply has completed. A
    // polling timer re-arms for as long as the page lives, so that cascade
    // never ends; the kernel is running as soon as it leaves "starting".
    const publish = () => {
      document.documentElement.dataset.kernel = kernel.status;
    };
    const watch = setInterval(() => {
      if (kernel.status !== "unstarted" && kernel.status !== "starting") {
        publish();
        clearInterval(watch);
      }
    }, 50);
    await kernel.start();
    clearInterval(watch);
    publish();
    if (kernel.status !== "running") showFailure(new Error(`kernel status ${kernel.status}`));
  } catch (error) {
    showFailure(error);
  }
}
