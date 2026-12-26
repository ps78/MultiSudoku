# src/Wasm — the engine in the browser

The engine compiled to WebAssembly, callable from JavaScript, and a page that times it. **The player
app solves with it**: hints, Fill marks and the answer behind Check run on the phone or laptop, and
the server answers only until the engine has loaded. See *Solving in the player* in AGENTS.md for
how it is wired, built and shipped; this file is about the engine itself and what it costs.

## What is here

| Piece | What it is |
| --- | --- |
| `src/Engine` (`SudokuLib.Engine`) | The engine as a client calls it: a geometry *recipe* and value strings in, JSON out. An ordinary net11.0 library, tested natively. |
| `Exports.cs` | `[JSExport]` wrappers over it, one line each: `Solve`, `CountSolutions`, `Candidates`, `Hint`, `Analyze`, and `Bench`. |
| `wwwroot/` | The benchmark page, and `bench-data.json`: the 18 bundled 5-cross puzzles and the first 20 of magictour's top 1465. |
| `scripts/wasm-bench.ps1` | Publishes this, runs `multisudoku engine-bench` for the native figures, and serves both builds to the LAN on port 5180. |

A geometry is named by its recipe — `{"kind":"cross5","blockRows":3,"blockCols":3}`, with
`"origins"` for a composed one — because the browser has no catalogue to look an id up in. The
recipe goes through `ProxyBuilder.BuildOfKind`, the same switch a stored row goes through.

**A hint from here is the server's hint.** The reasoning moved into `src/Core/HintFinder.cs` and
both `PuzzleService.Hint` and `PuzzleEngine.Hint` wrap it; the JSON is `HintDto` field for field.
`tests/Api.Tests/TestPuzzleEngine.cs` plays a whole puzzle hint by hint and compares every answer
as JSON, and does the same for solving, candidates, a cross and a composed recipe.

## Running the benchmark

```powershell
.\scripts\wasm-bench.ps1           # interpreted build, then serve
.\scripts\wasm-bench.ps1 -Aot      # ahead-of-time build; needs: dotnet workload install wasm-tools (elevated)
```

Open the LAN address it prints on a phone on the same Wi-Fi, choose a build, press **Run**. The
page times each call inside the engine, shows the native time beside it, and puts a summary in a
box to copy back. `?auto` starts it on load. Clear the **human** box for a quick run: the full human
solves of the crosses take minutes.

## Why not .NET 8

The repository's SDK compiles a one-element collection expression into a synthesized
`<>z__ReadOnlySingleElementList` type, and .NET 8's WebAssembly runtime cannot load it
("VTable setup … failed") — so every hint died on the first such list. .NET 10's runtime loads it,
which is why this shell moved first; the whole repository moved to 10 after it, and to 11 since. The Docker image never
builds it.

## Trimming

`StrategyFactory` discovers techniques by reflection, so the trimmer cannot see that any of them is
used. The csproj roots the whole `SudokuLib` assembly; without that, a published build is a solver
with no techniques.

## Measurements

First run, 2026-10-09, on the development desktop (16 threads), Chrome in the desktop app's
browser pane against `multisudoku engine-bench` (Release, after a warm-up call) on the same
machine. Interpreted build; the runtime loaded in 0.2–0.3 s and is 1.9–2.1 MB over the wire with
Brotli. Every call answered exactly as the native run did.

| Task | Shape | Native mean / max | WebAssembly mean / max | × |
| --- | --- | --- | --- | --- |
| solve (brute force, 2 solutions) | 9x9 | 3.0 / 4.3 ms | 35 / 53 ms | 11.5 |
| hint on the untouched puzzle | 9x9 | 2.7 / 4.5 ms | 32 / 56 ms | 11.5 |
| human solve, full strength | 9x9 | 88 / 431 ms | 1.0 / 5.3 s | 11.4 |
| solve | 5-cross | 28 / 84 ms | 321 / 839 ms | 11.5 |
| hint on the untouched puzzle | 5-cross | 22 / 40 ms | 252 / 577 ms | 11.6 |
| human solve, full strength | 5-cross | 2.5 / 10.8 s | 28 / 119 s | 11.2 |

The ahead-of-time build, same machine and browser, same answers again. It loads in 0.3 s but is
15.4 MB, 3.4 MB over the wire — the interpreted one is 2 MB:

| Task | Shape | Native mean / max | AOT mean / max | × |
| --- | --- | --- | --- | --- |
| solve | 9x9 | 3.0 / 4.3 ms | 9.1 / 13 ms | 3.0 |
| hint on the untouched puzzle | 9x9 | 2.7 / 4.5 ms | 9.5 / 13 ms | 3.5 |
| human solve, full strength | 9x9 | 88 / 431 ms | 511 ms / 2.6 s | 5.8 |
| solve | 5-cross | 28 / 84 ms | 55 / 144 ms | 2.0 |
| hint on the untouched puzzle | 5-cross | 22 / 40 ms | 50 / 105 ms | 2.3 |
| human solve, full strength | 5-cross | 2.5 / 10.8 s | 12.4 / 61 s | 4.9 |

What it says:

- **Interpreted, the engine is about 11.5× slower than native**, evenly across the work. AOT brings
  the brute-force solver and a hint to 2–3.5×, which is as good as WebAssembly gets.
- **The human solve stays at about 5× even compiled.** It is the part of the engine that allocates
  hardest, and the browser's garbage collector is single-threaded and non-concurrent; the brute-force
  solver allocates little and closes the gap. Making the strategies allocate less would pay off here
  more than anywhere else — the same conclusion the rating pass reached natively.
- **A hint is fine either way**, and fine interpreted. A hint deep in a hard cross can cost up to a
  human solve's worth of technique passes, though, and those are the ones a phone will feel.
- **Analysis and generation of crosses are not fine on one thread**, AOT or not: a minute for the
  stalled cross on a fast desktop. They have to go to a Web Worker either way so the page stays
  alive, and a whole-solve job on a phone is the case to measure before moving it.
- **On a phone** (first run, 2026-10-09, against the same desktop-native column): AOT 1.3–4.8×,
  interpreted 4–20×+. The AOT phone is about as fast as the AOT desktop — the phone's core keeps
  up — while the interpreter spreads wider. Per-task figures were not kept.
- **The Pi has not been timed.** `multisudoku engine-bench` in the container would give the
  number the whole plan turns on — whether a phone beats the server it would replace — but the
  deployed CLI predates the command.
