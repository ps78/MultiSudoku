# MultiSudoku

Sudoku in more shapes than the 9×9: single grids of any size, and several grids that overlap in
shared blocks. This repository holds the engine that makes, solves and rates the puzzles, a web app
to play them, and a desktop web tool to build them.

The idea behind it: **a puzzle is as hard as the techniques a person needs to solve it.** The solver
works through 40 named human techniques, from the full house to forcing chains, and rates a puzzle
by what the solve took. That makes it possible to generate puzzles of a *chosen* difficulty, and to
explain every step.

## What it does

- **Player** (`ui/apps/ui-app`): an installable web app for phone and desktop. Daily, weekly and monthly
  challenges, hints that show the next technique, pencil marks, undo, statistics, duels and
  shared games with friends, and a camera scan for puzzles on paper. It also has a 3D Sudoku cube.
- **Builder** (`ui/apps/ui-builder`): compose new shapes, generate and rate puzzles, and step through a solve.
- **Engine** (`src/Core`): a plain C# library without dependencies. It also runs in the browser as WebAssembly.
- **Command line** (`src/Cli`): import, generate, analyse, rate and export puzzles.

Not supported yet: irregular (jigsaw) blocks, diagonals, Killer cages and other variants.

## Built with

C# and .NET 11 (ASP.NET Core, SQLite through EF Core), and TypeScript, React and Vite in a pnpm
workspace. It is deployed with Docker Compose on a Raspberry Pi.

## Getting started

You need the .NET 11 SDK, Node.js 24 and pnpm. On Windows, one script starts the API and a UI, and
opens the browser:

```powershell
.\run_player_local.ps1     # the player, http://localhost:5174
.\run_builder_local.ps1    # the builder, http://localhost:5173
.\stop_local.ps1 -IncludeUi
```

The first start fills an empty puzzle store from the collections in `Resources/`. On other systems,
start the parts by hand; see [Building and running](docs/development.md#building-and-running).

Tests:

```bash
dotnet test MultiSudoku.sln
```

```bash
cd ui && pnpm install && pnpm typecheck && pnpm test
```

## Documentation

| Document | What is in it |
| --- | --- |
| [docs/development.md](docs/development.md) | Repository layout, architecture, puzzle data, building and running, known issues |
| [docs/engine.md](docs/engine.md) | The model, the solvers, all 40 techniques, and how difficulty is rated |
| [docs/api.md](docs/api.md) | The HTTP API |
| [docs/frontend.md](docs/frontend.md) | How the player and the builder work, and what is left to do |
| [deploy/README.md](deploy/README.md) | Running it on a server, sign-in and backups |
| [AGENTS.md](AGENTS.md) | Working notes for AI agents |

The design plans for sign-in, storage, scanning, friends and the cube are in [docs/](docs) too.

## Credits

Technique scores follow [HoDoKu](https://hodoku.sourceforge.net/). The bundled puzzles come from
[OpenSudoku](https://opensudoku.moire.org/) and the well-known `top1465` collection. The scanner's
digit reader is trained on [EMNIST](https://arxiv.org/abs/1702.05373).

## License

[PolyForm Noncommercial 1.0.0](LICENSE.md): free for personal and other non-commercial use. It does
not cover the puzzle collections by others in `Resources/opensudoku`, `Resources/magictour_top1465`
and `Resources/playersforum_hardest_2010`.
