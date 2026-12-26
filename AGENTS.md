# AGENTS.md

Working notes for AI agents in this repository. Read [README.md](README.md) first for what the
project *is*, and [docs/development.md](docs/development.md), [docs/engine.md](docs/engine.md),
[docs/api.md](docs/api.md) and [docs/frontend.md](docs/frontend.md) for how it works; this file
covers how to work in it without breaking things. Keep the README a short overview: detail goes in
`docs/`, and no names of real people anywhere.

## Commands

```bash
dotnet build MultiSudoku.sln
```

```bash
dotnet test MultiSudoku.sln
```

CI (`.github/workflows/ci.yml`) runs these, the web checks below and the image build on every pull
request, on Linux.

Baseline: build is clean (0 warnings) and **all four test projects stay green**. The counts move with
the technique examples, since each one is re-verified as its own test case. Run a single test class
with `dotnet test --filter FullyQualifiedName~TestStrategies`.

Frontend, from `ui/`:

```bash
pnpm install && pnpm typecheck && pnpm test && pnpm build
```

`pnpm test` runs vitest across the workspace — the pure logic (`board`, `layout`, `router`), the
cube lab's model in node, and two things that need a dom: the keyboard hook, and the player's input
handling driven end to end against a stubbed `fetch`. That last one exists because of a bug it
would have caught, where the pad and the keyboard disagreed about Marks mode.

To run the thing, from the repository root. **The plain launchers use the backend on the Pi; the
`_local` ones use a backend on this machine** — same UI either way, and the difference is one
environment variable that tells the Vite dev server where to proxy `/api`:

```powershell
.\run_builder.ps1        # builder UI against AndromedaPI:8081, the 3.1M-puzzle store
.\run_player.ps1         # same, with the player UI
.\stop.ps1               # stop the UI dev servers (nothing else runs locally in this mode)

.\run_builder_local.ps1  # API host in the background + the builder UI in the foreground
.\run_player_local.ps1   # same, with the player UI
.\stop_local.ps1         # stop the local API host; -IncludeUi also stops the dev servers
```

Use the `_local` pair whenever you are changing the backend; the Pi runs committed code. **Both UIs
say which of the two they reached**: an amber `local` badge beside the title whenever the host that
answered `/api/health` is not running in `Production`. The page is same-origin either way — the dev
server proxies `/api` to whatever it was pointed at — so that badge is the only thing on screen that
distinguishes the Pi's three-million-puzzle store from a local database. It matters most in the
builder, where everything on the toolbar writes. The local
launchers start the API only if `/api/health` does not already answer, so running one after the
other reuses a single backend. `-NoBrowser` is on all four, `-SkipBackend` on the local pair, and
`-Anyway` on the Pi pair starts the UI without waiting for the Pi to answer. `-Https` on the two
player launchers serves the dev server over HTTPS on every interface with a self-signed certificate
(`@vitejs/plugin-basic-ssl`), which is what gives a phone on the LAN a camera: `getUserMedia` exists
only in a secure context, and a LAN address over plain HTTP is not one. Accept the certificate once
per device; if the phone cannot connect at all, the Windows firewall is the usual reason. Shared logic is in
`scripts/common.ps1`; the root scripts are thin wrappers. The host runs hidden with its output in
`.run/`, which is git-ignored.

A dev server reads its proxy target once, at boot. Pointing the same UI somewhere else means
stopping it first — the launcher says so rather than pretending it re-aimed a running one.

**`Start-Api` runs the host in the `Development` environment with both authentication bypasses on**,
because the API refuses strangers now and a UI on this machine is a stranger to it: there is no
Cloudflare Access in front of a local host. `Auth:AdminBypass` is what lets the builder reach an
admin endpoint and `Auth:PlayerBypass` is what makes `X-Player` an identity. Neither can escape:
**the host refuses to start with either of them set outside `Development`**, and the compose file
pins the deployment to `Production`. If you start the host by hand and everything answers 401 or
503, this is why.

**The plain `run_builder.ps1` / `run_player.ps1` pair now proxies to the published hostnames**, not
to `AndromedaPI:8081` — the Pi's port is loopback-only and the tunnel is the way in. They still do
what they always did: this working copy's UI against the store on the Pi.

`run_player.ps1` needs nothing extra. You sign in through the proxy exactly as on the published app;
the session cookie has no `Domain` attribute, so it binds to `localhost` and works, and browsers
accept a `Secure` cookie there because localhost counts as a trustworthy origin.

`run_builder.ps1` needs a **Cloudflare Access service token**, because the builder's hostname has an
Access application in front of it and a dev server is not a browser: it has no Access cookie and is
answered with a login page. Set `MULTISUDOKU_ACCESS_CLIENT_ID` and `MULTISUDOKU_ACCESS_CLIENT_SECRET`
and the script passes them to the proxy, which puts them on every call; the script says how to make
one when they are missing. To *use* the builder rather than change it, open its hostname in a
browser.

The Pi itself is `./pi.sh` (Git Bash), which deploys, starts, stops, moves the database in both
directions, and shows what the deployment is configured with (`./pi.sh env`). See
[deploy/README.md](deploy/README.md).

`Start-Api` builds the solution itself and launches the built assembly, rather than handing both
jobs to `dotnet run` — the recorded pid is then the host rather than a wrapper around it, and the
build is a visible step instead of an unexplained pause. If the assembly is not where the SDK
usually puts it, it falls back to `dotnet run --no-build`.

**Never poll with `Invoke-WebRequest` to find out whether something is up yet.** Against a port
nothing is listening on it does not fail fast, it waits out its whole `-TimeoutSec` — three seconds
per attempt. `Test-PortAccepting` is a TCP probe that answers in milliseconds; ask it first and
only pay for HTTP once something is actually listening. Getting this wrong cost four seconds on
every launch, which is more than everything else in the script put together.

**These are Windows PowerShell 5.1 compatible** — no ternary, `??` or `?.`. Keep them that way.
A function that shells out must keep the command's output off the pipeline (`| Out-Host`), or it
comes back as part of the function's return value.

There is no lint step, no formatter config, and no CI on either side. Match the surrounding code by
eye.

Platform: Windows, .NET 11, PowerShell is the primary shell (a Bash tool is also available). Node 24
and pnpm 10 (pinned in `ui/package.json`) for the frontend.

## Layout

```
src/Core      SudokuLib             the engine
src/Api       SudokuLib.Api         contracts + use cases over the engine
src/Api.Host  SudokuLib.Api.Host    ASP.NET Core minimal API
src/Cli       SudokuLib.Cli         the `multisudoku` command-line tool
src/Data      SudokuLib.Data        the puzzle store (SQLite + EF Core), importers, rating pass
                                    Api reads puzzles through it; nothing reads a puzzle off disk
src/Export    SudokuLib.Export      the Excel writer, the one export that needs a package
src/Engine    SudokuLib.Engine      the engine as a client calls it: recipe + strings in, JSON out
src/Wasm      SudokuLib.Wasm        src/Engine compiled to WebAssembly, plus a benchmark page.
                                    net11.0 like the rest; see its csproj and README
deploy/       Dockerfile, compose and the script that deploys the backend to a Pi
tests/…       SudokuLib.Tests, SudokuLib.Api.Tests, SudokuLib.Data.Tests,
                                    SudokuLib.Api.Host.Tests — the host started for real and
                                    answered over HTTP, which is the only place the gates are
                                    visible at all
ui/packages/shared   @multisudoku/shared   API client, wire types, SVG renderer
ui/apps/ui-builder   desktop authoring tool          (dev :5173)
ui/apps/ui-app       phone-sized player              (dev :5174)
ui/labs/cube         cube-lab: the 3D cube prototype (dev :5176). Labs are type-checked and
                                    tested with the apps but outside `pnpm build`; this one is a
                                    package the player imports, and ships as its #cube screen
```

**Namespaces stay under `SudokuLib`, not `MultiSudoku`** — `MultiSudoku` is a type name, and making
it a namespace segment too creates the classic C# resolution ambiguity. Do not "fix" this.

### Where things live

