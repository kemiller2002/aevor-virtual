using System.Runtime.InteropServices.JavaScript;

// Entry point required by the WebAssembly SDK. The module is driven entirely
// through the [JSExport] method below; nothing runs here.
return;

// Limen kernel side: owns WASM and browser interop. A pure marshalling shim:
// it never contains a decision, every rule lives in F#.
public partial class AevorWasm
{
    /// <summary>One Limen message for the Aevor page (src/kernel/index.html).</summary>
    [JSExport]
    internal static string Dispatch(string messageJson) =>
        Aevor.Engine.Runtime.dispatch(messageJson);
}
