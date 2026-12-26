/**
 * The solver, compiled to WebAssembly (src/Wasm), running off the page's thread. Started by
 * src/engine/engine.ts.
 *
 * A worker rather than the page because a call blocks whatever thread it is on: a hint on a cross
 * is tens of milliseconds and a stalled one far more, and the board has to go on answering taps
 * meanwhile. Loading the runtime is the same story — compiling megabytes of WebAssembly is not
 * something to do between two frames.
 *
 * A plain file in public/ rather than a module Vite bundles, because what it does is import the
 * .NET runtime from public/engine at run time, and Vite's dev server rewrites a worker's dynamic
 * imports — it asks for dotnet.js as a module to transform, and the runtime never starts. Served
 * as it is, it imports exactly what is on disk, in development and in a build alike.
 *
 * The protocol is three messages: `ready` or `failed` once, when the runtime has loaded or could
 * not, and a `result` for every call, carrying the id it was asked under. A call is the name of a
 * method src/Wasm/Exports.cs exports and its arguments, all strings and numbers; the answer is a
 * string — JSON for everything but CountSolutions.
 */

const engine = (async () => {
  // relative to this file, so it works under whatever base the app is served from
  const { dotnet } = await import(new URL('engine/_framework/dotnet.js', self.location.href).href);

  const runtime = await dotnet.create();
  const assembly = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
  return assembly.SudokuLib.Wasm.Exports;
})();

engine.then(
  () => self.postMessage({ type: 'ready' }),
  (error) => self.postMessage({ type: 'failed', error: String(error) }),
);

// A listener, never `self.onmessage`: the runtime reads a worker that has an onmessage handler as one
// of its own thread workers, and `dotnet.create()` then waits for its instructions for ever — no
// error, no `failed`, just a solver that never becomes ready.
self.addEventListener('message', async (event) => {
  const { id, op, args } = event.data;

  try {
    const exports = await engine;
    const method = exports[op];
    if (!method) throw new Error(`The engine has no ${op}.`);

    self.postMessage({ type: 'result', id, result: method(...args) });
  } catch (error) {
    self.postMessage({ type: 'result', id, error: error instanceof Error ? error.message : String(error) });
  }
});