| I want to… | Go to |
| --- | --- |
| change the data model | `src/Core/{Cell,Partition,Sudoku,MultiSudoku,PencilMarks,Symbol,SymbolSet}.cs` |
| add or fix a solving technique | `src/Core/Strategies/<Level>/` |
| change how techniques are sequenced | `src/Core/Strategies/{MetaStrategy,HumanStrategy,StrategyBase,StrategyFactory}.cs` |
| change what a solve is worth, or a difficulty threshold | `src/Core/Strategies/SolveMetrics.cs`, then bump `Rating.CurrentMetricsVersion` — but *adding* a nullable metric needs no bump, and a bump means re-rating three million puzzles |
| ask a new question of a stored rating | `src/Api/Services/PuzzleLibrary.ToQuery` — and check whether the answer means anything for a solve that did not finish |
| touch the brute-force solver or the generator | `src/Core/SimpleMultiSolver.cs` |
| add a new puzzle shape | `src/Core/Build/ProxyBuilder.cs`, then register it in `src/Api/Services/GeometryCatalog.cs` — but a composition of standard grids is a row, not code: see below |
| change how a composed shape is built | `ProxyBuilder.BuildComposedMultiSudoku` |
| change what a composed shape may be | `src/Api/Services/GeometryEditor.cs`, **and** `ui/packages/shared/src/shapes.ts`, which says the same thing to the editor |
| change what may be done to a stored shape | `GeometryEditor.{ComposeAsync,UpdateAsync,DeleteAsync}` — all three go through `ComposedShapeAsync`, `CountPuzzlesAsync` and `RefuseATwinAsync` |
| change a geometry's short name, or add one | `src/Data/Seed/CatalogueSeed.cs` **and** `GeometryCatalog`'s constructor for the built-ins, `GeometryFactory.Abbreviate` for the derived fallback. Note the seed only writes those on insert now, so a change there does not reach an existing database |
| let a user rename a shape | `GeometryEditor.RenameAsync` — and read the "no such thing as a protected shape" note below before touching the seed or the catalogue |
| change what may be done to a built-in shape | nothing special: `CountPuzzlesAsync` is the only rule, in `GeometryEditor.{UpdateAsync,DeleteAsync}` |
| change what order a listing comes back in, or its default | `PuzzleSort`, `PuzzleRepository.{Order,PageByRatingAsync}`, `PuzzleLibrary.ParseSort`, and `PUZZLE_SORTS` in `ui/packages/shared/src/rating.ts` |
| change how a listing is paged, or what Load more does | `usePuzzlePages` in `ui/packages/shared/src/hooks.ts`, used by both libraries |
| change the shape editor | `ui/apps/ui-builder/src/ShapeEditor.tsx` |
| change how a puzzle is drawn | `ui/packages/shared/src/{layout.ts,components/SudokuGrid.tsx}` |
| change how a board is zoomed or panned | `ui/apps/ui-app/src/BoardZoom.tsx`, and `.boardzoom` in that app's `styles.css`. **`touch-action: none` on the frame is load-bearing**: without it the browser takes the pinch and zooms the page, which scales the pad and the actions out of reach — the bug the component exists for. One finger passes through to the grid so a tap still selects; two fingers pinch and pan. A hint's cells are brought into view through its `reveal` prop (`revealing` for where the view goes), measured off the cells' `data-cell-id` groups rather than the rings, which land from three times their size |
| change how a puzzle is printed | `ui/packages/shared/src/print.ts` — a hand-written one-page PDF, no library: `placeOnPage` for the size rule, `puzzlePdf` for what is drawn. Colours come from `printSymbolColors`, the light palette as literals, because a PDF has no stylesheet. The button is `printBoard` in each app's `App.tsx` |
| change the colour a symbol is drawn in | `ui/packages/shared/src/colors.ts` **and** the `--symbol-N` block in **both** stylesheets |
| change colour mode's switch, or the legend shown where there is no pad | `ui/apps/ui-app/src/ColorMode.tsx`. The choice is owned once, by `App`, and handed to the board, `Technique` and `Drill` — a second `useColorMode` anywhere would be a switch that only took effect after a reload |
| change how the grids of a multi-grid board are outlined | `gridOutlines` and `outlineStroke` in `ui/packages/shared/src/layout.ts`, shared by the screen and the PDF; the colours are `GRID_FALLBACKS` in `colors.ts` **and** the `--grid-N` block in **both** stylesheets. Where grids share a stretch of edge it is split into parallel stripes, one per grid, each on its own grid's side |
| add or change an endpoint | `src/Api.Host/Program.cs` for the route, `src/Api/Services/` for the work — and **choose a surface**: map it onto `anyone`, `player` or `admin`, never onto `app` directly. `src/Api.Host/Auth/Surfaces.cs` says what each means, and `tests/Api.Host.Tests/TestSurfaces.cs` fails if you forget or if a new write lands anywhere but the admin surface |
| change who may reach what, or how a request proves who it is | `src/Api.Host/Auth/` — `AuthOptions` for configuration and the startup refusals, `AccessVerifier` for the Cloudflare assertion, `Surfaces` for the gate, `CurrentPlayer` for what an endpoint sees |
| change how the deployment is configured | `deploy/.env.example` and the `ENV_KEPT` list in `pi.sh`, which is what stops a redeploy wiping the values that only exist on the Pi |
| change how stored puzzles are read | `src/Api/Services/PuzzleLibrary.cs` — the one read path, shared by the host and the CLI |
| change collections, saving, deleting or rating from the UI | `src/Api/Services/LibraryEditor.cs` — the write path behind the builder. Anything an importer owns is refused there, because the next import would undo it |
| change the tile the player's menus are built from — home, the shape lists, Learn, Practice, the techniques you know | `ui/apps/ui-app/src/Tile.tsx` and the `.tile` rules in that app's `styles.css`. A tile takes its colour from `--section` on whatever it sits in (`--home-record`, `--home-play`, `--home-improve`, set per home group and per screen), never from a prop. `ticked` puts a tick at its far end; `pressed` makes it a switch, which always shows the tick's ring so the name does not re-wrap as it is toggled |
| change what the player's home screen offers | `ui/apps/ui-app/src/Home.tsx` for the tiles, and `challenges.ts` for which collections each one draws from and how a date or a difficulty is spelled. The collections are matched by **name**, not by id — the store's ids are not derived from its names |
| add a screen to the player | a file beside `App.tsx`, plus a case in `renderScreen` there. It gets the shared header from `Chrome.tsx`, which carries the back button and the menu |
| change what a screen looks like over the background picture | `ui/apps/ui-app/src/styles.css`. The rule the whole app follows: **anything that has to be read sits on the card material**, because the scrim over the picture is light enough to leave its colours and is not a background colour. A section head is the one exception and wears a halo in `--bg` instead |
| change the display over a finished board | `ui/apps/ui-app/src/Fireworks.tsx`, mounted by `App.tsx` while `celebrating` is set. It draws nothing without a 2d context or under `prefers-reduced-motion`, which is what lets the tests run it |
| change the challenge flows, or the day and difficulty controls they share | `ui/apps/ui-app/src/{Daily,Series,Surprise}.tsx` and `Choosing.tsx`. **The weekly and the monthly challenge are the same screen**, `Series.tsx`, picked by the `WEEKLY` / `MONTHLY` record in `challenges.ts` — that record carries everything that differs, so a third dated series is a constant rather than a file. The daily and the **the weekly shapes and the surprise bags are not lists** — `weeklyChallenges` and `surpriseBags` in `challenges.ts` take every collection whose name begins "Weekly Challenge" or "Surprise" and call it by the rest of its name, both through `familyUnder`. Only the daily is still one named collection, via `findCollection` and the `DAILY` source. Weekly also works undated: no labels means no week strip, the whole collection's difficulties, and a random draw instead of a lookup, so the route is `weekly/<shape>` rather than `weekly/<day>/<shape>` and the screen tells the two apart by whether the segment is a date. Surprise describes each bag from the geometry of one puzzle in it rather than from a written-down blurb. **Every family is shown in alphabetical order** (`alphabetical`, by the name shown, numbers compared as numbers) and never in the store's order, which is by id — and an id keeps the family a collection was first made in, however it has been renamed since |
| add a dated series, or change how one spells its periods | a `Series` record in `ui/apps/ui-app/src/challenges.ts`, a case in `App.renderScreen`, a tile in `Home.tsx` and a glyph in `Icons.tsx`. **Mind the label spelling**: `LabelEditor.LabelFor` writes a day and a week as `2026-03-14` and a month as `2026 March`, so a month is not a date and does not sort as one — `GET /collections/{id}/labels` orders by the label string, which for months comes back December, November, October, September, April… The screen sorts by `Series.at`, the date the period starts, and filters the future the same way |
| stop a screen offering a puzzle somebody has already had | `?unsolvedBy=` and `?exclude=` on `/api/puzzles/random`, composed in `Program.cs` because they span both stores; `PuzzleQuery.ExcludePublicIds` is where the subtraction happens. The in-progress half comes from `openPuzzleIds` in `ui/apps/ui-app/src/saves.ts`, over the server's list of the player's games. `unsolvedBy` must be the caller or a friend — it reads somebody's solves |
| change how a game in progress is kept, or when it is written | `src/Data/Entities/SavedGame.cs` and `PlayerLibrary.{GetGamesAsync,GetGameAsync,SaveGameAsync,DeleteGameAsync}` on the server; `ui/apps/ui-app/src/saves.ts` (`createSaver`, `toSaveRequest`, `resumeGame`) and the save effect, `start`, `leave` and `restart` in `App.tsx`. Read *Players* first — the order of writes is load-bearing |
| change who may see whose solves, or how friends are made | `src/Api/Services/FriendLibrary.cs` and `src/Data/Entities/Friendship.cs`; the checks are `NotInYourCircle` and the `/friends` routes in `Program.cs`. The screens are `ui/apps/ui-app/src/Friends.tsx` (the list and the search; a friend's row leads to the central leaderboard's Solves tab) and the request tile in `Home.tsx` |
| change one puzzle's leaderboard | `PlayerLibrary.GetLeaderboardAsync` for the order (first-solve time, then hints, then checks), narrowed by `FriendLibrary.CircleOfAsync` in `Program.cs`; `ui/apps/ui-app/src/Leaderboard.tsx` for the sheet, offered on the board's status line once a solve is recorded or reviewed |
| change the central leaderboard — standings, points, stars, head to head, the list of the circle's solves | `ui/apps/ui-app/src/standings.ts` for every number (**the one definition of a point**: stars × difficulty × shape), `CentralLeaderboard.tsx` for the screen at `#leaderboard` and `#leaderboard/solves[/<who>]`. It is built from one request, `GET /players/{id}/circle/results` → `PlayerLibrary.GetCircleResultsAsync`, which adds names and `CollectionIds` so the families can be told apart by collection name. `compareSolves` must keep `GetLeaderboardAsync`'s order |
| change what the board says finishing is worth — the stars and points beside the difficulty | `ui/apps/ui-app/src/Stake.tsx` for the pill, fed by the `stake` block in `App.tsx`. **The figure is `pointsOf` from `standings.ts`, never a formula of its own**, so it cannot promise what the standings would not add up to. While playing it is this attempt's hint and check sets; once there is a solve on record — filed, reviewed, or played again from a review (`replaying`) — it is that solve's, because the record keeps the first. A solved puzzle reopened from a challenge screen is not looked up, and reads as a first go until it is finished. It needs `puzzle.id`, a player and the layout's shape, and shows nothing without them. The difficulty beside it is `.tag.rating`, the one tag on the line allowed to shrink, which is what keeps a phone's line from running off the edge |
| pick up the 3D 9x9x9 Sudoku cube | [docs/cube-plan.md](docs/cube-plan.md) — what was measured, how a cube's difficulty should be judged, the two open problems (generating random cubes, showing a cell's 36 peers) and the milestones. The experiment is `tools/cube-experiment`, deliberately outside `MultiSudoku.sln`; its README says how to run it |
| play the cube, or change the prototype | `ui/labs/cube` — milestone C1, a page with no backend (`pnpm --filter cube-lab dev`, :5176; **playtest with `pnpm --filter cube-lab play`**, the production build on :5177, since the development build costs two to three times as much per click), with the cube and a six-faced surface variant. **Its move finder (`src/model/moves.ts`) is a TypeScript copy of the engine's ten beginner and intermediate techniques**, names and scores included, because the engine has no cube kind and its hint does not list every move; keep the two in step or retire the copy at C2. `experiment.test.ts` holds it to the engine: a cube the experiment dug must rate as the engine rated it, technique counts included. **The eleventh, the sub-cube rule, is the lab's own and not in the engine**: it is what the *key-move* cubes are dug with (`dig.ts`), played with every single auto-filled (`autofill.ts`). The board's cells are a `CellLayer` of hand-kept SVG nodes and the lens is pure CSS, both for speed — read the README's *Keeping it quick* before turning either back into ordinary React. Its README says what is on screen and what was measured |
| play the cube in 3D, one colour at a time, or change that view | `ui/labs/cube/src/space/` — the lab's **Space view** at `#space` (`#cube/space` in the player), with a game of its own: the key-move cube in WebGL2, the whole cube and the selected sub-cube close up, showing one digit at a time and only as colour (never numbers in 3D), every single filled in waves. **Only single-digit moves are offered** (`SPACE_PASSES` in `analysis.ts`: the sub-cube rule and the two interactions), because that is all one colour can show. **Smoothness is the requirement and has rules**: the canvases draw on their own `requestAnimationFrame` loop and only when something moved, and React only hands them a board; the orientation and the hovered cell live in `ViewStore`, never in state; a stall's analysis runs in `analysis.worker.ts`; nothing is allocated per frame; nothing with `backdrop-filter` sits over a canvas. The README's *Kept smooth* has the measurements to compare a change against. **A sub-cube up close narrows the cube to what it sees** (`seenBy` in `scene.ts`: 189 cells, every peer of its 27), and -1 is a real selection — nothing close up, the whole cube — reached by a click on nothing, Escape or *Whole cube* |
| change how the cube lab sits in the player, or how it ships | it is a screen of the player, not a front end of its own: the *Cube Lab* tile in `Home.tsx` leads to `#cube` (`#cube/space` for the Space view), whose case in `App.renderScreen` lazy-loads the `cube-lab` package, so it ships in the player's build and nothing in the image or the host knows it exists. **Both places mount it through `CubeLab` in `ui/labs/cube/src/CubeLab.tsx`**, which puts it in a **shadow root** — the two stylesheets each style the whole page and share fifteen class names, so neither may reach the other — and in a React root of its own, without StrictMode. Code inside therefore reads a key's real target as `composedPath()[0]` and a colour with `getComputedStyle` on an element inside, never on `document.documentElement`; the lab's stylesheet says `:host` for the page. Theme and top-bar links come in through `src/frame.ts`, so the lab's toggle is the player's setting. The screen is wrapped in `data-sound="own"`, which keeps the player's button sounds and audio warm-up out of it. Its README's *In the player* says the rest |
| plan or pick up a competitive or cooperative feature | [docs/social-plan.md](docs/social-plan.md) — what is done, the principles every social feature keeps to, and the ideas not built yet (challenges, ask a friend, relay, streaks, feed) with a design sketch each |
| change a duel — the challenge, who may race on what, the countdown, the progress bars, the verdict, forfeiting, duel points | `src/Api/Services/{DuelLibrary,DuelHub}.cs` and `src/Data/Entities/Duel.cs` on the server, the `/players/{id}/duels` routes in `Program.cs`; `ui/apps/ui-app/src/duel.ts` (`useDuel`, `duelRecord`) for keeping in step, `DuelBoard.tsx` for the bars and the overlay, `PlayWith` in `Choosing.tsx` for the offer, the notices in `Home.tsx`, `DuelPoints` in `CentralLeaderboard.tsx`, and the `duelGame` branches in `App.tsx`. **Read *Duels* first** |
| change how two friends play one board together — the invitation, the split, who may write where, Undo, the shared clock, filing the solve | `src/Api/Services/{CoopLibrary,CoopHub}.cs` and `src/Data/Entities/CoopGame.cs` on the server, the `/players/{id}/coop` routes and `StreamAsync` in `Program.cs`; `ui/apps/ui-app/src/coop.ts` (`useCoop`) for keeping the board in step, `PlayTogether` in `Choosing.tsx` for the offer, the invitation in `Home.tsx`, the Together list in `Progress.tsx`, and the `coop` branches in `App.tsx`. **Read *Playing together* first** |
| change the solution path — every technique a puzzle's solve used, how often, easiest first | `ui/apps/ui-app/src/SolutionPath.tsx`, the screen at `#path/<id>`, which outranks the board like `learn`; it is opened from the difficulty tag on the board's status line (`RatingDoor` in `App.tsx`) and from a kept puzzle on the Scan screen. **The count is `Rating.StrategyApplications`, never `StrategyCounts`**, which counts changed cells: `MetaStrategy.CountApplications` counts a placing technique once per value and an eliminating one once per step. A rating from before the column existed — nearly all of them — or from an older catalogue, or no rating at all, is solved on the device by `solver.analyze`, in a worker of its own (`spawnEngine`) so that Hint and Check are not queued behind a cross puzzle's minute; leaving the page stops it. `TestAnAnalysisCountsWhatARatingStores` keeps the engine's count the store's |
| change how the help a solve had is phrased | `ui/apps/ui-app/src/help.ts` — one phrasing for the board, the history, the statistics and the leaderboard |
| change what "within reach" means, or what is ticked to say so | `ui/apps/ui-app/src/Techniques.tsx` for the list, `useKnownTechniques` in `preferences.ts` for the stored set, and `withinReach` in `App.tsx` for the comparison. **It reads `rating.strategyCounts` and solves nothing**, so it needs a puzzle fetched by id — a listing does not carry the counts. The set is keyed by technique **name**, against the usual slug rule, because that is how `Rating.StrategyCounts` is keyed |
| change a sound, or what makes one | `ui/apps/ui-app/src/sound.ts` — every sound is synthesised there, nothing is a file. **Buttons click by themselves**, through one capture-phase listener `App` installs on the document; a button with `aria-pressed` is taken for a switch and sounds like one, so a one-of-several choice that uses `aria-pressed` (the theme, the backgrounds, the player list) says `data-sound="click"`. A button whose sound depends on what pressing it did — a pad key, Erase, Check — says `data-sound="none"` and the code that knows calls `playSound`. A pad key needs that even though it acts on `pointerdown`: the browser's click follows. **A pad key has no hold** — it used to write a mark when held, which made every key wait for the release to know what it was; it now acts, and is heard, as it goes down. **A button sounds as it goes down under a mouse or a pen and on the click under a finger** — waiting for the release was the largest delay measured, but a touch going down is also how a scroll starts. **A sound is played from a take**, a recording of its voice made in the background when the audio device opens (`record`), never drawn on the live clock: Firefox hands a page's audio changes over only when the task ends — after React has redrawn the board — so an envelope pinned to the clock lost whatever fell inside the redraw, and the mark's 24 ms tick came and went with it. Change a sound in its voice; the takes follow. The first press opens the audio device (`warmUp`). **Nothing of this reaches inside `data-sound="own"`**, which marks something with sounds and an audio device of its own — the cube lab. Check's answer is fetched as the puzzle opens and kept (`answerFor` in `App.tsx`), so its verdict is played inside the click. Tests listen through `setSoundOutput` rather than a speaker |
| change a flash on the board — a value going in, a house completed, a check's verdict | `useFlashes` in `ui/apps/ui-app/src/flashes.ts` for the list and when each goes again, `place` and `check` in `App.tsx` for what sets one off, `BoardFlash`, `FLASH_MS` and `HOUSE_SWEEP_MS` in `shared/components/SudokuGrid.tsx` for how one is drawn and how long it lasts, and `.flash-*` with `--flash-*` in that app's `styles.css` for what it does in that time — the player's stylesheet only, since nothing else passes flashes, and without it a flash is drawn at no opacity. Which houses a move completed is `houses` and `completedHouses` in `layout.ts`; whether it put in the last copy of a symbol is `finishedSymbol` there, against `symbolQuota` (once a block), and that lights every copy as a `symbol` flash swept over its own reach (`SYMBOL_SWEEP_MS`) and sets the symbol's pad key back (`done` on `PadButton`). **A house is complete when it holds every symbol once, never when it is right**: lighting only the correct ones would be a check nobody pressed and nobody counted. The verdict flashes on exactly the terms its sound plays, the check the app makes on a full board included. In colour mode a cell's flash is a ring over the value rather than a tile under it, because a clue's patch hides anything beneath it. The timing is written on each element from `FLASH_MS` rather than kept in the stylesheet, so the timer that takes a flash away and the animation cannot disagree |
| add a setting about how the board *behaves* | `ui/apps/ui-app/src/preferences.ts` for the stored answer, a card in `Settings.tsx`, and the hook read in `App.tsx` — not `background.ts` or `theme.ts`, which are about how it looks and are stamped onto the document before first paint |
| change the background pictures, or add one | `scripts/make-backgrounds.py` and re-run it, then `BACKGROUNDS` in `ui/apps/ui-app/src/background.ts` **and** the inline script in that app's `index.html`, which stamps the choice before first paint the way the theme's does |
| ask what names a collection's puzzles carry, or what is available under one | `PuzzleLibrary.GetLabelsAsync`, mapped at `GET /api/collections/{id}/labels`. It is what every screen that offers a day and a difficulty is built from |
| fetch one entry of a dated series | `PuzzleFilter.label` — an exact match on `Puzzle.Label`, on the listing and the random route alike |
| change how an app says which backend it reached | `environment` on the `/health` endpoint in `Program.cs`, and `ui/packages/shared/src/backend.ts` for what is made of it. The badge is `HostTag` in `shared/components/`, worn by all four headers across the two apps, and its `.hosttag` rules and `--host-*` properties live in **both** stylesheets the way `.theme-toggle` does. The deployment pins `ASPNETCORE_ENVIRONMENT: Production` in `deploy/docker-compose.yml`, which is what makes anything else mean "somebody started this by hand" |
| change the sign-in screens, or what happens before the app renders | `ui/apps/ui-app/src/SignIn.tsx` and the identity block at the top of `App.tsx`. The two ways in are decided by `signIn` from `/api/health`, which `Program.cs` answers from `Auth:PlayerBypass` |
| change the scan lab, or how a grid is found in a picture | `ui/apps/ui-app/src/scan/` — `grid.ts` for finding the grid (threshold, labelling, outline, the line check), `homography.ts` for the projective map and its `matrix3d`, `scan.worker.ts` and `scanner.ts` for the worker, `ScanLab.tsx` for the screen at `#scan-lab`, which nothing links to. It is milestone M0 of [docs/ar-plan.md](docs/ar-plan.md); read that first. **Measure a change against the acceptance set, not only the drawn fixtures in `grid.test.ts`**: `Resources/scans/` (git-ignored, so it is this machine's alone) holds real photos with the truth typed in beside each, and *Run the set* in the lab scores the detector against them. The dev server serves and stores that folder at `/__scans` (`ui/apps/ui-app/scan-set.mjs`, dev only); a photo there is never overwritten. A frame is 640 px on its **long** side |
| change how a puzzle on paper is read from a photo — print, handwriting and pencil marks — or the Scan screen | `ui/apps/ui-app/src/scan/` again: `read.ts` runs steps 1–4 on a still (the grid found at 640, the cells read from a frame at 1280 through the same homography scaled up), `cells.ts` cuts each cell and keeps only the ink that reaches its middle, `digits.ts` is the network's forward pass over `digits.weights.json` — twenty classes: empty, printed 1–9, handwritten 1–9 and pencil marks, which read as nothing — `judge.ts` says what the clues amount to (clashes first, then `solver.countSolutions`) and then what the handwriting does (against the one answer when there is one, against the rules when there is not), and `Scan.tsx` is the screen at `#scan` (`#scan/debug` shows what the reader saw), a tile in the home screen's Play group. It is M1 of [docs/ar-plan.md](docs/ar-plan.md). **The weights are trained, not written**: `python scripts/fetch-emnist.py` once (EMNIST's handwriting, into `.run/emnist/`, needs pyarrow), then `python scripts/train-digits.py` draws newspaper puzzles with `scripts/make-scan-fixtures.py` — entries written with EMNIST, with European hands drawn as strokes (`EUROPEAN`), and with fonts — cuts their cells with `ui/apps/ui-app/scripts/extract-cells.ts` — the app's own `readBoard`, bundled by esbuild, so the network learns from exactly what it will be shown — trains in numpy and writes the weights; working files go in `.run/digits/`. So **a change to `cells.ts` or `read.ts` is a retrain**, and `read.test.ts` holds both the committed drawn fixtures and, where this machine has it, the acceptance set to the numbers measured then. **The acceptance set is never trained on**: it is the only measure of the reader on real paper |
| change how a scanned puzzle is kept, listed or played | `src/Api/Services/ScanLibrary.cs` and `src/Data/Entities/ScannedPuzzle.cs` (with `PlayerScan`) on the server, the `/players/{id}/scans` routes and the scan fallback on `GET /puzzles/{id}` in `Program.cs`, and `PlayerLibrary.FindPuzzleAsync`, which looks in the corpus, then the scans, then the copies of solved puzzles. On the client, the keeping and the Scanned list are in `ui/apps/ui-app/src/scan/Scan.tsx`. **The server decides what is kept**: it computes the id the way the corpus would, counts the solutions and rates the puzzle itself, and answers with the library's puzzle instead when the corpus already has it. Scans live in the user store because `pi.sh push-db` replaces the corpus. **Deleting** (`ScanLibrary.DeleteAsync`) takes the player's own row, their game in progress and restore point, and the puzzle itself only once no other player lists it or has a game of it; solves stay, through their `SolvedPuzzle` copy. **What was written on the paper** goes onto the board as the player's entries through the fourth argument of `start` in `App.tsx` (`paperBoard` in `saves.ts`), as one step on the undo stack; the Scan screen asks which board to keep when a game is already going (`hasProgress`). M2 and M3 of [docs/ar-plan.md](docs/ar-plan.md) |
| change the hint or the solution drawn on a scanned photo | `ui/apps/ui-app/src/scan/help.ts` for what is drawn (`drawHint`: the board's "more…" stage, with the engine's candidates pencilled into the empty cells the argument covers, since the paper's marks are not read; `answersToDraw`: answers only in cells blank on the paper, never over an entry), and the help block in `Scan.tsx` for asking and showing. It is drawn by `SudokuGrid` with `overlay`, which draws no backgrounds or lines and uses the **light palette whatever the theme** — paper is light — so a change to how the board draws a role reaches the photo too. *why?* puts the screen by in `Scan.tsx`'s module (`putBy`) and the next Scan takes it back once, because a scan, unlike the board, is not state above the routes. M4 of [docs/ar-plan.md](docs/ar-plan.md) |
| change how the camera is read live, or how the overlay follows the paper | `ui/apps/ui-app/src/scan/live.ts` — `LiveTracker` for what the frames agree on (corners kept in their first order, cells read only while steady, only the changed ones shown to the network, five votes a cell and three to decide, forgotten after fifteen frames with no grid) and `Follower` for where the drawing goes (a one-euro filter, then hold, then fade) — the `track` op in `scan.worker.ts`, `useCamera` in `scan/camera.ts` (shared with the scan lab), and the loop, Freeze and the live keeping rule in `Scan.tsx`. **A live reading is handed to the rest of the screen in a still's shape** (`liveReading`), so the verdict, keeping, the hint and the solution are one code path for both; keep it that way rather than growing a second screen. Live, a puzzle is kept only once every cell is decided *and* the clues have read the same for `KEEP_AFTER_MS`. M5 of [docs/ar-plan.md](docs/ar-plan.md) |
| change what the player app caches offline | `ui/apps/ui-app/public/sw.js` — and read the comment first: it does not cache `/api`, on purpose, because a cache is shared by everyone who uses the browser and those responses belong to one signed-in person. It does cache the solver, which is what makes a hint possible with no signal, and the scanner, which `keepScannerOffline` in `src/scan/offline.ts` fetches once an installed app is idle — the Scan chunk and the worker with the weights in it — since otherwise the first time they were fetched would be the first time somebody opened Scan |
| change how much a live frame may cost on a slow device | `FrameBudget` and `EFFORTS` in `ui/apps/ui-app/src/scan/live.ts`, asked by the camera loop in `Scan.tsx` and carried to the worker's `track` as `findSide`, `readSide` and `readCells`. **A rung is measured before it is added**: each was checked against the acceptance set for what it costs the reading, which is how 400 was kept out. The tracker and the page always see corners at `FIND_LONG_SIDE`'s scale, whatever a frame was found at, so a step between rungs moves nothing |
| change what the scan's verdict sounds like, or when it sounds | `toneOf` and the `heard` effect in `ui/apps/ui-app/src/scan/Scan.tsx` — Check's `success` and `fail` from `sound.ts`, once per board read, and live only once it has read the same for `KEEP_AFTER_MS` |
| change how an installed app finds out a deploy has happened | `ui/apps/ui-app/src/update.ts`, and the `versionFile` plugin in that app's `vite.config.ts` which emits `version.json`. **Not** the service worker's own update lifecycle: `sw.js` is a static file with no build stamp, so it is byte-identical in every deploy and the browser's check finds no change. Try it with `pnpm --filter ui-app build && pnpm --filter ui-app preview`, which is the only way to exercise anything that exists solely in a production build |
| change the app's icons | `scripts/make-icons.py`, then re-run it. They are drawn rather than committed as opaque binary |
| get somebody in when mail is not working | `multisudoku accounts code <id-or-email>` — makes a code and prints it, sending nothing. `multisudoku mail-test <address>` says what the provider actually answered. Both in `src/Cli/`; see deploy/README.md |
| change what a restore point keeps, or how going back to one works | `src/Data/Entities/RestorePoint.cs` and `PlayerLibrary.{GetRestorePointAsync,SaveRestorePointAsync}` on the server; `keepRestorePoint` and `restore` in `ui/apps/ui-app/src/App.tsx`, which shares the pad's last row with Erase. Restoring must stay a single `edit` so that Undo takes it back |
| change what is kept about a player, or how a solve is recorded | `src/Data/Entities/{Player,PlayerResult,SolvedPuzzle}.cs` and `src/Data/UserDbContext.cs`, then a migration for `UserDbContext`; the service is `src/Api/Services/PlayerLibrary.cs` and the client half is `ui/apps/ui-app/src/player.ts` with the recording effect in its `App.tsx` |
| change what a puzzle is called, or how it is shown | `Puzzle.Label` in `src/Data/Entities/Puzzle.cs` and `LibraryEditor.SetLabelAsync`; on the front end one rule in `ui/packages/shared/src/puzzles.ts`, used by every place that names a puzzle |
| change how puzzles are made in bulk at a difficulty | `src/Api/Services/GenerationRunner.cs`, and `ui/apps/ui-builder/src/GenerateRun.tsx` for the panel. Not `Build`, which tightens the one board in front of you |
| name or un-name a lot of puzzles at once | `src/Api/Services/LabelEditor.cs`, and `ui/apps/ui-builder/src/CollectionTools.tsx` for the panel. One at a time is still `LibraryEditor.SetLabelAsync` |
| move puzzles between collections | `src/Api/Services/MembershipEditor.cs`, and `ui/apps/ui-builder/src/MovePuzzles.tsx` for the form. It edits `CollectionPuzzle` and never `Puzzle` |
| make a long-running solve or search stoppable | thread the token to where the time actually goes, and measure it — `StrategyBase.Cancellation` for the human solve, `SimpleMultiSolver.RecursiveSolve` for the brute-force one. See below |
| change how a rating reaches a client | `src/Api/Services/PuzzleMapper.ToRating` — the one mapping, used by the listing, one puzzle and a save |
| change what crosses the wire | `src/Api/Contracts/` **and** `ui/packages/shared/src/types.ts` |
| add a CLI command | `src/Cli/Commands.cs`, plus a line in `Program.PrintUsage` |
| add a frontend test | a `*.test.ts(x)` beside the file; `pnpm test` from `ui/` |
| change a port, or how things are launched | `scripts/common.ps1` — but the UI ports must stay in step with `server.port` in each `vite.config.ts`, which sets `strictPort` |
| change what a technique highlights on its page | `src/Core/Strategies/<Level>/<Name>Strategy.cs` — the `Report(...)` call |
| change a technique's prose, slug or reference link | `src/Core/Strategies/Explain/TechniqueCatalogue.cs` |
| rename a technique | the name passed to its strategy's base constructor — **the only place a name lives**; the catalogue has no title of its own any more, because a second spelling is how the Learn page and the stored ratings came to disagree. A name is the key of `Rating.StrategyCounts` and part of `CatalogueHash`, so a rename also needs the pinned list in `TestTechniqueCatalogue`, a migration that re-keys the current ratings (`OneNamePerTechnique` is the model), and the hash and `alsoFires` names in `Resources/techniques/` brought in step |
| change how an explanation is drawn | `ui/packages/shared/src/components/SudokuGrid.tsx`, and `ui/apps/ui-app/src/stages.ts` for the three stages — shared by `ExampleViewer.tsx` and the practice board |
| regenerate the worked examples or the practice boards | `multisudoku mine-examples` → `Resources/techniques/examples.json` and `Resources/techniques/practice/<slug>.json`, one run for both |
| change what the player's Hint button reasons from, or what it says | `HintFinder` in `src/Core` (both the server's and the browser's hint), `HintRequestDto`/`HintDto` in `src/Api/Contracts/Puzzle.cs` **and** `types.ts`, `askHint` and `describeStatus` in `ui/apps/ui-app/src/App.tsx`, and `hintKey` in `player.ts` for how it is counted. See *Performance constraints* for why it reads the marks. **The hint carries its pattern** (`HintDto.Pattern`/`Note`, mirrored field for field by `EngineHint`), and "more…" on the status line draws it with `buildStages` from `stages.ts` — the Learn page's last stage, over the player's own marks. It is never asked for separately, so it is neither a request nor a hint key and costs no star |
| change how a move on a practice board is judged, or what a hint gives away | `TechniqueLibrary.{Check,Hint,Answer}` — and read *Practice boards* below first |
| change the practice screens | `ui/apps/ui-app/src/{Practice,Drill}.tsx`, and `practiceProgress.ts` for what is remembered and when the app offers to tick a technique as known |
| change the corpus schema | `src/Data/Entities/`, then `dotnet ef migrations add <Name> --project src/Data/SudokuLib.Data.csproj --context PuzzleDbContext` |
| change the user-store schema | the same, plus `--context UserDbContext --output-dir Migrations/User` — two contexts means every `dotnet ef` command has to say which |
| add a corpus to import | a `CorpusImporter` subclass in `src/Data/Import/`, then a line in `CorpusCatalogue` |
| change how generated puzzles are stored | `src/Data/PuzzleWriter.cs` |
| change how the backend is deployed | `deploy/` — see [deploy/README.md](deploy/README.md) |
| add a geometry to the store | `src/Data/Seed/CatalogueSeed.cs` **and** `src/Api/Services/GeometryCatalog.cs` |
| teach the store a new geometry kind | `ProxyBuilder.{BuildOfKind,CanBuild}` in `src/Core/Build/ProxyBuilder.cs` — the one list of kinds, which `GeometryFactory` and the browser's engine both read. `CanBuild` is what stops the rating pass skipping it; `GeometryFactory.Build` only adds reading the row's parameters |
| change what the browser's copy of the engine can do | `src/Engine/PuzzleEngine.cs` for the call, `src/Wasm/Exports.cs` for the export (one line), and `tests/Api.Tests/TestPuzzleEngine.cs`, which holds every answer to the server's. Then the op in `ui/apps/ui-app/src/engine/engine.ts` and a method on `Solver` in `solver.ts`, with its server fallback. **Read *Solving in the player* first** |
| change how the player's solver loads or talks to the page | `ui/apps/ui-app/public/solver-worker.js` (a plain file on purpose — see its header) and `src/engine/engine.ts`. **Never `self.onmessage` in that worker**: the .NET runtime then takes the worker for one of its own threads and never becomes ready, with no error |
| change how the engine is built, served or shipped | `Publish-Engine` in `scripts/common.ps1` (and `scripts/build-engine.ps1`), the Brotli and caching rules for `/engine/` in `src/Api.Host/FrontEnds.cs` (`TestFrontEnds` holds them), the `/engine/` rules in `sw.js`, and `build_engine` in `pi.sh` |
| find out where a human solve's time goes, technique by technique | `multisudoku strategy-bench` (`src/Cli/StrategyCommands.cs`); see *Performance constraints* for how to read it and for `--trace`, which a change to a technique's speed must leave unchanged |
| time the engine natively against WebAssembly | `.\scripts\wasm-bench.ps1` (`-Aot` for the ahead-of-time build), which publishes it, runs `multisudoku engine-bench` for the native figures and serves the page to the LAN for a phone to open |
| change what a hint reasons from, on the server and in the browser alike | `src/Core/HintFinder.cs`. `PuzzleService.Hint` and `PuzzleEngine.Hint` are both wrappers round it that only validate the request and find the solution |
| add small value types | `src/Core/POCOs/` |
| add export formats | `src/Core/{MultiSudokuSerializer,SudokuWriter}.cs`, or `src/Export/` for one that needs a package. **`src/Core` takes no package references**: it is compiled to WebAssembly too, and a dependency there is a download in every browser |

`src/Core/usings.cs` and `src/Api/usings.cs` hold global usings for every namespace in those
projects — that is why most files have no `using` block. Add new namespaces there rather than
per-file.

## Invariants — violating these breaks the engine

- **Strategies and solvers operate on `MultiSudoku`, never on a bare `Sudoku`.** Wrap a single grid
  with `sudoku.AsMultiSudoku()`. `ISolverStrategy.Apply` takes a `MultiSudoku` by contract.
- **A `Partition` holds exactly `SymbolSet.Count` cells.** The constructor enforces it; so does
  `Sudoku.CheckConsistency()`.
- **Symbol index 0 is always "None".** Pencil-mark arrays are `Count + 1` long with index 0 unused.
  Loops over candidates start at 1.
- **Cell and partition *names* are the identity used to wire geometry.** `ProxyBuilder` merges
  overlapping grids by name, `Extensions.GenerateIds` assigns ids by sorting names naturally, and
  the proxy `Equals` implementations match by name. Renaming a cell changes its id, which changes
  the serialized puzzle format *and* every id the API has already handed a client.
- **A cell's id, its index in the flat value string, and its id in the API's DTOs are the same
  number.** This is what lets a solve step name a cell with one integer. Anything that changes id
  assignment breaks stored puzzle files and the wire format together.
- **A cell may belong to several Sudokus.** Always pass the Sudoku as context when asking for
  geometry: `cell.Row(sudoku)`, `cell.Block(sudoku)`, `sudoku.GetFullIndex(cell)`. The
  no-context overloads return the *first* match and are only safe for single-grid puzzles.
- **`Cell.Value`'s setter has side effects** — it clears the cell's marks, clears that symbol from
  every peer, and invalidates partitions. Setting it back to `None` triggers a full
  `ResetAllPencilMarks()` on every owning Sudoku. Never bypass it by mutating pencil marks directly
  when you mean to place a value.
- **Lazy caches.** `Partition.SolutionState` / `SymbolCounts`, `Sudoku.SolutionState` and
  `MultiSudokuProxy.Topology` recompute only after being invalidated. If you add mutable state,
  invalidate it.
- **Evidence collection must not change a deduction.** `StrategyBase.Evidence` is null by default
  and a strategy reports through `Evidence?.Report(new PatternInstance(this) { … })`, so the whole
  argument — annotation lists included — is short-circuited when nobody is listening. Never let the
  premise be computed differently from the pattern actually used;
  `TestEvidence.TestCollectingEvidenceChangesNothing` pins it.
- **Attribute evidence per pattern instance, not per `Apply`.** `FullHouseStrategy` is re-entered by
  the base class and `UniqueRectangleType1Strategy` does not return after a hit, so one `Apply` can
  produce several instances. Mark `updated.Count` before the instance starts and slice from it:
  `Eliminations = [.. updated.Skip(mark)]`.
- **Where the target is part of the pattern, build the annotation before mutating.** Unique
  rectangle type 4, the hidden unique rectangle, BUG and the XY-chain all eliminate from a cell
  they are arguing about, and reading the premise afterwards reads a board that no longer shows it.
  Use `Report(instance, updated, mark)` for those.
- **Do not enumerate a lazy LINQ query while mutating the puzzle inside the loop.** `.ToList()`
  first. Setting a value changes `Empty` and clears peers' candidates, so a lazy `Where(c =>
  c.Empty)` will observe a different puzzle mid-iteration.

### Naming a puzzle

A puzzle's id is the first 16 characters of its content hash — the right identity, and unreadable.
`Puzzle.Label` is what a person calls it, and it is shown wherever the id would otherwise be.

**It is a separate column from `Puzzle.Name`, and that is load-bearing.** Name is the corpus's:
`CorpusImporter` writes whatever the source called the puzzle and the next import writes it again.
A user's name kept there would be undone by a re-import — the same argument that refuses a rename of
an importer's collection. Nothing but a person writes `Label`, so it may be set on an imported
puzzle as safely as on a hand-made one, and `SetLabelAsync` deliberately does *not* carry the
editable-collection guard that `DeletePuzzleAsync` does.

The label is **not** part of `PuzzleContentHash`, so naming a puzzle leaves it the same puzzle: the
same id, the same url, the same ratings, and the same row when the grid is saved again. Blank and
absent are normalised to the same thing, so a label of spaces cannot make a puzzle look unnamed
while still counting as named.

On the front end the rule lives once, in `puzzleTitle` — the label, else what the caller nominates
as the stand-in. The builder passes nothing and so falls back to the id; the player passes the
corpus name, because that is what it showed before labels existed and dropping to a hash there would
be a regression.

**Moving puzzles between collections is `MembershipEditor`, and the shape of it follows from
membership being many-to-many.** A collection is not a folder, so a move is two edits to
`CollectionPuzzle` — add the target's row, drop the source's — and *no* edit to `Puzzle`: the id,
url, label and ratings are the same wherever it ends up. Copying is the first half on its own and is
a real operation rather than a lesser one, because the puzzle really is in both places and really is
the same puzzle. The asymmetry to keep: **the target must be editable and the source must be too,
but only for a move.** A row taken out of an importer's collection would be put straight back by the
next import — the same argument that refuses a rename of one — so out of a corpus the only thing on
offer is a copy, and both the service and the form say so rather than offering a move that quietly
comes undone a week later. Ids are matched inside the source only, and a named id that is not there
is a `KeyNotFoundException` rather than a silent skip. **The builder only ever sends ids** — rows
are ticked and `Move selected` files them — so the `Matching` half of the request has no caller in
the UI; it is there because refiling a whole collection is an operation the ids path cannot express
without loading every row first, and the tests cover it.

**Naming a lot of them at once is `LabelEditor`, and its two halves are deliberately scoped
differently.** `ApplySeriesAsync` takes a whole collection and touches only the puzzles with no name,
writing a run of dates from a start date — filling gaps, never renumbering, because a name somebody
typed is not a slot in a series and a series with the listing's filter cut through it would number a
collection in a way nothing afterwards could read. **A date is spent on one puzzle of each
difficulty rather than on one puzzle**, which is what a day of a puzzle set is: the same date at
beginner, intermediate, advanced and expert, so whoever opens it picks how hard a time they want. So
a hundred puzzles evenly spread over four levels is twenty-five dates, not a hundred; a level with
fewer than the others runs out and the later dates simply carry one fewer; and the puzzles nothing
has rated are a queue of their own, because leaving them out would name most of a collection and
silently skip the rest. Within a level the order is the stored one, which is creation order. `ClearAsync` takes the filter
the listing is showing, because undoing a naming is a correction and what you can see is what you
meant. Both refuse past `LabelEditor.MaxBulk`: the collections an importer owns have three million
rows in them, and a finger slip on the collection list would otherwise be an eight-thousand-year run
of dates with no undo. The dates are formatted with `CultureInfo.InvariantCulture` — a stored label
whose month is in whatever language the server was set to is a label nobody else can read.

`Puzzle.CreatedAt` has always been set by `PuzzleRepository.UpsertAsync`; what was missing was that
nothing carried it to a client. It is the age of the *row*, not of the puzzle — an imported corpus
shares one timestamp.

### Players

`Player` and `PlayerResult` are the first half of multiplayer. The split that matters:

- **What somebody has entered is a row too, and only theirs.** The board, the marks, the undo stack
  (last 20 steps), the clock and the help so far are a `SavedGame`, one per (player, puzzle), so a
  game started on the phone carries on on the laptop. They used to be `localStorage`;
  `adoptLocalGames` in `saves.ts` hands a browser's old games to the player once and forgets them
  there. **First-person on read as well as write** (`NotYourOwn`), friendship included — a
  half-finished grid is nobody else's business. `RecordSolveAsync` deletes the game in the same write
  that files the solve. Nobody (the household "Nobody") has no games: there is nobody to keep one for.
- **The writes go through one queue** (`createSaver` in `saves.ts`): a save goes out
  `SAVE_DELAY_MS` after the last change, at once when the clock stops, with `keepalive` on
  `pagehide`, and **only one request is ever in flight** — two racing would let an older board land
  after a newer one. Restart's delete goes through the same queue, and finishing cancels what is
  waiting and waits for what is out *before* filing the solve, or a late save would bring back the
  game the record just threw away. `start` fetches the saved game *before* the board appears; a
  board that showed empty and filled in later could be typed into in between, and the next save
  would write that over the game.
- **Except a board put aside on purpose.** Save point keeps the board — values and every mark — as
  a `RestorePoint` row, one per (player, puzzle), keyed by the pair so that saving again replaces
  it. It is a separate row from the game in progress because the player asked for *this* board, and
  Restore goes back to it however far the game has moved on. It stays first-person on **read as well
  as write** (`NotYourOwn` in `Program.cs`), unlike a result, and `RecordSolveAsync` deletes it in the
  same write that files the solve.
  **Restoring is one `edit` in the player, so it goes on the undo stack** and Undo straight after
  brings back the board it replaced. Only the board moves: the clock, the hint set and
  `marksFilled` are left alone, because going back does not give back the time or the help spent.
- **What somebody has achieved is a row.** Clearing site data should not lose a year of solves, and
  one person on a phone and a laptop is one person.
- **And the row is in the other file.** `Player`, `PlayerResult`, `SolvedPuzzle`, `RestorePoint`,
  `SavedGame` and `Friendship` are the player half of `UserDbContext`, kept apart from the corpus because the corpus is replaced
  from here and a record of solves cannot be made again. See the store notes above for what that
  costs.
- **And it takes the grid with it.** A result names its puzzle by content hash and nothing else, so
  on its own it says *that* a puzzle was solved and nothing about what it was. `SolvedPuzzle` is the
  copy — shape, clues and the label it was finished under — written by `RecordSolveAsync` beside the
  record. That is what makes deleting a puzzle in the builder cost the library a row and the player
  nothing: `GetResultsAsync` reports such a result with `InStore` false and hands back the clues, and
  the player lays the board out from those instead of asking for a puzzle that is not there.
  `RememberSolvedPuzzlesAsync`, called once at start, catches up solves recorded before the copies
  existed — while the corpus still has the puzzle, which is the only moment it can.


One row per (player, puzzle), not one per attempt, and **the row holds the first solve**. A later
solve moves `Solves` and `LastSolvedAt` and nothing else — however fast it was — because a second run
at a grid somebody already knows is quicker for reasons that say nothing about them, and the first
run is the only one two players can be compared on. It used to hold the best solve; rows written then
keep what they had, since a first run cannot be told from a best one after the fact. `FirstSolvedAt`
is the date of the run the row describes. The old `BestAt` column was renamed to `LastSolvedAt`
rather than dropped, so it carried its dates across.

**`HintsUsed` counts distinct hints.** Pressing Hint twice without touching the board returns the
identical step, so counting presses would measure the finger rather than the help. Only the client
can tell the difference — the server answers both identically — so the client keeps the set, keyed
by technique plus cells plus symbols (`hintKey`), and sends its size. The set is saved with the
game, and asking for a hint therefore counts as having *started* one: without that, leaving after a
hint and coming back would file the solve as having needed no help.

**`Checks` counts distinct boards checked**, by the same argument: pressing Check twice on the same
values is asking the same question twice. The client keeps the set, keyed by `checkKey` (a hash of
the values — a check never looks at the marks), saves it with the game and sends its size. Two
checks are not counted: the one the app makes by itself when the last cell goes in (`check(false)`),
and one of a board with nothing entered beyond the clues, which tells nobody anything.

**`MarksFilled` is a flag, not a count.** Fill marks is offered only on a grid with no marks
at all and goes the moment there is one, so it can be taken once per solve. It is set by any
app-driven fill, the keyboard shortcut included and not only the button — a flag the shortcut could
sidestep would be a record that quietly lied — and it does not go back to false when the fill is
undone, because what is recorded is the help that was had rather than the help still on the board at
the end. Like the hint set it is saved with the game, so leaving the puzzle and coming back does not
file the solve as unassisted.

A puzzle is only recorded when the board is **full and right**, checked against the stored solution
rather than against `SolutionState` — which reports consistency, and a consistent board can still be
on the way to a contradiction. `PuzzleDto.Id` exists so an opened puzzle can say which puzzle it is;
a puzzle built from a value string has none and cannot be recorded.

**A player signs in now, and the API refuses strangers.** Every endpoint under `/api` belongs to one
of three surfaces — public, player, admin — and which group it was mapped onto in `Program.cs` is
what protects it; see `src/Api.Host/Auth/Surfaces.cs`. An endpoint under `/api` carrying no surface
is refused at runtime, and `tests/Api.Host.Tests` fails on one. **Recording a solve is first-person:**
the route id no longer decides whose result it is, the session does, and a route that disagrees is a
403.

**The central leaderboard ranks across puzzles without the clock.** Points are stars (three, less one
for checking and one for hints; filled marks cost nothing) times the puzzle's difficulty value on a
9x9 (3, 6, 12, 24; machine counts as expert, unrated as 3) times its shape's value — one per grid, so
a 5-cross counts five, and per grid ⅔ for a 6x6, 4⁄3 for a 12x12, 2 for a 16x16 and side ÷ 9 for any
size not named. Computed in `standings.ts` over the circle's results, with the shapes from
`GET /geometries`; a shape that list no longer has counts as one 9x9. Time is only compared on the
same puzzle — head to head and the per-puzzle board — because times across different puzzles say
nothing about the people. The ideas not built yet, and the principles they
keep to, are in [docs/social-plan.md](docs/social-plan.md).

**Solves are visible to their player and to that player's friends, and to nobody else.** A
`Friendship` is one row per unordered pair (`PlayerA` < `PlayerB` ordinally), pending until the one
who did not ask accepts — asking back *is* accepting. Saying no in any form (decline, withdraw,
unfriend) deletes the row; there is no rejected state. `FriendLibrary.CanSeeAsync` guards
`/players/{id}/results`, `/players/{id}` and `?unsolvedBy=`; `CircleOfAsync` narrows the
leaderboard and the roster. `/players` returns everybody only on a host started with
`Auth:PlayerBypass`, where the roster *is* the way in; elsewhere it is the caller's circle. The
friend search (`SearchAsync`) matches part of a name, or a **whole** address only — part of one
would let anybody read addresses a letter at a time — and answers with names, never addresses.

**A player signs in with an address and a one-time code**, and the session is an HttpOnly cookie the
app never sees the inside of. `SignIn.tsx` is the two screens; `App.tsx` asks `/api/health` which way
in this installation has before rendering anything, because a 401 is also what an expired session
looks like and the two want opposite screens.

`chosenPlayer()` survives as the household path: the client sends the chosen id as `X-Player`, and
only a host started with `Auth:PlayerBypass` accepts it — which `run_player_local.ps1` does and which
the deployment refuses to start with. A request with no header is let through as nobody, so the
roster can be read in order to choose from it.

### Solving in the player

The player solves on the device it runs on. The engine — `src/Core`, wrapped by `src/Engine` and
compiled to WebAssembly by `src/Wasm` — runs in a worker (`public/solver-worker.js`) and answers the
three questions the player has: the answer behind Check and the finish (`answerFor`), the candidates
behind Fill marks, and the next hint. `solver` in `ui/apps/ui-app/src/engine/` is the only way
`App.tsx` asks any of them. Five rules:

- **The answers are the server's, to the byte.** The browser runs the server's code, the hint
  through the same `HintFinder`, and returns the server's JSON. `TestPuzzleEngine` plays a puzzle
  hint by hint against both. A change to how a hint is found goes in `src/Core` and reaches both;
  never fork it in `src/Engine`.
- **The server is the fallback, never the second opinion.** Until the runtime has loaded — or if it
  never does, or a call throws — `solver` asks the API exactly as before. Nothing waits for the
  engine, and nothing a client records depends on which one answered.
- **A shape reaches the engine as its recipe**, `GeometryDto.Recipe`, never as an id: the browser has
  no catalogue. `TestEveryRecipeRebuildsTheGeometryItDescribes` is what keeps a recipe naming the
  same cells, ids included, as the id does — a grid numbered past nine included.
- **The builder does not use it.** It runs on a desktop against the native host, where analysis and
  generation are several times faster than any browser gets (`src/Wasm/README.md` has the figures).
  The server keeps every solving endpoint for it and for the fallback.
- **What deliberately stays on the server:** checking a practice board (the answer is withheld from
  the client there), the answer of a game played together (solved once when it is made), and
  recording a solve, which compares against the stored solution and solves nothing.

The engine is build output in `public/engine/`, git-ignored. The player launchers build an
interpreted one when the sources have changed (seconds); `pi.sh deploy` builds the ahead-of-time one
here and ships it inside the archive, because that compile needs the wasm-tools workload and minutes
of every core, which the shared Pi should not spend. **That makes deploying need this machine, or
one with the workload**, and a deploy refuses while the engine's sources have uncommitted changes —
the solver is built from the working tree and everything else from HEAD. `--no-engine` ships
without it. The host sends the engine's Brotli copies and keeps its fingerprinted files for a year;
`dotnet.js`, which names them, is never kept.

**Everything targets net11.0**, set once in `Directory.Build.props`, and the Docker image builds and
runs on the matching 11.0 images — move the two together. The WebAssembly shell used to be the only
project on 10 because .NET 8's browser runtime cannot load a type the C# compiler emits for
one-element collection expressions; that reason is gone now that the libraries moved with it.
The AOT engine a deploy ships needs the wasm-tools workload **for the SDK in use**, so a new major
SDK means installing it again (`dotnet workload install wasm-tools`, elevated).

### Playing together

A multi-grid puzzle with an **even number of grids** can be split between two friends: "Invite
friend" on the weekly, monthly and surprise difficulty screens (`PlayTogether` in `Choosing.tsx`)
makes the game when a difficulty is tapped, and the friend joins from a notice on their home screen.
Every game together is listed there (`describeTogether` in `Home.tsx`), invitations first. The grids
are split at random, half each, when the game is made, and never change. Nine rules hold it
together:

- **The board is the server's.** A `CoopGame` row in the user store holds the values, the marks, the
  help and the clock, and every move is applied there and handed on — `CoopLibrary` does the work,
  `CoopHub` (a singleton) holds the streams and the per-game gate that puts writes in a line. It is
  in memory because there is one host; a second instance would need it moved.
- **A cell may be changed by a player when any grid it is in is theirs.** So the blocks where a
  grid of each overlap are where both write, and an overlap of two of one player's grids is theirs
  alone. The client offers only those cells (`editableCells` in `coop.ts`); `MoveAsync` refuses
  anything else with a 409, and a refused move changes nothing. A placement's auto-cleared marks
  are filtered the same way, so it never rubs marks out of the other player's half.
- **A move is cells, not an intent**: the cells it changed, as each should now stand. The board's
  rules stay in `board.ts` on the client, where the auto-clear setting is; the server only decides
  whether the player may touch those cells. Last write wins per cell.
- **Every event bumps `Version` — moves, help, somebody arriving or leaving.** That is what lets the
  client put the stream and the replies to its own requests into one order: `receive` in `coop.ts`
  applies only the next version, drops one already seen, holds one that came early, and starts over
  from a snapshot. The player's own moves are drawn on top of the server's board until the board
  catches up with the version each was answered with — which is why a move answered with no change
  must still prune, and does.
- **Undo is per player and the server's.** Each move goes on its maker's stack (last 20) as the
  cells with what they held before and after; undoing puts a cell back only while it still holds
  what that move left. A cell the other player has written over since is theirs and is skipped —
  that is the whole of "Undo never undoes the other player", and `TestUndoNeverTakesBackTheOtherPlayersMove`
  pins it. It waits for the server's answer rather than guessing it.
- **The clock is the game's and runs while either player is watching.** Watching is having the event
  stream open, and the client opens it only while the page is in view — the same rule `useStopwatch`
  keeps for a board of your own. The reading is folded into the row on every write.
- **Finishing is the server's.** The answer is solved once, when the game is made, and kept in the
  row. The move that makes the board equal it calls `PlayerLibrary.RecordTogetherAsync`, which files
  the whole solve for both — same time, same help, same points — with `PlayerResult.Collaborative`
  set, and deletes the game, in one write. The first-solve rule still holds: somebody who had solved
  the puzzle alone keeps that record. The client never calls `recordSolve` on a shared board.
- **No restore points, and no Restart.** Going back to a board one player put aside would put it back
  over the other's work. Restart becomes **Clear**, which empties the cells that are this player's
  alone (`ownCells`) as one undoable move, and leaves the shared blocks, the clock and the help be.
- **Leaving takes one player out, not the game.** `LeaveAsync` (declining, withdrawing, walking
  away from Progress & History) sets `HostLeftAt` or `GuestLeftAt`; the other carries on, and is
  told through `CoopStatusDto.Left`. Whoever left rejoins with `JoinAsync` — the same `PUT` that
  says yes to an invitation, which the client sends whenever it opens a game it is not playing
  (`togetherState`) — with no new invitation. While out, their moves, undo and help are refused,
  so a board left open on another device cannot write behind their back. Only the second to leave
  deletes the row, and that is the one `ended` event. The two columns came in their own migration,
  `CoopGameLeaving`, after `CoopGames` had already been applied to a store; do not fold them back
  in.

The stream is **server-sent events read through `fetch`** (`ApiClient.followCoop`), because an
`EventSource` cannot send the `X-Player` header the household path depends on. `StreamAsync` in
`Program.cs` sends a comment every 20 seconds, because Cloudflare closes a proxied connection that
has been quiet for a hundred, and links `ApplicationStopping` so a shutdown does not wait for every
open board. `WatchAsync` detaches the row it read: the stream's request — and its `DbContext` —
lives for as long as somebody watches, and a tracked entity would come back stale when they stop.
The home screen polls the list of games every twenty seconds for invitations rather than holding a
second stream open on every phone.

Wherever a solve's help is shown, a collaborative one says " · together" (`describeHelpShort`).
Head to head leaves out any puzzle either side solved together, and the Solves tab marks no winner
between two identical solves: two people's time is not one person's, and the same solve twice is
not a contest.

### Duels

Two friends race on one puzzle, each on a board of their own, each seeing how far the other has got.
"Challenge a friend" sits above the difficulties of every challenge screen (`PlayWith`), and the one
challenged accepts from a notice on their home screen. Seven rules:

- **Only a puzzle neither has touched.** A solve on record, a saved game, a game together, or an
  earlier duel that was raced — for either player — and the duel is refused when it is asked for
  (409, with the reason) and called off (`aborted`, with a `Note`) when it is accepted.
  `DuelLibrary.TouchedAsync` is the one list.
- **The verdict is the server's.** Each player reports their own board (`ReportAsync`, through a
  single-flight queue in `useDuel`); the server keeps how many cells each has filled and the first
  board equal to the answer wins, under the duel's gate so two at once are still judged in an
  order. The answer is worked out when the duel is made and never sent.
- **The bars count filled cells, right or wrong.** A bar that only grew for correct cells would be a
  Check on every key. For the same reason a full board that is wrong says so without naming the
  cells. The other player's bar flashes every time it moves.
- **No Check, no Hint, no restore point, and no saved game.** The board is `session` as usual —
  its own undo, Fill marks still offered — but nothing of it is written to the player's games.
- **The start is relative.** The server sends `startsInMs`, not a time, and the client anchors the
  count to its own clock as it arrives, so two devices whose clocks disagree still start together.
  The board is covered until then, and the server takes no report earlier than
  `DuelLibrary.EarlyAllowance` before the start. The clock is the race's and does not pause.
- **Leaving is forfeiting**, once the duel is accepted — the back button asks first, and closing the
  page sends it with `keepalive`. Before that, leaving is declining or withdrawing, and nobody wins.
  A stream dropping is not leaving.
- **Over is not shut.** Whoever lost can put the verdict away and finish; their reports still move
  their bar and their solve is filed like any other. A duel row is kept for good: the ones a player
  won are their duel points, shown on the leaderboard by `duelRecord`.

### Scanning

A sudoku on paper read through the camera — a still, or live — judged, and kept as a puzzle like any
other. The plan, its milestones and every measurement are [docs/ar-plan.md](docs/ar-plan.md); these
are the rules the code keeps to:

- **The picture never leaves the device.** Every frame is read in a worker; no endpoint takes an
  image. What leaves, once, is the 81 characters of a puzzle being kept.
- **The answers are the engine's.** Reading is the scanner's; judging is `solver` — the count of
  solutions, the answer, the hint — so a verdict on paper means what Check means on screen. Count
  through `countSolutions`, never a solve asked for two.
- **The reading is always on show.** Every digit read is drawn on its own cell, a doubtful one
  amber across the whole cell, and any cell can be corrected by a tap. A verdict without the reading
  is one nobody can trust. It is heard and announced too (`toneOf`, the status region), not only a
  colour on the paper.
- **The clues are the puzzle.** A scan is kept once its printed digits make a proper puzzle and none
  of them is in doubt; a doubtful entry or pencil mark does not hold it up. Frozen, a live cell whose
  votes never settled stops counting as a possible clue — no more votes are coming — and *Keep it as
  read* confirms the amber clues at once, offered only when they already make a proper puzzle and
  the picture is still (a photo, or frozen). The server decides again
  for itself — counts, rates, and answers with the library's puzzle when the corpus has it.
- **A live reading is handed on in a still's shape**, so the verdict, keeping and the help are one
  code path for both.
- **The reader is trained, and measured on what it was not trained on.** A change to `cells.ts` or
  `read.ts` is a retrain; the acceptance set in `Resources/scans/` is never trained on, and a
  threshold or a budget rung is moved only after it has been run against it.
- **9x9 only, and said so.** A grid that is not one is reported, not misread.

### Ordering a listing

The default is `PuzzleSort.Label`: the puzzles somebody has named, in name order, then everything
else in insertion order. **Unlabelled last is what makes that change safe** — a collection nobody
has named anything in comes back in exactly the order it did when `Id` was the default, which is
what `TestNothingAskedForIsInsertionOrderWhileNothingIsNamed` pins.

Three traps live here, and all three were hit while writing it:

- **The default must not cost the fast path.** `PageOfCollectionAsync` pages a collection off its
  membership index, in puzzle-id order, and it is the difference between 0.29 s and 2.0 s on the
  3.1-million-row players-forum set. It still serves the default whenever *that collection* has
  nothing labelled in it. The probe is `AnyLabelledAsync`, written from the puzzle side so it drives
  the partial index on `Label` — written from the membership side it would be the per-row existence
  check the whole design exists to avoid. A store-wide probe is not enough: one named puzzle
  anywhere would take the fast path away from every corpus.
- **`Rating.Level` is stored as a string.** `ORDER BY Level` is therefore alphabetical — advanced,
  beginner, expert, intermediate — which reads like a difficulty and is not one. `PuzzleSort.
  Difficulty` projects a rank in the query instead. It has to be *projected*, not computed in a
  helper: a method call is not something EF can turn into SQL.
- **SQLite cannot `ORDER BY` a `DateTimeOffset`.** EF throws rather than sorting wrongly.
  `PuzzleSort.Created` therefore orders by the surrogate key, which is the same order because
  `CreatedAt` is stamped as the row is written. That stops being true the day an importer preserves
  a corpus's own dates, and then it needs a sortable column rather than a proxy.

A listing with **no collection filter** does not get the fast path and sorts the whole table:
1.3 s against 0.08 s for `sort=id`. Neither UI asks for one — both always scope to a collection —
so it is left as it is rather than paid for with a two-phase pager.

`Difficulty` counts as a **cost** ordering because it breaks ties on the total, so it only reaches
the solves that finished and is refused alongside `difficulty=machine`, like the other costs.

### Topology

`ProxyBuilder` owns layout, because it is the only thing that knows the geometry. Two pieces:

- `SudokuProxy.Topology` — each cell's 0-based `(row, col)` *within that grid*, keyed by
  `CellProxy` **reference**, not by name. Merging replaces a cell object while keeping its slot, so
  `MergePartitions` moves the entry across to the surviving cell.
- `MultiSudokuProxy.SetOrigin(grid, origin)` — where each grid sits in the shared space.

`MultiSudokuProxy.Topology` composes them, keyed by cell name, and **verifies** that grids sharing a
cell place it at the same coordinate; a disagreement throws. `HasTopology` is false for a
hand-assembled proxy, and `MultiSudoku.CreateProxy()` only sets an origin when there is a single
grid — a regenerated multi-grid proxy is honestly layout-blind rather than wrong.

**Topology is not part of proxy equality.** `SimpleMultiSolver`'s structure guard compares proxies;
adding layout to `Equals` would break it.

### Composed shapes

`BuildComposedMultiSudoku(blockSize, origins)` places *N* standard grids in one space and shares
the cells they overlap in. Two rules are load-bearing:

- **An origin is a whole number of blocks from the corner.** A block is `blockSize.Row` cells tall
  and `blockSize.Col` wide, so a grid nudged by one cell leaves a shared cell inside two different
  block partitions — and `CellLayoutDto.BlockId`, which is what a renderer draws block borders
  from, is one block per cell. `CheckOrigins` refuses it. Do not relax this to allow "any overlap".
- **Partitions that end up holding the same cells are collapsed into one object.** Two grids
  sharing a block each brought a block partition to it; leaving both states the constraint twice,
  which is one deduction reported as two and one more house for every strategy to walk.
  `MergeIdenticalPartitions` does it, and it is what makes a composition of grids sharing a corner
  the structure `MergePartitions` builds by hand for the cross —
  `TestComposedBuild.TestComposingAtTheCrossOriginsRebuildsTheCross` pins that they agree.

The rules a *shape* has to satisfy to be stored (how many grids, whether they all touch) live in
`GeometryEditor` and are mirrored in `ui/packages/shared/src/shapes.ts` so the editor can answer
while a grid is still under the cursor. Keep the two saying the same thing; the server is the one
that decides.

A composed geometry exists only as a row, so anything walking the store has to be able to
materialise one: `ProxyBuilder.CanBuild` (asked by `GeometryFactory.CanBuild` for a row) is the
single answer to "can this build draw it?", and
a second list of kinds elsewhere is how puzzles of a new kind get silently skipped.

### What a solve that did not finish is worth

Every score in `SolveMetrics` except `CellsLeft` is a sum or a maximum over the deductions that
happened. On a solve that stopped they therefore say how far the catalogue got, not how hard the
puzzle was — and say it backwards: the bundled corpora hold an unfinished cross puzzle two cells
from the end totalling 17 335, and two unfinished SE-11.90 9x9s totalling 500 each.

So: **never rank, filter or threshold an unsolved rating by its scores.** `Rating.Solved` is the
bit that says the numbers describe a prefix, `CellsLeft` is the one measure that orders such solves,
and `PuzzleLibrary.ToQuery` is where both are enforced — a cost, asked as a `MinTotalScore` bound or
as a `PuzzleSort` key, implies `Solved = true`, and a cost asked of `machine` is refused rather than
answered. `PuzzleSort.CellsLeft` is the one key exempt from that, because it is the one that works
on them.

A sort over a rating also narrows the listing to the puzzles that have one, `CountAsync` included —
a page of five hundred out of "three million" would be a lie about the listing. It is paged from
`Rating` and joined to the filtered puzzles rather than the other way round, for the same reason
a collection is paged from its memberships: 95 ms against a 3.1-million-row collection instead of
three million existence checks.

Adding a large constant for being unsolved was considered and is wrong: it would have to exceed the
dearest finished solve (13 961 today, and growing with every geometry) to keep one ordering, it
would keep the inversion inside the unsolved band, and it would poison `Effort`, which divides that
total by a deduction count that is often 1.

### Practice boards

A practice board is a position where one technique applies as the next move, with the candidates
handed to the player as their own pencil marks. Their move is the technique's — rub out a candidate
it removes, or place the value it gives — and they are told whether they found it. Twenty per
technique, mined in the same run as the worked examples. Five rules hold it together:

- **The answer stays on the server.** `GET /techniques/{slug}/practice` serves `PracticeBoardDto`,
  which has no solution, no pattern and no conclusion; a move goes to `…/check` and comes back
  `Spotted` with the pattern that makes it, `NotThis`, or `Wrong`. The worked examples are the
  opposite bargain — shown with their answer — which is why the two are never the same positions:
  the selector picks examples and practice boards from one spread, examples first, and
  `TestNoBoardIsOneOfThePagesWorkedExamples` holds it.
- **A board accepts every instance of the technique on it, not the one the miner followed.**
  `ExampleMiner.Firings` applies the technique once and keeps what it reports — but most techniques
  report one pattern per pass and the base class goes round again, so every instance after the first
  was found on a board the earlier ones had changed. One is kept only when nothing changed before it
  touches the cells, houses and link-houses its argument rests on; a placement counts as touching
  every house it sits in. Conservative on purpose: a dropped instance is a true find answered with
  "not this one", a kept one that should not have been is a pattern drawn over a board that does not
  show it.
- **Ids are content hashes** of the board and its conclusion, so a player's progress survives a
  re-mine that finds the same position again. Progress is kept in the browser
  (`practiceProgress.ts`), per board, as the best of `spotted` / `helped` / `shown`.
- **A hint is part of the answer and is priced as one.** Any hint makes the board count as found
  with help, and only unaided finds count towards `SPOTS_TO_KNOW`, the point at which the board
  offers to tick the technique as known — which feeds "within reach", a promise about whole puzzles.
  The offer only ever appears on a finished board.
- **No two boards of a technique are the same picture**, worked examples included: one per source
  puzzle, and no two whose digits agree in more than two cells in three (`ExampleSelector.LookAlike`).
  Both halves are needed — the soft quota of two per puzzle this replaced shipped the next step of
  the same solve as a second board, and top1465's families of puzzles a clue apart reach the very
  same position from different puzzle ids. It is a rule in `ExampleSelector.Choose`, not a
  preference, so a technique the corpora cannot supply comes out short rather than padded with
  repeats; `TestNoTwoBoardsOfATechniqueAreTheSamePicture` and `TestEveryTechniqueHasItsFullCountOfBoards`
  refuse the files then. The supply is the miner's job: it keeps at most `PerPuzzleCap` positions
  per puzzle so the per-technique cap spreads over many puzzles, walks the whole of top1465, and
  branches over puzzles that are not `Relatives` of each other. Unique rectangle type 5 is the
  tightest — type 2 nearly always beats it, so it comes from branching — and is what
  `DefaultBranchLimit` is sized for; `--dry-run`'s `PICTURES` column is the number to watch.

The practice boards are why the old plan of drawing whole puzzles that "need" a technique was
dropped: a technique turns up once, late, after twenty minutes of singles, and the stored corpus
holds almost no puzzle that needs one advanced technique and nothing else. `Rating.TechniqueMask`
and the `learning=` / `known=` draw it was built for are still there, and still work.

## Known traps

Fully documented in [docs/development.md](docs/development.md#known-issues-and-gaps). No open bugs are known right now. Seven
former traps are fixed and have regression tests — do not reintroduce them:

- `Sudoku.Update()` must derive `SolutionState` from the partitions **only**. Testing the previous
  value of `_solutionState` makes an `Invalid` state permanent.
- `Extensions.GenerateIds` must order names with `NaturalNameComparer`. A plain string sort is
  correct by accident up to 9 rows/columns and scrambles cell ids from 10 onwards.
- The proxy `Equals` implementations must compare **structurally and by name**, never by the
  enumeration order of the `HashSet`s that hold Sudokus, partitions and cells. They back
  `SimpleMultiSolver.Solve`'s structure guard, so an over-strict implementation makes the solver
  reject puzzles it can handle, and a too-lax one lets it silently mis-solve a different geometry.
  `TestBuild.TestProxyEqualsRegeneratedProxy` pins the case that matters.
- `MultiSudokuProxy.Topology` was declared and always empty, and `MultiSudokuExcelWriter` recovered
  coordinates by parsing cell names. The Excel writer is now a *consumer* of the proxy's topology;
  keep it that way.
- A unique rectangle is deadly only if swapping its two symbols leaves **every** partition holding
  the same symbols. "The four corners cover exactly two blocks" expresses that on a single grid
  and is wrong on a MultiSudoku, where a corner in a shared block also lives in the rows and
  columns of the neighbouring grid. Use `DeadlyPattern.IsDeadly`, which checks the balance per
  partition; `TestStrategyHelpers.TestRectangleIsNotDeadlyWhenItBreaksTheOtherGrid` pins the case.
- A BUG needs every empty cell but one to have **exactly** two candidates. The strategy only refused
  cells with more than three, so a board with a single waiting to be written got a wrong value
  placed on it. The solver never met it — the naked single is cheaper and always fires first — but
  anything that applies one technique on its own does, which is how mining practice boards found
  it. `TestBiValueUniversalGraveNeedsEveryOtherCellToHaveTwoCandidates` pins the board, and
  `TestTechniquePractice.TestNothingTheTechniqueMakesContradictsTheSolution` is the net that caught
  it: it checks every stored firing against its board's solution, which tests a strategy's
  soundness on hundreds of positions no solve would hand it.
- **A finished human solve is not a proof of uniqueness if it used a uniqueness technique.** The
  unique rectangles, the hidden unique rectangle and BUG argue from the answer being unique, so on
  an ambiguous grid they eliminate one of the solutions and the solve runs on to a full board.
  `CreateTargeted`'s exact pass kept a removal whenever its oracle still finished, and since the
  cheapest way into the advanced band is to make the puzzle ambiguous and let a unique rectangle
  "resolve" it, 156 generated puzzles — every one of them advanced — went out with two solutions,
  among them the daily challenge of 2026-09-26. **Never run a uniqueness technique on a grid not
  known to be proper.** The digger's oracle is `HumanStrategy(..., assumeUnique: false)`, so a trial
  it finishes is proper by construction, and the full catalogue only rates what it hands back.
  `PuzzleAnalyser` keeps the same rule: it counts every puzzle's solutions before rating it — a
  stored `Solution` is not proof, since an importer writes whatever the corpus claims — and rates an
  improper one with `assumeUnique: false`, so it comes out as the unfinished solve it is. The
  builder's two solves, `PuzzleService.Analyze` and `LibraryEditor.RatePuzzleAsync`, ask
  `PuzzleService.HasOneSolution` first for the same reason: a builder puzzle is one nobody has
  checked. **Every one of those counts goes through `SimpleMultiSolver.CountSolutions`, never
  `Solve(sudoku, 2)`**: proving there is no second solution exhausts the brute-force search, and on
  an advanced whirlwind that ran past five million nodes without ending. `CountSolutions` spends a
  budget on the search, then asks a human solve that is sound on any grid — no uniqueness
  techniques, *and no backtracking*, which treats a trial that merely stalls as a failed one and so
  can pick between two candidates that both lead to a solution — and only falls back to the full
  search if that stalls too.
  `TestAPuzzleDugAboveTheSinglesHasExactlyOneSolution` pins it, and `multisudoku verify` checks a
  store. Honest advanced digs cost more: about 3.5 s per 9x9 puzzle on one core, against a fraction
  of a second when most of them were fake.

**The solver's structure guard is live.** `SimpleMultiSolver.Solve` throws `ArgumentException` if
the puzzle's shape does not match the `Structure` the solver precomputed. Build one solver per
geometry — or rent one from `SolverPool`, which does exactly that.

Two `TODO` comments — [MultiSudoku.cs:288](src/Core/MultiSudoku.cs#L288) and
[SingleBacktrackingStrategy.cs:9](src/Core/Strategies/SingleBacktrackingStrategy.cs#L9) — describe
problems that no longer reproduce. Verify before acting on them.

## Performance constraints

A full human solve of a 9×9 takes 1 ms on average and 285 ms at worst, but a 5-cross takes seconds
— and the *unsolvable* ones are the slowest, since every technique is exhausted before the solver
gives up. Brute force on the same cross puzzle takes ~30 ms.

The contradiction chain changed the shape of this rather than adding to it. It is the dearest
technique in the catalogue, and it still made hard corpora *faster*, because a position it cracks is
a position the rest of the catalogue would otherwise have been exhausted on: over the first 400 of
`top1465` it took the solve from 219 ms to 166 ms per puzzle while raising the count solved from 344
to 400, and rating the 18 cross puzzles went from 250 s to 56 s. Its `MaxAssumptions` ceiling is
what bounds it; measure a change to that against the *slowest* cross puzzle.

Counting the ways forward (`measureOptions`) multiplies that by 1.5–9.5 on a 9×9 and about 2 on a
5-cross. The factor is *smallest* where the solve is already slow, because a position that needs an
expert technique has already run the whole band that gets re-offered; it is largest on easy puzzles,
where the solver used to stop after two techniques. Absolute worst measured: 614 ms for a 9×9,
8.7 s for a 5-cross.

The cost is dominated by the puzzles nothing can crack, not by the size of the catalogue: adding
thirteen techniques made the 400-puzzle 9×9 run **15× faster**, because 36 fewer puzzles fall
through to the exhaust-everything path. If you add a technique, watch the *slowest* cross puzzle
rather than the mean. Any recursive search needs a cap — see `MaxChains` in `XChainStrategy`,
`RemotePairStrategy` and `DoubleImplicationChainStrategy`, and `MaxAlsSize` in
`AlsXzStrategyBase`.

**Where a solve's time goes is measured, not guessed: `multisudoku strategy-bench`.** It solves a
set at full strength with every technique on a clock and prints calls, firings and time per call.
What it shows is that a technique's cost is almost entirely the cost of finding *nothing* — it is
called on every position where the cheaper ones failed — so the work that pays is a cheap test that
rejects a combination before anything is built for it. `--data` takes an `engine-bench` set (so a
set exported from the store covers the other shapes), and **`--trace` is the check on any change
meant to make a technique faster**: it writes a hash of every solve path, and the file before and
after must be byte for byte the same. A faster technique that finds a different deduction first has
changed every rating, not sped them up.

The rejecting tests lean on `CandidateMask` — candidates or lines as bits of one word — and the rule
that keeps them honest is in its comment: **a mask may only ever say no.** A technique rules out
with one and then runs its own exact test on what is left, so a mask cannot change what is found or
in what order. Past 64 symbols (the brute-force solver's ceiling too) a technique skips the shortcut
and runs the exact test on everything; forcing `CandidateMask.Fits` to false and comparing traces is
how that path is checked.

Consequences that are already baked into the design and should stay that way:

- `/api/analysis` is a background job (`AnalysisJobQueue`), not a plain request.
- `/api/puzzles/build` is a background job too (`BuildJobQueue`), and a **cancellable** one. Its work
  is brute-force solves rather than human ones, so it is usually quick — but nothing bounds it: the
  generator places a clue, counts the solutions and starts again wherever that led nowhere, and on a
  figure with a lot of shared cells that runs for tens of seconds. The token reaches
  `SimpleMultiSolver.CreateRandom`'s own loops, which check it between attempts, so a stop takes
  about one brute-force solve. `JobQueue<T>` is the shared machinery; only expose a cancel route for
  a queue whose work actually watches its token, which is why analysis has none.
- **Making puzzles at a difficulty is a run, not a job** (`GenerationRunner`), because at expert it
  still has no result to wait for and no bound at all. Below expert it does: `CreateTargeted` digs a
  puzzle down to the band and stops there, so beginner, intermediate and advanced cost about one
  attempt each and a beginner cross arrives in a fraction of a second rather than never. Expert has
  no digger — it wants a minimal puzzle, which is what `CreateRandom` already makes — and is still
  reached by making puzzles and discarding the misses: one costs thousands of attempts, an expert
  4x4 costs all of them, for ever, and *that cannot be detected* — it looks exactly like a target
  that has not been hit yet. So the run reports what it saw instead and the stop button is the
  answer. **Do not name a level where you mean a set of techniques.** The band edges moved once
  already, twice (locked candidates and the pairs left the beginner band for intermediate; then the
  naked single left it too, and the uniqueness family and the single-digit chains left intermediate
  for advanced),
  and `ContradictionChainStrategy` propagates with a score ceiling rather than a level name for
  exactly that reason — naming the level would have halved its reach and said nothing about it. This is the one thing in the application that scales with the
  machine: attempts are independent, so it puts a worker on every core with a solver each out of
  `SolverPool`. **Claim the slot before storing** — ask `Wants(state, label)` again inside the store
  lock — or sixteen cores finishing together store fifteen puzzles nobody asked for.
- **A run's count is per difficulty, not across them, and that is not a preference.** The levels do
  not turn up equally often: on a 9x9 most attempts are intermediate and an expert one is rare, so a
  hundred puzzles asked for as "beginner or expert" would come back a hundred beginners and the run
  would call itself finished. Each wanted level carries its own quota, a match for a level whose
  quota is full is discarded like any other miss, and the run ends when every quota is. One
  consequence to keep in mind: one unreachable level among four keeps the whole run going, which is
  why the breakdown of what was *seen* is the thing to read before assuming it is stuck.
- **A stop has to reach where the time actually goes, and on this engine that was not where anyone
  assumed.** Stopping a 52-puzzle clover run used to leave the panel saying "Stopping…" for minutes.
  Two things fixed it and only one of them was the obvious one:
  - `StrategyBase.Cancellation` carries a token into the human solve, handed down by `MetaStrategy`
    to every technique it sequences. Off (`CancellationToken.None`) everywhere else, because every
    other caller wants a solve that finished — a rating is written from one.
  - `SimpleMultiSolver.RecursiveSolve` checks the token at every node. **This is the one that
    mattered.** Measured on the clover: no single technique's pass takes more than ~110 ms, so the
    solve was never where a worker was stuck — it was inside a brute-force solution count, which
    `CreateRandom` and `Minimize` each call per clue and which on four overlapping grids with a
    handful of clues runs for minutes. `CreateTargeted` holds no such count at all — a completed
    singles solve is its own proof of uniqueness, and so is a human solve by an oracle built
    without the uniqueness techniques — so on the dug levels a stop lands on the next trial, and `Minimize` now walks the clues once instead of restarting after every removal. With only the first fix a stop took the full deadline and
    left sixteen cores burning for another minute; with both it lands in under a second.
  - **Finishing has to cancel too, and that is the easy one to miss.** The worker loop only asks
    whether the run is over *between* attempts, so a core inside one never sees it — and on a clover
    an attempt is minutes. A run that had everything it was asked for therefore went on reporting
    itself running until the slowest worker happened to finish: measured at "4 of 4" and still
    running ten minutes later, with the Stop button still showing. So the store that fills the last
    quota calls `Cancel` on the run's own token, exactly as a stop does. It is not a stop — nothing
    is marked `Stopping` and the outcome still comes out `Completed`. `TestAFinishedRunDoesNotWaitOutTheCoresStillGenerating`
    holds this, and fails at its sixty-second limit without it.
  - **The token source is passed to the workers, not read off the field.** `_cancellation` is
    replaced by the next run, so a straggler from the last one reaching for it would call off a run
    that has nothing to do with it.
  - `GenerationRunner.StopGrace` is the backstop rather than the mechanism: five seconds after Stop
    the run reports itself over whatever its workers are doing, and `GenerationRunDto.Abandoned`
    says that is what happened. If you ever see that flag set in practice, something has grown a new
    uninterruptible loop — find it and check the token there rather than raising the deadline.
- A target is matched as the word a rating is **labelled** with, which is `SolveMetrics.Level` and
  not `MaxLevel`. `multisudoku generate` matches `MaxLevel` and so means something subtly different
  by the same word; the run matches the label so that asking for `intermediate` and then filtering
  the library by `intermediate` are the same question. Most generated 9x9s come back with
  `MaxLevel = Beginner` and `Level = Intermediate`, so the difference is not academic.
- The player asks for one step at a time — of the engine in its browser, or of `/api/puzzles/hint`
  until that has loaded — never a full solve. **The hint
  reasons from the player's pencil marks, not from candidates re-derived from the values** — the
  values alone put back every elimination the player has made, so the cheapest technique on them is
  one already used, and a hidden pair gets offered on cells marked down to the pair. The request
  therefore carries the marks and the clues, and `PuzzleService.Hint` checks both against the
  solution before reasoning: a wrong value first (the candidates around it are wrong too), then a
  marked cell that has lost its answer (named by cell only — the missing symbol *is* the answer),
  and only then a deduction, restored onto the marks with `Position.Restore`. A cell with no marks
  is one nobody has written in yet and keeps the engine's candidates. The deduction is the **first
  pattern instance** the technique reports, not its whole `Apply`, which repeats and would merge
  several patterns into one hint. `TestFollowingTheHintsSolvesThePuzzle` plays a whole puzzle
  doing exactly what each hint says, and fails on the old behaviour.
- Everything else — describe, brute-force solve, hint — is fast enough to serve inline.

`SimpleMultiSolver` keeps mutable per-solve state, so one instance cannot serve two concurrent
requests. `SolverPool` rents one per geometry and takes it back on dispose; use it rather than
constructing solvers in a request path.

**Building a `Sudoku` is not free** — 81 cells, 27 partitions and their intersections. Anything that
only needs to count a corpus, or to reach its n-th entry, must go through
`SudokuFactory.LoadPuzzleStrings` and construct the one puzzle it actually wants.
`PuzzleLibrary` reads each corpus once and keeps the value strings; it used to build four hundred
puzzles per `/api/library` call to report five counts.

## Adding a solving strategy

1. Pick the technique's **difficulty score** first, because everything else follows from it — it is
   the technique's band, its place in the solver's order, and now also what it contributes to
   `SolveMetrics.TotalScore` every time it fires. The scores come from HoDoKu, and the numbers are
   **not** on the docs pages: read them off the `StepConfig` array at the top of
   [`Options.java`](https://github.com/1to9only/hobiwan-s-HoDoKu/blob/master/src/sudoku/Options.java),
   where the fifth constructor argument is the score. For a technique HoDoKu does not name, score it
   next to its closest relative and say so in the class comment. The score goes in `Priority`, and
   the level is the band it falls in:

   | Level | Score | Namespace and folder |
   | --- | --- | --- |
   | `Beginner` | ≤ 14 | `SudokuLib.Strategies.Beginner` |
   | `Intermediate` | 15 – 100 | `SudokuLib.Strategies.Intermediate` |
   | `Advanced` | 101 – 210 | `SudokuLib.Strategies.Advanced` |
   | `Expert` | ≥ 211 | `SudokuLib.Strategies.Expert` |

   **The beginner band is a promise, not a score range: it is what a player can solve with no
   pencil marks, because the app does not keep any for them.** Full house, cross-hatching, hidden
   single, and nothing else. A new technique belongs there only if it can be found by looking at a
   grid with no candidates written on it — which the naked single cannot, and it is why that one
   scores 49 against HoDoKu's 4. `SolveMetrics.BeginnerCeiling` is 14 because that is the band's
   dearest technique, so no mix of beginner moves can average its way out of the band; each of the
   other ceilings is its own band's maximum for the same reason. Move a technique across a boundary
   and `SolveMetrics.BeginnerCeiling` and its two siblings move with it.

   No two techniques may share a score — nudge yours by one rather than tying, so that the order
   in which they get credit for a deduction is deterministic. `TestStrategyCatalogue` enforces the
   band, the namespace and the uniqueness of the score.
2. Create `src/Core/Strategies/<Level>/<Name>Strategy.cs` in namespace
   `SudokuLib.Strategies.<Level>`.
3. Derive from `StrategyBase` using a primary constructor, and pass
   `(name, StrategyType.Cell|PencilMark, SolverStrategyLevel.X, score, onlyOneIteration,
   requiresUniqueSolution)`. Look at a neighbouring strategy for the exact shape.
4. Override only `ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)`. Add every
   changed cell to `updated`; the base class handles the repeat loop.
5. **The class must have a parameterless constructor** — `StrategyFactory` discovers strategies by
   reflection and skips anything it cannot `Activator.CreateInstance`. There is no registry to
   update; creating the class registers it, and it appears in `/api/strategies` automatically.
6. Set `RequiresUniqueSolution: true` for anything resting on a uniqueness argument (unique
   rectangles, BUG). Those techniques are unsound on puzzles with multiple solutions.
7. Prefer the existing helpers over hand-rolled scanning: `Partition.{GetCellsBySymbol,
   GetStrongPairs, GetNakedPairs, GetHiddenTriples, …}`, `Sudoku.Intersections`, `Cell.Sees`,
   `Extensions.CommonPeers`, `AlmostLockedSet.Find`, `DeadlyPattern.Rectangles`,
   `SingleChain`/`DoubleChain`.
8. Anything expressible as two almost locked sets with a restricted common candidate — the whole
   wing family — should derive from `AlsXzStrategyBase` and only implement `Accept`, rather than
   re-deriving the rule.

9. **Explain it.** Add an entry to `TechniqueCatalogue` (slug, title, one-line summary, the
   argument in prose, a reference url) — `TestTechniqueCatalogue` fails without one, and the slug
   has to be added to the pinned list there because it appears in `#/learn/<slug>` urls. Then
   report a `PatternInstance` from `ApplyStrategy` describing the premise, using the shared roles
   rather than inventing one. Check it by eye with
   `multisudoku explain --collection hard --puzzle 0 --technique <slug>`, then regenerate the
   worked examples with `multisudoku mine-examples`.

   Reporting is no longer only for the explanation pages: `MetaStrategy`'s option count is a count
   of reported instances, so a technique that reports nothing is invisible to it and is left out of
   the count rather than guessed at.

**Scope decision.** Iterating `sudoku.Partitions` makes the technique work across the whole
MultiSudoku including overlaps. Iterating `foreach (Sudoku subSudoku in sudoku)` restricts it to
one grid — necessary when the technique depends on row/column geometry, but it means the technique
cannot see patterns spanning a shared block. Say which you chose and why in the class comment.

**Reasoning about a shape rather than a partition is where MultiSudoku bites.** A cell in a shared
block belongs to the rows and columns of two grids, so a pattern that is valid inside one grid can
be invalid in the other. `DeadlyPattern.IsDeadly` is the worked example: "the four corners cover
two blocks" is the right rule for a single grid and the wrong one here, and the difference was a
unique rectangle removing a true candidate from a stored cross puzzle. If your technique argues
from geometry, check the argument against **every** partition of the cells involved, not the ones
of the grid you happen to be iterating.

### Verifying a strategy

Add a test to `tests/Core.Tests/TestStrategies.cs` following the existing pattern:

```csharp
[Fact]
public void TestMyStrategy()
{
    var strategy = new MyStrategy();
    var s = new MultiSudoku([new Sudoku((3, 3), "<81-char puzzle>")], "");

    TestForInconsistencies(strategy).Should().BeTrue();   // ← the important line
    var updated = s.Apply(strategy);

    updated.Should().HaveCount(2);
    s[0].Cell(1, 8).ShouldHaveMarks([9]);
}
```

`TestForInconsistencies` is the real safety net: it runs the strategy over the bundled
puzzle/solution pairs and asserts it never eliminates a candidate that belongs to the true
solution. **Any new or modified eliminating strategy must pass it.** It catches unsound
eliminations; it cannot catch missed deductions, and it only covers 9×9 puzzles.

Finding a test position by hand is tedious. The reliable trick is to reduce a bundled puzzle with
the three single-placing strategies only — those set values and never touch pencil marks beyond
what a value implies, so the reduced grid round-trips through `AsString('0')` exactly — and then
scan the reduced positions for one where your strategy fires. Everything harder than singles
changes the marks and cannot be written back as a puzzle string.

To measure whether a strategy earns its place, run it over a corpus and count firings —
`multisudoku analyze --collection very_hard --puzzle N` reports per-technique counts. Ten
strategies score zero in a full solve of the 400 bundled puzzles because a cheaper technique gets
there first; see the redundancy table in `docs/engine.md` before concluding that one is broken.

## Adding a geometry

1. Write a `ProxyBuilder` factory. Fill `SudokuProxy.Topology` for every cell and call
   `SetOrigin` for every grid — see [Topology](#topology).
2. Register it in `GeometryCatalog` under a stable id (`<kind>-<size>`). That one line makes it
   reachable from the API, both UIs and the CLI.
3. Add it to `TestGeometryCatalog.TestEveryGeometryIsDrawable`, which asserts that nothing is
   offered that a renderer cannot place.

## Frontend conventions

- The wire types in `ui/packages/shared/src/types.ts` mirror `src/Api/Contracts/` **by hand**.
  There is no generator; change both together.
- `@multisudoku/shared` is consumed as TypeScript source, not as a build artifact — its
  `package.json` points `main` at `src/index.ts` and each app's Vite bundles it. There is no build
  step for the package, and adding one would be a regression in iteration speed.
- The renderer must stay geometry-agnostic. It draws borders from block adjacency alone; do not
  special-case a shape in it.
- **The evidence roles are one vocabulary for all thirty-nine techniques.** `SetA`/`SetB` covers a
  fish's base and cover lines, simple colouring's two colours, an ALS-XZ's two sets and a unique
  rectangle's floor and roof, on purpose: a reader learns the legend once. Family-specific wording
  goes in an annotation's `Note`, not into a new role. Adding a role means adding two CSS custom
  properties to **both** stylesheets and a line to the legend in `Technique.tsx`.
- **The symbol palette lives in three places and they must agree.** `colors.ts` holds the order and
  the fallbacks; each stylesheet holds `--symbol-1` … `--symbol-16` for the light theme and again
  for the dark one. A symbol's colour is keyed by its **place in the alphabet**, not by the
  character, so `A` on a 16x16 board is the same colour as `1` on a 9x9. Sixteen is the cap because
  that is where distinguishable hues run out — `supportsColorMode` turns the whole mode off rather
  than letting two symbols share.
- **Colours go through CSS custom properties, never literals.** Both stylesheets define a light
  palette on `:root` and a dark one on `:root[data-theme='dark']`; a hardcoded hex anywhere else
  is a bug that only shows up in one theme. `useTheme` in `@multisudoku/shared` owns the choice,
  and a small inline script in each `index.html` stamps `data-theme` before first paint so the page
  never flashes the wrong theme — keep that script in step with `resolveTheme`.
- Dark is the default. `resolveTheme` asks whether the system prefers **light**, not dark, because
  a system expressing no preference matches neither query and must land on dark.
- **In the player, the board is not a route.** Every screen before it is addressed by the hash
  route; the open puzzle is a piece of state above them, so leaving one returns to whatever screen
  it was opened from without that screen having to be remembered. `learn` and `practice` are the
  routes that outrank an open board: the "why?" beside a hint has to come back to the puzzle as it
  was, and the technique page it leads to links on to practice. A new screen therefore goes in
  `renderScreen`, which is only reached when no puzzle is open.
- **The player finds its collections by name, never by id.** `Daily Challenges 9x9 Sudoku` is filed
  as `daily-challenges`; the ids are not derived from the names, so an id in the front end would be
  a second naming convention that whoever fills the store cannot see. `findCollection` in
  `challenges.ts` matches a set of whole words, and a missing collection is a normal state that the
  screen reports rather than an error.
- **Offer only what the server said it can serve.** The day and difficulty screens are built from
  `getCollectionLabels`, which reports the difficulties each label actually holds. Building them
  from `DIFFICULTY_FILTERS` instead would offer taps that answer 204, and nobody tapping one can
  tell that from a bug.
- **The background is a fixed layer with a scrim over it, and both belong to `body`.** `--app-image`
  is written on the root element by `background.ts` and again by the inline script in `index.html`
  — keep the two in step, exactly as the theme's two copies are. Everything that sits on the scrim
  is translucent with `backdrop-filter`, and `[data-background='none']` turns that off as well as
  the picture: translucency over a flat ground is not a material, it is a slightly wrong colour.
  Text that sits directly on the scrim rather than on a card is why `--muted` is as dark as it is.
- **The player's board is `Board` from `shared/board.ts`: values *and* marks in one
  immutable value.** Every mutation returns a new one, and the undo stack is a list of them. Board
  and history live in a single `useState` in the player — held apart, undo had to call one setter
  from inside the other's updater, which React does not guarantee runs and which silently dropped
  every undo after the first. Do not split them again.
- Pencil marks are the **player's** state, not the engine's. `SudokuGrid` takes `candidates` (what
  the solver derived, muted) and `marks` (what the player wrote, accent-coloured) separately; the
  builder passes only the former, the player only the latter. `Space` fills marks *from* candidates
  via `solver.candidates` (the browser's engine, or `/api/puzzles` until it has loaded), which is
  the only place the two meet.
- `Shift`+digit must read `event.code`, never `event.key` — the latter is the shifted character
  (`%` for `Shift`+`5` on a US layout, something else elsewhere). **The number pad counts too, and
  cannot be recognised by `shiftKey`**: with Num Lock on, Shift turns a pad key into the navigation
  key under its digit, and Windows lets go of Shift for the keystroke, so Shift+8 on the pad arrives
  as `ArrowUp` with `shiftKey` false. `shiftedDigit` in `hooks.ts` takes a `Numpad` code that typed
  something other than its digit under Num Lock as Shift, and is asked *before* the arrows — read
  the other way round, it moved the selection instead of writing a mark.
- Both dev servers proxy `/api` to `http://localhost:5199`, so `ApiClient`'s default base url of
  `/api` works without configuration and CORS is not involved. The CORS policy in the host is only
  for pointing a UI at it directly.

## Code conventions (observed, follow them)

C#:

- Primary constructors everywhere, including on strategy classes and `StrategyBase` subclasses.
- Collection expressions (`[]`, `[.. items]`) rather than `new List<T>()` / `.ToArray()`.
- `#region` blocks structure every larger class: `Fields`, `Public properties and methods`,
  `Constructors`, `Interface implementation`, `Private and protected members`. Keep new members in
  the right region.
- Mutable state saved through a **private nested `State` class** exposed only via an opaque
  interface (`ICellState`, `IPartitionState`, `ISudokuState`, `IMultiSudokuState`).
- XML doc comments on public members; strategy classes carry a comment explaining the technique,
  often with a reference URL.
- Immutable `readonly struct` for value types in `POCOs/`, `record` for the Api layer's DTOs.
- Nullable reference types are on. Do not add `!` to silence the compiler; fix the flow.
- Tests are xUnit `[Fact]`/`[Theory]` with FluentAssertions (`.Should().Be(…)`), one test class per
  production class, named `Test<Class>.cs`. Note that `OnlyContain` **fails on an empty
  collection** — phrase such assertions as `NotContain(counter-example)` instead.

TypeScript:

- Function components, hooks, no class components. `type`-only imports where possible
  (`verbatimModuleSyntax` is on).
- Tests are vitest, `*.test.ts(x)` beside the file they cover. Anything that mounts a hook or a
  component must `cleanup()` between tests — `useGridKeyboard` listens on `window` and calls
  `preventDefault`, so a hook left mounted from an earlier test handles the key first and the one
  under test correctly bails on `defaultPrevented`, looking broken when it is not.
- jsdom has no `PointerEvent`; `apps/ui-app/src/test-setup.ts` polyfills it over `MouseEvent`,
  which is enough because React dispatches on the event's type.
- `strict` plus `noUncheckedIndexedAccess`; indexing can return `undefined` and the compiler will
  say so.
- Plain CSS with custom properties, one stylesheet per app. No CSS framework.

## Housekeeping

- Do not commit or push unless asked.
- `Resources/techniques/examples.json` and `Resources/techniques/practice/*.json` are generated by
  `multisudoku mine-examples` and committed. Regenerating takes about nine minutes on a 16-thread
  machine (every pass runs a puzzle per core; `DOTNET_gcServer=1` helps, as it does for rating);
  `--dry-run` reports, per technique, how many positions were found, how many are distinct, how many
  puzzles they come from and how many different pictures those make, without writing. Both carry a hash of the catalogue's
  classification, so re-rating or renaming a technique fails
  `TestTechniqueLibrary.TestExamplesAreInStepWithTheCatalogue` and
  `TestTechniquePractice.TestPracticeIsInStepWithTheCatalogue` until it is re-mined.
- `Resources/playersforum_hardest_2010/*.txt` is ~238 MB and git-ignored on purpose. Never add it.
  Code touching that corpus must tolerate the files being absent — `PuzzleLibrary` reports a
  collection as unavailable rather than throwing, and its tests skip rather than fail.
- `ui/apps/ui-app/public/backgrounds/*.webp` is generated by `scripts/make-backgrounds.py` from the
  originals in `Resources/images`, and committed. The originals stay where they are: they are the
  source, and re-encoding a re-encode loses a little more each time. Renaming one invalidates the
  preference stored in a browser, which falls back to the default rather than breaking.
- Resource paths are resolved at runtime by `ResourceLocator`, which walks up from the executing
  assembly looking for `Resources`. Override with `MULTISUDOKU_RESOURCES`. Do not reintroduce a
  hardcoded path.
- **Both generators write rows, not files.** `generate` and `generate-cross` store what they make in
  the `generated` collection and record the rating they already measured while deciding what it was;
  `--no-save` skips storing. `multisudoku export <id>` writes the workbook when one is wanted.
- The 18 files in `Resources/5CrossMultiSudokus/` are the historical corpus `generate-cross` used to
  write, and are now only an import source. Their names carry a number that depended on the
  directory's contents and a difficulty that is **stale for 13 of the 18** — eight labelled
  `machine` are solvable with the current catalogue. On import that label is kept as
  `SourceDifficulty`, which is what the corpus claimed, and `multisudoku rate` writes what this
  engine measures. Do not add files there.
- `.gitignore` inherits the standard .NET template, whose `**/[Pp]ackages/*` rule would swallow
  `ui/packages/`. There is an explicit negation for it near the end of the file, followed by a
  re-exclusion of `node_modules`. Order matters there; the last matching rule wins.
- **The store is the read path.** `PuzzleLibrary` is a repository over the database and the Api
  references `src/Data`; phases 1 to 3 of [docs/persistence-plan.md](docs/persistence-plan.md) are
  done. Read the plan before changing the schema — the model is deliberately wider than what the
  engine currently solves.
- **A puzzle is addressed by its own id.** `/api/puzzles/{publicId}`, not a collection plus an index,
  and `multisudoku show <id>` rather than `show <collection> <puzzle>`. The id is derived from the
  content, so re-importing a corpus does not change what a link means.
- **Only a collection the user made can be renamed, deleted or saved into.** `Collection.Editable`
  is false for anything an importer owns, and `LibraryEditor` refuses to change those: a rename
  would be undone by the next import. Both UIs read the flag; the builder only offers the controls
  where it is true. **The importer says which of its own collections that applies to**, through
  `CollectionInfo.Editable`, and `cross5` — the eighteen bundled 5-cross puzzles — is the one that
  says no. The argument for protecting a corpus is that the next import would undo whatever was
  done to it, and there is no next import of these unless somebody asks for one: they are files in
  this repository rather than a set that gets refreshed. The flag is written on every run, not
  only on insert, so a store that already had the row needed the `CrossCollectionIsTheUsers`
  migration to hear about it. Consequence worth knowing: those eighteen puzzles are now deletable
  too, since `DeletePuzzleAsync` refuses only what sits in a collection that is *not* editable.
- **A measurement outlives the draft that produced it.** `RatingMemo` keeps the last few
  full-strength human solves by geometry and clue string, and `LibraryEditor.SavePuzzleAsync`
  writes the matching one against the puzzle it has just given an id to. Identity is the content
  everywhere else in the store, so it is the key here too. Two rules hold it honest: only a solve
  at Expert with backtracking allowed is remembered, because a capped run measures what the run was
  allowed to do rather than what the puzzle costs; and the stored `HumanStrategy` goes through
  `PuzzleAnalyser.ToRating` like every other, so there is still exactly one way a solve becomes a
  difficulty. A miss — an evicted entry, a puzzle nobody measured — is a puzzle that has yet to be
  rated, never an invented number.
- **A puzzle is only rated once it is known to be proper.** The builder's **Check** counts the
  solutions first and rates only when there is exactly one. A difficulty for a grid with no solution
  is meaningless, and for one with several it is unfounded: the human solver uses techniques that
  assume a unique answer, so what it reports about an ambiguous grid is not a measurement of
  anything. `PuzzleService.Build` refuses a contradictory puzzle for the same kind of reason —
  there is no clue it could add.
- **Opening a stored puzzle in the builder is read-only.** A puzzle's id is derived from its
  content, so typing into an opened one would silently make it a different puzzle than the id on
  screen. **New** and **Copy** are how an editable board is reached, and saving one goes into a user
  collection.
- **A rating and a claimed difficulty are different things and must stay apart.** `RatingDto` is what
  this engine measured and carries `Current`, which says whether the technique catalogue *and* the
  metrics definition that produced it are still the ones running. `SourceDifficulty` is whatever the
  corpus asserted. For the bundled cross puzzles they disagree 13 times out of 18, which is the
  point. `describeRating` in `@multisudoku/shared` is the one place that decides how the three cases
  are shown; both UIs use it, so a difficulty means the same thing in each.
- **A rating's level is the harder of two things, and may only ever be raised.** `Rating.MaxLevel` is
  the hardest technique class the solve needed — what the rating used to be, on its own.
  `Rating.Level` is that or the level `SolveMetrics.Effort` implies, whichever is higher, and it is
  what the label and the difficulty filter run on. Taking the maximum rather than replacing one with
  the other is load-bearing: a puzzle of two hundred trivial steps and one ALS-XZ has a low effort
  and still cannot be solved without an expert technique, so effort alone would lie about it. Every
  label the old rating gave stays true; the long grinds stop hiding among the easy puzzles. On the
  bundled corpora that took the label from 0.46 to 0.66 against the sources' own ordering.
- **The contradiction chain propagates with beginner techniques only, and that is the technique.**
  `ContradictionChainStrategy` assumes a candidate and checks whether easy consequences break the
  grid. Widening the propagation to the whole catalogue would raise its reach from 86% of stalled
  positions to 97% and would stop it being something a person could carry out — the restriction is
  the claim, not a performance compromise.
- **Its propagator has to stay lazily built.** `StrategyFactory.Create` instantiates every strategy
  and filters by level afterwards, because a level is an instance property. So constructing even a
  beginner-only `HumanStrategy` constructs a `ContradictionChainStrategy`, and building the
  propagator in that constructor is unbounded recursion — a stack overflow whose message says
  nothing about levels. Any strategy that wants to run other strategies has the same problem.
- **A nudge needs a tie to nudge off.** Scores are consecutive only where HoDoKu gives a family one
  score: the uniqueness techniques and BUG+1 are all 100 there and run 101-107 here, and the 150
  block runs 150-154. Nudging where HoDoKu has no tie is how the swordfish ended up at 141 next to
  the X-Wing's 140 when HoDoKu says 150, and the naked quadruple at 131 when HoDoKu says 120 — which
  also pushed it over a band boundary into `Advanced/`. Both are fixed; each corrected class comment
  records what its score is anchored to, so put one there when you add a technique.
- **Deductions are counted per firing, never per changed cell.** `MetaStrategy.Steps` is one entry
  per technique firing; `MetaStrategy.Path` is one per changed cell, and `Rating.StepCount` and
  `StrategyCounts` are both built from `Path`. Anything that weighs a solve — a score sum, a mean, a
  run length — has to go through `Steps`, or it weighs a technique by its blast radius: one ALS-XZ
  clearing five candidates would score as five ALS-XZs.
- **Counting the ways forward must not change the solve it is measuring.** `MetaStrategy` rewinds
  with `GetState`/`RestoreState` and re-applies the firing technique afterwards, and
  `TestSolveMetrics.TestMeasuringTheWaysForwardDoesNotChangeTheSolve` asserts that every other
  metric comes out identical with the measurement on and off. If that ever fails, both answers are
  worthless — a difficulty that depends on whether anyone was watching is not a measurement.
  Measuring costs 1.5×–9.5× on a 9×9 and about 2× on a 5-cross, so it is opt-in everywhere
  (`rate --options`, `analyze --options`, `?options=true`) and never on for the 3.1M-row corpus.
- **`SaveRatingAsync`'s update path must write every measured column.** A rating is upserted on
  `(PuzzleId, CatalogueHash)`, so re-rating an already-rated puzzle takes the update branch. A column
  left out of it keeps whatever an older run put there — and when that column is `MetricsVersion`,
  the row stays stale, `NeedingRatingAsync` hands the same puzzle straight back, and `RatingRunner`
  walks the same batch for as long as someone lets it. Measured: 8 250 "rated" in twenty seconds for
  a hundred-puzzle collection. `TestReRatingAStaleRowMakesItCurrent` pins it; add to that test when
  you add a column.
- **A rating run stops when a batch rates nothing, not when a batch is empty.** The queue is ordered
  by id and a puzzle only leaves it by getting a rating, so a batch that rated nothing would be
  followed by the same puzzles again. Puzzles that are `Solvable` by their type but unbuildable by
  this build are skipped without a rating and would loop forever on that alone; the run now ends as
  `Stalled` and says how many.
- **A moved difficulty threshold is a re-rating, not an edit.** The thresholds live in
  `SolveMetrics` and `Rating.Level` is stored, because the filter has to be able to use an index.
  Changing a threshold, adding a metric or changing a formula means bumping
  `Rating.CurrentMetricsVersion`: `NeedingRatingAsync` then hands every older row back as work, the
  same way an older catalogue hash does.
- **The deployed image contains the committed corpora but never a database.** The store is a named
  volume, and a fresh container seeds itself. `pi.sh deploy` refuses to run against a directory that
  is neither empty nor a previous deployment of this project — AndromedaPI also hosts SabaiThai, and
  nothing here goes near its directory, compose project, network, volume or ports.
- **The Pi is shared, and the container is capped because of it.** SabaiThai's three containers and
  InfluxDB all run with no CPU or memory limit: they assume the machine is idle. Rating is
  deliberately parallel and would occupy all four cores for hours, so `docker-compose.yml` holds this
  service to `cpus: 3` with a lowered `cpu_shares`, sets `DOTNET_PROCESSOR_COUNT` to the same number
  so a run spreads over what it is allowed rather than over what `nproc` says, and sets a `mem_limit`
  — which is what makes the kernel kill this container when something runs away instead of choosing
  a victim system-wide, postgres included. The build is held to two MSBuild workers for the same
  reason. Three rules go with it: **never add a `docker system|volume|network prune`** anywhere near
  this deployment (they are machine-wide and would take a neighbour's data with them), never widen
  the `sudo` in `pi.sh` beyond the one `mkdir` and non-recursive `chown` that run *after* the
  ownership verdict, and never touch the `cloudflared` tunnel — it is SabaiThai's route to the
  internet and the one thing here that could break it. `./pi.sh neighbours` re-runs the whole audit
  against the live machine; `deploy` refuses a foreign directory, a port held by somebody else, and
  a disk without room to spare.
- **The Pi's store is the 3.1M-puzzle corpus, and it gets there as a file.** Importing 238 MB of
  text and then rating it is days of solving on a four-core Pi, so the corpus is imported and rated
  on the development machine and pushed up with `./pi.sh push-db`. `pull-db` brings it back, and
  `pull-db-user` brings down the user store to read locally — one direction only, because the Pi's
  copy is the original and a push of one would exist only to overwrite it. None of them needs a
  path: they default to the files this machine runs on, resolved the way `PuzzleDatabase.ResolvePath`
  and `UserDatabase.ResolvePath` resolve them — the environment variable, else `data/` at the
  repository root. All of them stop the API first: a SQLite file swapped under a running process is a corrupt file, and one
  copied out from under a running process can hold half a transaction. Two details are load-bearing
  — a push deletes the `-wal` and `-shm` beside the database it replaces, because they describe the
  old file and would be applied to the new one; and a pull opens and closes the stopped store once
  before copying, which checkpoints the write-ahead log into the file so that what comes back is
  the whole store rather than a main file plus a log nobody brought along. A push needs the same on
  this side, because it sends the file alone: it refuses while the local host is up, and
  `checkpoint_local` folds in a `-wal` that a killed host left behind — writes every local read
  sees and no push would carry. `stop_local.ps1` avoids leaving one: `Stop-ApiProcess` sends the
  host Ctrl+C through `scripts/send-ctrl-c.ps1` (the host runs hidden in a console of its own, so
  only a process that attaches to that console can signal it) and kills only after
  `$script:ApiStopTimeoutSeconds`, saying so. Do not go back to `Stop-Process -Force` for the host.
- **The backend on the Pi has no authentication, and that is the gap that matters.** CORS in
  `Program.cs` names the two dev-server origins and nothing else — and CORS is a browser convention,
  not an access control. Anyone who can reach the port can delete puzzles and start a run that
  occupies every core. `pi.sh deploy` publishes to `0.0.0.0` by default, because the UIs are on
  another machine, and warns every time it does. Before this reaches the open internet it needs a
  reverse proxy with TLS, auth on the write and run endpoints, and rate limiting. Persistence-plan
  risk 6 is the same question, and moving off the LAN is what closes it.
- **The backup runs on the Pi under cron, and the two halves of the store go on different
  schedules.** `deploy/backup/backup.sh` at 04:30 ships the user store every night and the corpus on
  Sundays, gzipped, over FTP with explicit TLS to a Hostpoint account dedicated to this project —
  the same arrangement SabaiThai uses on this machine. The asymmetry is the design rather than a
  compromise: the user store is kilobytes and cannot be made again, while the corpus is 1.6 GB that
  `multisudoku import` and `multisudoku rate` rebuild expensively but deterministically, so it is
  worth carrying offsite and not worth carrying nightly. Four things in it are load-bearing. The API
  is stopped for the copy, because a SQLite file read from under a running writer can hold half a
  transaction — and it is started again by an `EXIT` trap, so no failure anywhere in the job can
  leave the service down. Nothing on the remote is deleted until the upload has been verified by
  asking the server how many bytes it now holds: curl reporting success means the transfer ended,
  not that the bytes arrived, and a retention policy that prunes on an unverified upload is a
  deletion policy. The password reaches curl through a config file on stdin and so is never in `ps`
  on a shared machine. And the configuration lives in `$PI_PATH/.backup/`, not in `deploy/.env` —
  compose interpolates that file, which mangles a password containing `$`, and `deploy/` is one of
  the three directories a deploy deletes. `./pi.sh backup-status` answers the only question that
  matters about an unattended job, which is whether it quietly stopped working; `pull-db` and
  `pull-db-user` are now for working on the data here, not for keeping a copy of it.
- **The backup is deliberately the same shape as SabaiThai's, down to the configuration keys.**
  `deploy/backup/` is `backup.sh` plus a standalone `prune.sh`, the same split the other project on
  this Pi uses, with the same `BACKUP_*` names, the same tiered retention — every copy from the last
  seven days plus the newest of each of the last three months, for both kinds — and the same
  `curl -K -` and `+DELE` mechanics. The two schedules then make that one policy keep about ten user
  stores and about four corpora, which is the intent rather than an accident. Copying the idiom is
  worth more here than improving on it: these are two unattended jobs on one machine, and the moment
  to understand them is the moment one of them has failed.
- **`restore-db` is the half that decides whether any of the above was worth running.** It takes
  what the job writes — a stamped, gzipped copy of either store — works out from the name which
  store it belongs in, and streams it into the volume the way `push-db` does, `-wal` and `-shm`
  deleted with the file they described. It is the one irreversible thing in `pi.sh`, because the
  user store it can overwrite has no other copy, so it asks first and says what it is about to
  destroy. Rehearse it on a copy that does not matter; `deploy/README.md` has the walk-through.
- **SQLite stays, and was re-examined for exactly this deployment.** The question is worth
  answering once rather than every time the corpus grows: Postgres buys concurrent writers, network
  access from several instances, and PITR tooling, and this is one Pi, one container, one writing
  process, read-heavy. Corpus size does not decide it — 3.1M rows is unremarkable either way — and
  a Postgres store would make the backup *harder*, since a store that is one file can be shipped by
  a shell script. Revisit when a second process starts writing. `deploy/README.md` holds the
  reasoning.
- **Both UIs reach the API through their own dev server's `/api` proxy, never by an absolute URL.**
  That is what keeps the page on one origin, which is why CORS never enters into it and why the same
  build serves a local backend or the Pi: `MULTISUDOKU_API_TARGET` is read by both `vite.config.ts`
  files at boot and set by the launchers. An app that called the API by its address instead would
  need the origin list in `Program.cs` extended for every place it is served from.
- **The host imports the bundled corpora when the store is empty**, so a fresh clone running
  `run_player_local.ps1` is not staring at an empty app. That is a convenience, not the design — filling
  the store is `multisudoku import` — and `Store:ImportWhenEmpty` turns it off. A deployment has no
  `Resources` directory and the importers simply report themselves unavailable.
- **The geometries exist in two places until phase 3**: hard-coded in `GeometryCatalog` and as rows
  written by `CatalogueSeed`. `TestGeometryCatalog.TestTheCodeCatalogueAgreesWithTheDatabaseSeed`
  is what stops them drifting; add a geometry to both — and its `Abbreviation` to both, which
  `TestEverySeededGeometryHasTheAbbreviationTheCatalogueOffers` pins.
- **A geometry's abbreviation is what a puzzle listing says about its shape**, in the five characters
  a row has space for. Both libraries show it, so a shape always has one: `GeometryFactory.Abbreviate`
  derives `9x9`, `3x9` or `+9x9` from the figure when nobody typed one, and a blank would be a row
  saying nothing — which is the thing the column exists to fix. Composing a shape is where a person
  gets to choose it; `defaultAbbreviation` in `shapes.ts` shows what will happen if they do not, and
  has to keep agreeing with the server.
- **What puzzles fix is a shape's figure, and only its figure.** `GeometryEditor.UpdateAsync` changes
  a composed shape's figure, name and short name under the id it already has. A puzzle is a value
  string in cell-id order, so moving a grid re-numbers the cells and would silently make every stored
  puzzle of that shape a different puzzle — that is refused once puzzles exist, the same way deleting
  is. A name and a short name are labels no puzzle reads, so those stay editable for as long as the
  shape exists; the test is `rebuilt.StructureHash != stored.StructureHash`, taken before the puzzle
  count is even asked for. Getting this wrong is how a shape ends up stuck for good with the short
  name it was given in its first minute, which is the whole reason the column was added. Two further
  details are load-bearing — the twin check must exclude the shape being edited, or changing only the
  name would be refused for being the figure it already is; and the catalogue is updated through
  `Replace`, not remove-then-add, so an edited shape keeps its place in the picker instead of jumping
  to the end of it.
- **The shape editor lists every stored shape, the built-in ones included.** The canvas is the one
  place in the app a figure can be looked at, so a list beside it that showed only the composed
  shapes was answering a different question than the one in front of it. What may then be *done*
  narrows in `ShapeEditor`'s `locked`, which mirrors the server and is **only ever about the
  figure**: every shape can be renamed, and a figure can be moved — or the shape deleted — only
  while `GetUsageAsync` says nothing is laid out on it. The editor no longer knows what *kind* a
  shape is, which is the clearest sign the rule landed in the right place. `sameShape` in `shapes.ts` is what says whether the
  canvas still holds the figure it was opened with — compared canonically, since neither where the
  figure sits nor the order its grids were dragged in is part of what gets stored. One consequence
  worth knowing: `BLOCK_SHAPES` does not cover every block shape a stored geometry may have (the 6x6
  cross is 3x2, the transpose of the 2x3 on offer), so the base-grid picker adds the shape it is
  looking at when it is not already there.
- **There is no such thing as a protected shape any more; there are shapes with puzzles on them.**
  Built-ins used to be exempt from every edit, which drew the line in the wrong place: what makes a
  figure unchangeable is *puzzles being written in terms of it* — a value string in cell-id order —
  and that is a fact about the shape rather than about where it came from. `standard-9x9` is
  protected by its three million puzzles; `standard-16x16` with nothing on it is not protected by
  anything and does not need to be. So `GeometryEditor` asks `CountPuzzlesAsync` and nothing else,
  for rearranging and for deleting alike.
  Making that *stick* took three places, and two of them are the interesting ones:
  - `CatalogueSeed` no longer writes over a row that already exists at all — recipe, name and short
    name. It runs on every start, so leaving that in was the "your change was undone by the next
    run" failure the rest of the store is built to avoid. **The cost is real**: a change to
    `DescribeName`, an abbreviation, or a built-in recipe no longer reaches a database that already
    has the row, so a recipe fix that must propagate needs a migration.
  - `GeometryCatalog.RegisterKnown` now **replaces** an id the constructor already registered, from
    the row. The constructor's list is what a catalogue starts out knowing, not a set of definitions
    a row may not contradict. That gives up a guard against a row redefining `standard-9x9` under a
    running process — and the guard that matters is the better one above, which refuses the write in
    the first place.
  - `GeometryEditor.RenameAsync` stays a separate operation from `UpdateAsync`, and now for one
    reason only: a rename is *never* refused, so it has to be reachable on a shape whose figure is
    frozen by its puzzles.
  Held by `TestARenamedBuiltInSurvivesTheNextStart` and `TestARearrangedBuiltInSurvivesTheNextStart`,
  which both re-run the seed and rebuild a catalogue from scratch the way a start does.
- **`UpdateAsync` must write `Geometry.Kind`.** `GeometryFactory.Build` dispatches on it, so a row
  left saying `standard` while its parameters describe two grids is rebuilt as one grid. It could
  not come up while only composed shapes were rearrangeable — they were already composed — and it is
  the first thing that broke when built-ins became rearrangeable.
- **Deleting a built-in does not stick.** `CatalogueSeed` puts the built-ins into a store that is
  missing them, which is how a fresh database gets its shapes at all, so one deleted in the editor
  comes back on the next start. Telling "removed on purpose" from "never had it" needs a column that
  says so. `TestSeedingStillPutsBackABuiltInThatIsMissing` pins the behaviour rather than pretending
  it is not there.
- **The shape editor's canvas keys are guarded by `event.target !== event.currentTarget`.** The
  handler is on the div that wraps both panels, so every key typed into the name box bubbled to it:
  Backspace deleted the selected grid and the arrow keys walked it across the figure while you were
  trying to type. The canvas keys are for the canvas, and the canvas is that div — which is what
  `onPointerDown` focuses.
- **Saving in the shape editor does not close it.** Editing shapes is a sitting-down job — arrange
  one, name it, look at the next — and bouncing back to the library after every save made it a
  one-edit-per-visit tool. What `save` does instead is re-point `subject` at the saved shape with
  the figure now on screen, so `asOpened` goes true and the button stops offering to save again.
  `onUse` is called only for a shape that was just *composed*: doing it for an edit would yank the
  board onto a shape somebody was merely renaming.
- **`GetUsageAsync` answers for every shape, not only the composed ones** — a shape missing from it
  reads as having no puzzles, which is now the same as "go ahead and rearrange it". It is one
  grouped pass over `Puzzle` rather than a count per shape: the counts come off the index on
  `PuzzleTypeId` either way, but per shape that index is walked once for each of them.
- **A geometry can change under its id now, so `useLayout` takes a reload token.** The builder passes
  `geometryVersion`, which the shape editor bumps. Without it the board is the one thing that goes on
  drawing the figure the shape had before it was edited.
- **A shape may be a single grid.** `GeometryEditor.MinGrids` is 1, not because a plain sudoku needs
  composing but because the editor offers block shapes up to 5x5 while the built-in catalogue stops
  at 16x16 — a 25x25 was reachable as ten grids and not as one. Re-creating a built-in is still
  refused, by the `StructureHash` twin check rather than by the bound, which is the better refusal:
  it names the shape that already exists.
- **A puzzle listing grows a page at a time.** `usePuzzlePages` keeps the pages read so far and
  `Load more` asks for the next hundred; nothing ever asks the server for a whole collection, which
  is what paging was for. A change of filter is a different listing and starts again at page one —
  the deps are compared by value so that a caller rebuilding the same filter object each render is
  not a new listing each render.
- **Importing and rating are separate on purpose.** Importing all three committed corpora takes about
  two seconds; rating the 18 cross puzzles takes 56. `multisudoku import` stores what it reads and
  says how many puzzles need measuring, `multisudoku rate --limit n --collection <id>` works through
  the queue, and `RatingRunner` does the same thing as a background pass the UI can start and stop.
- **A rating run is resumable by construction, and that is load-bearing.** Every rating is written as
  it is made and the queue is `NeedingRatingAsync` — "what has no rating from this catalogue and
  metrics version" — so
  stopping, a crash or a reboot loses at most the puzzles in hand. Nothing about a run needs to
  survive, which is what makes a pass measured in days survivable. Do not batch the writes.
- **Rating runs on every core, and the store does not.** `PuzzleAnalyser.AnalyseAsync` asks the
  database everything it needs up front — the queue, and the geometry behind each puzzle — then
  spreads the solves over `Environment.ProcessorCount` with `Parallel.ForEachAsync`, and lets the
  ratings back one at a time through a `SemaphoreSlim`. One `DbContext` cannot serve two threads,
  which is what the gate is for; it costs nothing, because a write is microseconds against a solve's
  milliseconds to seconds. Measured over 300 magictour puzzles on a 16-thread machine: 62.5 s on one
  core, 21.3 s on all of them, of which 5 s was writing and 4 s waiting for the gate. A
  `MultiSudokuProxy` is structure and no puzzle state, so one is shared by every core on that shape;
  a `SimpleMultiSolver` is not, so the analyser pools them per geometry the way `SolverPool` does —
  the Data layer cannot reach the Api layer's one.
- **The solve engine allocates hard, so the parallel run is GC-bound rather than core-bound.** The
  same 300 puzzles cost 59 s of CPU rated one at a time and 296 s rated sixteen at a time — the work
  is identical, the contention is not. `DOTNET_gcServer=1` takes the run from 21.3 s to 15.3 s
  without a code change; it is not switched on in any csproj because the deployed host is a Pi,
  where per-core heaps are the wrong trade. Two consequences: a stored `Rating.ElapsedMs` is
  wall-clock under whatever contention there was and is not comparable across runs of different
  widths — it is a diagnostic, and nothing ranks or thresholds by it — and making the solver
  allocate less would speed up rating more than any further parallelism would.
- **A stopped analysis pass reports, it does not throw.** `AnalyseAsync` returns its counts with
  `Cancelled` set rather than letting the `OperationCanceledException` out, because with several
  cores in flight a caller that throws away the report loses the count of ratings that are already
  written and cannot get it back without re-counting the queue. `RatingRunner` reads that flag
  *after* crediting the counters, and before the "a batch that rated nothing means the queue is
  empty" test — otherwise a stop arriving between batches would end a three-million-puzzle run as
  `Completed`.
- **A collection filter drives the query from `CollectionPuzzle`, not from `Puzzle`.** Written as
  `p.Collections.Any(...)` it becomes an EXISTS evaluated per row, so counting one collection walks
  the whole puzzle table — three million rows for the players-forum corpus.
- **Paging a collection is done on the membership index, and this is not a micro-optimisation.**
  Joining memberships to puzzles and ordering by `Puzzle.Id` makes SQLite sort every joined row into
  a temp b-tree before it can apply the limit: `EXPLAIN QUERY PLAN` says `USE TEMP B-TREE FOR ORDER
  BY`, and it costs 974 ms to return a hundred rows. Ordering by `CollectionPuzzle.PuzzleId` — the
  same number, since the join is on it — reads straight down the index and takes 0 ms. Nothing in
  the query tells SQLite the two are equal, so `PuzzleRepository.PageOfCollectionAsync` takes the
  page from the membership table first and fetches the puzzles by primary key.
  Measured over the 3.1M corpus: listing a page went 1798 ms → 264 ms, a random puzzle 1654 → 293.
  The ~190 ms that remains is the exact `COUNT`, which is a covering-index scan of three million
  entries and is the floor without denormalising a count onto `Collection`.
- **The store is two files, split by lifecycle rather than by subject.** `PuzzleDbContext` holds
  everything this machine authors and ships — puzzles, ratings, collections — and `./pi.sh push-db`
  *replaces* it on the Pi. `UserDbContext` holds players and their results, which are made where the
  puzzles are played and cannot be computed again, so they are kept out of the file that gets
  overwritten; before the split, every push of a re-rated corpus destroyed them. The line is drawn at
  provenance, not at "puzzles versus user state": ratings are written by a rating run on either
  machine and are still corpus-side, and a puzzle authored in the builder is corpus-side too,
  because the builder runs here and its work is shipped up with everything else.
- **A result names its puzzle by `Puzzle.PublicId`, the content hash — never by `Puzzle.Id`.** The
  row id is a surrogate handed out in import order, so a rebuilt corpus gives the same number to a
  different puzzle, and across two files nothing would catch it: the record would quietly describe a
  solve of something nobody solved. The content hash is the same in every store that holds the
  puzzle, which is exactly the promise a cross-file key needs. The cost is that nothing enforces it —
  there is no foreign key and so no cascade, so deleting a puzzle now leaves the record of having
  solved it, and `PlayerLibrary.GetResultsAsync` leaves a result whose puzzle is missing out of the
  listing rather than treating it as an error.
- **`PlayerLibrary` is the only class that spans both stores**, and it was chosen as the boundary
  because both directions across it are bounded — one player's results, or one puzzle's leaderboard.
  The listing read path never crosses it. Lookups are batched (`_lookupBatch`) rather than handed to
  SQLite as one enormous `IN`.
- Neither database file is committed and neither goes in an image: `MULTISUDOKU_DB` and
  `MULTISUDOKU_USER_DB` point at them, both defaulting to `data/` at the repository root
  (`LocalStore`, which finds the root by `MultiSudoku.sln`), and `*.db` is git-ignored. **Not beside
  the executing assembly any more**: that made the store a build output, so the host and the CLI
  each had their own, and the move to .NET 10 left every collection behind in `bin/…/net8.0`. Change a schema by editing `src/Data/Entities/` and adding a migration,
  never by hand-editing a generated one.
- **Puzzle identity is the content hash**, computed by `PuzzleContentHash` and not accepted from a
  caller. Anything that changes what it canonicalises changes the id of every stored puzzle, so
  `TestPuzzleContentHash.TestTheCanonicalFormIsTheOneTheHashCommitsTo` pins the exact string that
  gets hashed. If that test fails, the change was probably not intended.
