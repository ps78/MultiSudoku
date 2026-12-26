# Development

How the repository is laid out, and how to build, run and feed it. Start with the short
[README](../README.md); [AGENTS.md](../AGENTS.md) has the working rules.

- [Repository layout](#repository-layout)
- [Architecture](#architecture)
- [Data and resources](#data-and-resources)
- [Building and running](#building-and-running)
- [Known issues and gaps](#known-issues-and-gaps)

---

## Repository layout

```
MultiSudoku.sln
├─ src/
│  ├─ Core/           SudokuLib — the entire engine (net11.0 class library)
│  │  ├─ Build/       Proxy classes + ProxyBuilder: declarative puzzle geometry and topology
│  │  ├─ Interfaces/  ISolverStrategy, ISolver, IMultiSolver, INamed, IObjectState, …
│  │  ├─ POCOs/       Small immutable value types (RowCol, CellSymbolGroup, Intersection, tuples)
│  │  ├─ Strategies/  Human solving techniques, one class per technique, grouped by level
│  │  └─ *.cs         Cell, Partition, Sudoku, MultiSudoku, PencilMarks, Symbol, SymbolSet,
│  │                  SimpleMultiSolver, chains, serializer, HintFinder, ResourceLocator
│  ├─ Api/            SudokuLib.Api — transport-neutral contracts and use cases over the core
│  │  ├─ Contracts/   The DTOs the CLI and both UIs speak
│  │  └─ Services/    GeometryCatalog, PuzzleService, PuzzleLibrary (reads the store),
│  │                  LibraryEditor (writes it), SolverPool, AnalysisJobQueue
│  ├─ Api.Host/       SudokuLib.Api.Host — ASP.NET Core minimal API, one file of endpoints
│  ├─ Cli/            SudokuLib.Cli — the `multisudoku` command-line tool
│  ├─ Export/         SudokuLib.Export — the Excel writer, kept apart for its ClosedXML dependency
│  ├─ Engine/         SudokuLib.Engine — the engine as a client calls it, JSON in and out
│  ├─ Wasm/           SudokuLib.Wasm — src/Engine compiled to WebAssembly, and a benchmark page
│  └─ Data/           SudokuLib.Data — the puzzle store, SQLite via EF Core
│     ├─ Entities/    Geometry, PuzzleType, Puzzle, PuzzleConstraint, Rating, Collection, Source
│     ├─ Import/      One CorpusImporter per bundled corpus, plus the catalogue that runs them
│     ├─ Migrations/  Generated; the schema is applied by running them
│     ├─ Repositories/ IPuzzleRepository and its SQLite implementation
│     ├─ Seed/        The built-in geometries and puzzle types, written as rows
│     └─ *.cs         PuzzleWriter (the generators' write path), PuzzleAnalyser (the rating pass),
│                     GeometryFactory, PuzzleContentHash, PuzzleDatabase
├─ tests/
│  ├─ Core.Tests/     xUnit + FluentAssertions over the engine, 389 tests
│  ├─ Api.Tests/      xUnit + FluentAssertions over the Api layer, 465 tests
│  └─ Data.Tests/     xUnit + FluentAssertions over the store, 123 tests on a real SQLite file
├─ deploy/            Dockerfile and compose file; pi.sh at the root drives the deployment
├─ ui/                pnpm workspace, TypeScript + React + Vite
│  ├─ packages/shared/  API client, wire types, layout maths, the shared SVG grid renderer
│  ├─ apps/
│  │  ├─ ui-builder/  Desktop authoring and inspection tool (dev server on :5173)
│  │  └─ ui-app/      Phone-sized player (dev server on :5174)
│  └─ labs/cube/      Prototype of the 3D Sudoku cube, no backend (:5176); the player's #cube
└─ Resources/         Puzzle corpora and generated MultiSudoku puzzles
```

Everything C# targets **net11.0** with nullable reference types and implicit usings enabled, with
shared settings in `Directory.Build.props`. The engine has no external dependencies, so
that it can be compiled to WebAssembly; **ClosedXML** (Excel export) is in `src/Export`, and the
test projects add xUnit, FluentAssertions and coverlet.

`src/Core/usings.cs` declares global usings for all library namespaces, which is why most files
carry no `using` block. `src/Api/usings.cs` does the same for the Api layer.

### A note on names

The folders are named after their role — `Core`, `Api`, `Cli` — but the assemblies and namespaces
stay under the `SudokuLib` root: `SudokuLib`, `SudokuLib.Api`, `SudokuLib.Api.Host`,
`SudokuLib.Cli`. The root is deliberately *not* `MultiSudoku`, because `MultiSudoku` is the name of
the engine's central type. A namespace segment and a type sharing a name is the classic C#
resolution trap — `MultiSudoku.Core.Sudoku` starts binding against the type rather than the
namespace once the type is in scope — so the collision is avoided rather than worked around.

---

## Architecture

```
     ui-builder ──┐                  ┌── HTTP/JSON ──┐
                  ├── @multisudoku/shared ────────────┤
     ui-app ──────┘                                   │
                                                      ▼
                                              SudokuLib.Api.Host
                                                      │
     multisudoku (CLI) ───────────────────────────────┤
                                                      ▼
                                              SudokuLib.Api
                                          (contracts + use cases)
                                                      │
                                                      ▼
                                                 SudokuLib
                                             (engine, strategies)
```

Two rules shape this:

- **The Api layer owns the use cases, not the transport.** `PuzzleService` knows how to turn a
  geometry id plus a value string into a live `MultiSudoku`, solve it, rate it. The HTTP host is a
  thin translation layer with no logic of its own, and the CLI calls the *same* service in-process
  — no server required, and batch work such as benchmarking 1465 puzzles pays no HTTP cost. The two
  front ends cannot drift apart because there is only one implementation.
- **Both UIs share everything that is hard.** The API client, the wire types and — most
  importantly — the renderer that turns a topology into an SVG live in `@multisudoku/shared`. A
  9×9 grid and a 369-cell cross go through identical code; see
  [Puzzle geometries](engine.md#puzzle-geometries).

---

## Data and resources

**Puzzles live in a SQLite database, not in these files.** `Resources/` is where the corpora are
*imported from* — read once by `multisudoku import` and never on a request. See
[docs/persistence-plan.md](persistence-plan.md) for the schema and why it looks the way it does.
Neither database file is committed and neither goes into an image.

There are two. `MULTISUDOKU_DB` points at the **corpus** — puzzles, ratings, collections, the things
this machine authors and ships to the Pi with `./pi.sh push-db`, which replaces what is up there.
`MULTISUDOKU_USER_DB` points at the **user store** — who plays here and what they have solved, which
is made where it is played and can never be computed again, and so is kept out of the file that gets
overwritten. Both default to a file beside the executable, and a result names its puzzle by content
hash rather than by row id, because that is the only key that means the same thing in two files.

```bash
multisudoku import        # read the bundled corpora into the store
multisudoku rate          # measure difficulty for what has none, on every core
multisudoku rate --parallel 4  # ...on four of them, to leave the machine usable
multisudoku rate --options  # ...and count the ways forward at each step; roughly twice as slow
multisudoku db            # what the store holds
```

Rating spreads its solves over every core — they are independent, so the machine's size is the whole
answer — and writes each rating as it is made, so stopping loses at most the puzzles in hand. The
builder's **Rate the store** panel is the same pass with a progress reading and a stop button.

The API host does the same on start when the store is empty, so a fresh clone still answers with
puzzles; `Store:ImportWhenEmpty` turns that off.

`Resources/` holds both reference corpora and generated output.

| Path | Contents | In git |
| --- | --- | :-: |
| `5CrossMultiSudokus/` | 18 cross puzzles, `.txt` + `.xlsx` per puzzle — historical, import-only | ✓ |
| `opensudoku/` | 4 × 100 puzzles (easy/medium/hard/very_hard), OpenSudoku XML | ✓ |
| `magictour_top1465/` | the classic 1465 hard puzzles, one per line | ✓ |
| `playersforum_hardest_2010/` | ~238 MB extreme-puzzle corpus with difficulty ratings | ✗ ignored |
| `IndexStudies.xlsx` | ad-hoc analysis notebook | ✓ |

Only `readme2010.txt` from the players-forum set is tracked, so that corpus reports itself
unavailable on a fresh clone until you re-download the data. It is 3.1 million puzzles and is not
imported unless named: `multisudoku import --source playersforum --limit n`.

**Cross puzzle format.** These files are history: `multisudoku generate-cross` writes rows now, and
nothing writes here any more. `5CrossSudoku_<nnn>_<difficulty>.txt` is a single line of 369 characters —
one per cell in `Cell.Id` order — with `0` for empty. The difficulty suffix was written from the
hardest technique level alone, plus a `+` if backtracking was used, or `machine` if the human
solver could not finish at all. Re-rating the 18 stored puzzles reproduces only 5 of the 18 labels: eight
puzzles labelled `machine` are solvable with the current catalogue, and the re-rating of the
techniques moved several others down a level. **Labels are snapshots of the strategy set at
generation time, not durable metadata.**

That is exactly what the store fixes. On import the label is kept as the puzzle's
`SourceDifficulty` — what the corpus claimed — and `multisudoku rate` writes a `Rating` keyed by a
hash of the technique catalogue that produced it — and of `Rating.MetricsVersion`, which says which
definition of the numbers wrote them. The two sit side by side, disagreeing where they disagree, and
a rating from an older catalogue or an older metrics definition is reported as stale rather than
passed off as current. Nothing needs regenerating for them to agree, because they were never the
same thing.

`SudokuFactory` ([SudokuFactory.cs](../src/Core/SudokuFactory.cs)) still reads the corpora for
`multisudoku benchmark`; the importers read their files themselves, because the loader discards the
metadata an import wants and reads whole files into memory.
`MultiSudokuStringSerializer` handles the flat-string format; `MultiSudokuExcelWriter` renders a
puzzle plus its solution to a printable `.xlsx`.

---

## Building and running

### Backend

```bash
dotnet build MultiSudoku.sln
```

```bash
dotnet test MultiSudoku.sln
```

Both are clean today: 0 warnings, 220 tests passing in about 15 seconds.

Puzzle corpora are found at runtime by `ResourceLocator`, which walks up from the executing
assembly looking for a `Resources` directory. Set `MULTISUDOKU_RESOURCES` to override it — for a
deployed API host, say, where the corpora sit outside the repository.

### Running a UI — the short way

```powershell
.\run_builder.ps1
```

```powershell
.\run_player.ps1
```

These use the **backend on the Pi**, which is where the 3.1M-puzzle store lives. Nothing starts
locally except the UI: its dev server proxies `/api` to `http://AndromedaPI:8081`, so the page stays
on one origin and no CORS negotiation is involved. `-Anyway` starts the UI without waiting for the
Pi to answer.

```powershell
.\run_builder_local.ps1
```

```powershell
.\run_player_local.ps1
```

These use a **backend on this machine** — the one to use while changing it, since the Pi runs
committed code. Each starts the API host in the background if it is not already up, installs the
frontend dependencies on first run, opens a browser, and then runs that UI's dev server in the
foreground. Ctrl+C stops the UI; the API host keeps running, so starting the other UI afterwards
reuses it rather than starting a second one.

Which backend a dev server talks to is decided when it boots, from `MULTISUDOKU_API_TARGET`. To
point the same UI at the other one, stop it first.

Bringing the backend up takes about 3.5 seconds warm, nearly all of it the build. It used to take
7.6: `dotnet run` re-checked the build and added a process of its own, and — the larger half —
both the "is it already running?" check and the readiness poll asked over HTTP, which against a
port nothing is listening on waits out its full three-second timeout rather than failing fast. The
launcher now builds explicitly, runs the built assembly, and probes the port over TCP before it
tries HTTP.

```powershell
.\stop.ps1
```

stops the UI dev servers, which is all that runs locally when the UIs are pointed at the Pi. The
backend up there is deliberately left alone; `./pi.sh down` is for that.

```powershell
.\stop_local.ps1
```

stops the API host on this machine. Add `-IncludeUi` to stop the dev servers too. All four
launchers take `-NoBrowser`, and the local pair takes `-SkipBackend` to leave the API alone —
useful when it is already running under a debugger.

The API host runs hidden with its output in `.run/api.out.log` and `.run/api.err.log`, and its
process id in `.run/api.pid`. `stop_local.ps1` uses that id *and* whatever currently holds port
5199, so it also stops a host you started by hand.

Shared logic lives in `scripts/common.ps1`; the six root scripts are thin wrappers over it.

### The backend on the Pi

```bash
./pi.sh deploy      # provision, ship, build on the Pi, start
./pi.sh status
./pi.sh push-db        # upload the local corpus, ratings and all
./pi.sh pull-db        # fetch the corpus back
./pi.sh pull-db-user   # fetch who plays there and what they have solved, to debug against
./pi.sh backup-status  # the nightly offsite backup: scheduled? configured? what did it do?
```

One script for everything that happens on the other machine, run from Git Bash. The store up there
is the whole 3.1M-puzzle players-forum corpus, which is built and rated here and pushed as a file —
rating it on a four-core Pi would take days.

The Pi backs itself up without being asked: `deploy/backup/backup.sh` runs from cron at 04:30 and
ships the store over FTP with TLS to an offsite account, the user store nightly because it is
kilobytes and irreplaceable, the corpus on Sundays because it is 1.6 GB and can be rebuilt.
[deploy/README.md](../deploy/README.md) has the rest of both stories, including the one thing that is
deliberately not done yet: the player app still has no sign-in screen.

### Running the pieces directly

```bash
dotnet run --project src/Api.Host
```

Serves on `http://localhost:5199`. See [The HTTP API](api.md) for the endpoints.

Both dev servers proxy `/api` to whatever `MULTISUDOKU_API_TARGET` names, defaulting to that host,
so start it first. Then, once:

```bash
cd ui && pnpm install
```

and thereafter:

```bash
cd ui && pnpm dev
```

which runs the builder on <http://localhost:5173> and the player on <http://localhost:5174>.
`pnpm dev:builder` and `pnpm dev:app` run one at a time; `pnpm build` builds both;
`pnpm typecheck` type-checks the workspace and `pnpm test` runs vitest over it.

pnpm is pinned via `packageManager` in `ui/package.json`. `esbuild` is listed under
`pnpm.onlyBuiltDependencies` because pnpm blocks install scripts by default and Vite's bundler
needs its own to link the platform binary.

### The CLI

The executable is named `multisudoku`:

```bash
dotnet run --project src/Cli -- help
```

| Command | What it does |
| --- | --- |
| `geometries` | list the geometries the core can build |
| `strategies` | list the solving techniques, easiest first |
| `library [<collection>]` | list the bundled corpora, or the puzzles in one; `--difficulty` and `--min-total-score`/`--max-total-score` narrow it, `--sort`/`--desc` order it |
| `show <collection> <puzzle>` | print a puzzle, optionally with `--marks` |
| `solve` | brute-force solve, reporting how many solutions exist |
| `analyze` | human solve; `--path` prints every deduction, `--options` counts the ways forward |
| `generate` | generate standard puzzles at a target difficulty |
| `generate-cross` | generate cross puzzles into `Resources/`, auto-numbered |
| `export` | write a puzzle and its solution to `.xlsx` |
| `benchmark` | parallel brute-force benchmark over a corpus |
| `explain` | human solve, printing each technique's premise coloured on the board |
| `mine-examples` | find worked examples for the technique pages, and the practice boards |

A puzzle comes either from the bundled library (`--collection hard --puzzle 3`, or as two
positional arguments) or directly (`--geometry cross5-9x9 --values <string>`, or `--file`).

```bash
dotnet run --project src/Cli -- analyze --collection very_hard --puzzle 0 --path
```

---

## Known issues and gaps

Verified against the current commit.

### Recently fixed

- **There was no layout model, and that blocked every view.** `MultiSudokuProxy.Topology` was
  declared, documented `TODO: implement this`, and always empty; the only working layout code was
  `MultiSudokuExcelWriter.GetTopology`, which hardcoded two geometries and recovered coordinates by
  parsing cell *names*. Topology is now produced by `ProxyBuilder`, which knows the geometry:
  `SudokuProxy.Topology` holds each cell's position within its own grid, `MultiSudokuProxy` places
  each grid at an origin, and `Topology` composes them into one coordinate space keyed by cell
  name. A cell shared by two grids is reached through both, and the two routes **must** agree —
  a disagreement throws rather than silently mis-drawing. The Excel writer is now a consumer of
  this rather than the only implementation.
- **There was no JSON serialization and no HTTP surface.** Both exist now; see
  [The HTTP API](api.md).
- **Two hardcoded paths blocked portability.** `SudokuFactory.ResourcePath` was an absolute
  `d:\Code\MultiSudoku\Resources` and the CLI's puzzle directory was relative to the build output.
  Both now go through `ResourceLocator`, which searches upward from the executing assembly and can
  be overridden with `MULTISUDOKU_RESOURCES`.

- **`SolutionState` was sticky once `Invalid`.** `Sudoku.Update()` only assigned `_solutionState`
  when it was not already `Invalid`, and never reset it, so a Sudoku never recovered after a
  conflict had been removed again. It now derives the state from the partitions alone, the way
  `Partition.Update()` already did.
- **`MultiSudoku.Cells` was not in reading order for N ≥ 10.** Ids come from
  `Extensions.GenerateIds`, which sorted names as plain strings, so a 16×16 grid yielded
  `1-1, 1-10, 1-11, …, 1-2`. Ordering now goes through `NaturalNameComparer`, which compares runs
  of digits by numeric value. Ids for 9×9 and for the 5-cross are unchanged, so the stored puzzle
  files and their difficulty labels are unaffected.
- **Proxy equality was broken at every level, which disabled the solver's structure guard.**
  `MultiSudokuProxy.Equals` unconditionally returned `true`, and `SudokuProxy.Equals` tested
  `BlockSize.Equals(other.BlockSize)` with the `!` missing. Together these meant
  `SimpleMultiSolver.Solve` never rejected a puzzle whose shape did not match the `Structure` it
  had precomputed — a solver built for a 9×9 silently accepted a 369-cell cross and operated on
  the first 81 cells. All three proxy levels now compare structurally, matching Sudokus,
  partitions and cells **by name rather than by enumeration order**, because they are stored in
  sets whose order is not part of the puzzle's structure. The guard is live again: it accepts a
  builder-made proxy and one regenerated by `MultiSudoku.CreateProxy()` as equal, and throws on a
  genuine mismatch.
- **`Extensions.ToBitString` printed indices instead of bits** — it appended `i` rather than
  `a[i]`.

### Bugs

None currently known.

Three were found and fixed while extending the strategy catalogue, all worth knowing about because
the same traps are easy to fall into again:

- **The deadly-pattern frame was wrong on a MultiSudoku.** A unique rectangle is only deadly if
  swapping its two symbols leaves every partition holding the same symbols, and "the four corners
  cover exactly two blocks" only expresses that on a single grid. In a shared block a corner also
  sits in the rows and columns of the neighbouring grid, and the swap has to balance there too.
  `DeadlyPattern.IsDeadly` now checks the balance directly, per partition; unique rectangle type 4
  was removing a true candidate from a stored cross puzzle before it did.
- **`UniqueRectangleType2Strategy` had no deadly-pattern check at all** — it accepted any four
  cells on two rows and two columns.
- **`DoubleImplicationChainStrategy` had an unbounded recursive search.** Its two siblings
  (`XChainStrategy`, `RemotePairStrategy`) both cap the number of chains they examine; this one
  did not, and on a 5-cross it spent four minutes on a single puzzle to find nothing. It now has
  the same `MaxChains` cap.

A fourth was found by the practice boards, which apply one technique at a time to positions no
solve would hand it:

- **`BiValueUniversalGraveStrategy` fired with a single waiting to be written.** A BUG needs every
  empty cell but one to have exactly two candidates, and the strategy only refused cells with more
  than three — so on a board with a one-candidate cell it placed a wrong value. Inside a solve it
  never happened, because the naked single is cheaper and always fires first. Checking every
  practice board's firings against its solution is what caught it.

### Missing pieces

1. **`SudokuFactory.Create(size, difficulty)`** is still `NotImplementedException`, and there are
   now two implementations of the same idea beside it: the CLI's `generate` command and
   `GenerationRunner` behind `/api/generation/run`. They are not the same generator — the CLI is
   single-threaded, matches `MaxLevel`, and writes the puzzle to the console as well as the store;
   the run is parallel, matches the label a rating carries, and reports progress. The shared part
   is "generate randomly, rate, discard the misses", and that is what a factory would own.

2. **`SudokuWriter.Write`** is a stub that constructs — and does not even throw — a
   `NotImplementedException` ([SudokuWriter.cs:22](../src/Core/SudokuWriter.cs#L22)).

3. **The builder authors compositions only.** Several grids of one block shape, overlapping in
   whole blocks, can be laid out in the shape editor and kept as a geometry — see
   [Composed shapes](engine.md#composed-shapes). Anything the composed kind cannot express still needs a
   `ProxyBuilder` factory and a deploy: irregular (jigsaw) blocks, extra regions such as a diagonal
   or Windoku, and figures mixing grids of different sizes. The `explicit` geometry kind, where a
   row would carry the whole cell and partition layout rather than naming a factory, is designed
   for those and not yet built.

4. **The option count is measured but not scored.** `MeanOptions`, `MinOptions` and
   `ForcedStepCount` are stored when a run asks for them, and nothing uses them to decide a level —
   on the bundled corpora no blend of them with the technique scores beat the scores alone. That
   result is against the corpora's own labels rather than against human solving times, so it is the
   conclusion most worth revisiting if a source of real timings ever appears.

5. **Full-house steps report an empty symbol set.** `FullHouseStrategy` puts a value in the last
   empty cell of a partition but the resulting `CellSymbolGroup` carries no symbols, so a solve
   step shows the cell with a blank value (`2-2=` in the CLI's `--path` output). Cosmetic, but it
   is visible in the step inspector.

### Stale comments and cosmetics

1. Two prominent `TODO`s appear to be **obsolete** — both were probed and behave correctly today:
   - [MultiSudoku.cs:288](../src/Core/MultiSudoku.cs#L288) claims cells and partitions in an overlap
     only reference one Sudoku. They reference both: shared cells report 2 Sudokus and 5
     partitions, and `Row/Col/Block/GetFullIndex` resolve correctly per grid.
   - [SingleBacktrackingStrategy.cs:9](../src/Core/Strategies/SingleBacktrackingStrategy.cs#L9) claims
     state save/restore ignores cells outside the selected Sudoku. `MultiSudoku.GetState()`
     covers every sub-Sudoku, and a round-trip restores all 369 cells including shared ones.

   Verify before relying on either, then delete the comments.

2. `SolutionState.Unkown` is misspelled ([Enums.cs:17](../src/Core/Enums.cs#L17)) and is public API.
   `InvalidationFlags` ([Enums.cs:47](../src/Core/Enums.cs#L47)) is dead code.
   `Partition.GetStrongPairs` and `GetConjugatePairs` are byte-identical.
   `Sudoku.FindDifference` is marked `TODO: remove`.

3. **Test gaps:** `FullHouseStrategy` has no test (`// TODO: TestFullHouseStrategy`), and neither
   does `HumanStrategy` as a whole. Strategy tests cover a single crafted position each — the
   broad safety net is `TestForInconsistencies`, which applies a strategy to the bundled
   puzzle/solution pairs and asserts it never eliminates a candidate that belongs to the true
   solution. That catches unsound eliminations but not missed deductions, and it only runs on
   9×9 puzzles: the cross-geometry soundness check that found the deadly-pattern bug above is
   not in the test suite, because brute-forcing 18 cross puzzles for their reference solutions
   takes too long for a unit test. `TestStrategyCatalogue` covers the classification instead.
