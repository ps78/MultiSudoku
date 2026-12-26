# Cube experiment

The experiment behind [docs/cube-plan.md](../../docs/cube-plan.md): does a 3D Sudoku cube work on
this engine? An *N*×*N*×*N* cube in which every axis-aligned slice is a standard *N*×*N* Sudoku, so
every cell lies in three of them. Read the plan for what was found; this page is how to reproduce it.

It is a scratch tool kept for the prototype, not product code:

- **Not in `MultiSudoku.sln`.** `dotnet build MultiSudoku.sln` and `dotnet test` never see it, so
  the repository's build and test baseline are unaffected. Build it by its own project.
- **It references `src/Core` only** and builds the cube geometry itself (the `Cube` class at the
  bottom of `Program.cs`) rather than through `ProxyBuilder`, which has no cube kind.
- Everything is in one file, `Program.cs`; its header lists the commands.

## Running

From this folder:

```bash
dotnet build -c Release
```

```bash
dotnet bin/Release/net11.0/CubeExperiment.dll <command> [--box 2|3] [--count n] [--seed s]
```

`--box 3` (the default) is the 9×9×9; `--box 2` is the 4×4×4.

| Command | What it does | Time on the 9x9x9 |
| --- | --- | --- |
| `structure` | builds the cube, counts its houses, checks the formula cube | instant |
| `fill` | times brute-force fills: the empty cube, one slice given, a random Sudoku as a slice | ~2 min, mostly two 60 s limits |
| `count --box 2` | every solution cube (768 for the 4x4x4) | 0.1 s |
| `minimal --box 2` | `SimpleMultiSolver.CreateRandom`, the repository's minimal-puzzle generator | ms |
| `targeted --box 2` | `SimpleMultiSolver.CreateTargeted` at each level | ms to s |
| `dig <level>` | this tool's own digger, over symmetry-moved formula cubes | beginner ~12 s, intermediate ~20 s, advanced 1–2 min, expert >30 min |

`minimal`, `targeted` and `count` do not work on the 9×9×9: the repository's generators start from
a brute-force fill of the empty grid, which does not finish there. That is the main open problem
the plan describes; `dig` exists to get round it.

## What every puzzle line says

`Rate()` solves each puzzle with the full catalogue and `measureOptions` on, and prints:

- clue count and share of the cells
- the level the store would label it, and the hardest technique the solve needed
- the deduction count and total score
- how many cells beginner techniques alone leave empty
- **opening options mean**: the average number of moves available over the first
  `SolveMetrics.OptionWindow` (20) deductions
- **fewest**: the fewest moves any step had
- **steps with one move**: `ForcedStepCount`
- technique counts, and the puzzle as a value string, cell ids in `x-y-z` name order

Options are counted only within the level band of the technique that fired (see `SolveMetrics`). That
makes them comparable between cubes, not with a flat 9×9.

## Things that bite

- **Lines along y are stated twice.** Each slice calls one line direction Row and the other
  Column. Lines along x and z are the same type in both slices that hold them and are shared as one
  partition. Lines along y are a Column in one slice and a Row in the other, and no orientation
  avoids that: three slice directions give three Row directions, which cannot pair up. Two
  partitions over the same cells are sound, but one deduction can be counted twice, so ratings
  are slightly inflated.
- **No topology.** No `SetOrigin`, so `HasTopology` is false: the engine solves the cube and
  nothing can draw it.
- **`RandomSymmetricCube` is not a random cube.** It is the formula cube moved by the cube's
  symmetries (digits, bands, lines within bands, axes), so every 9×9×9 puzzle here comes from one
  family. Other cubes exist: the formula's own slice has more than one completion.
- **`dig` is minimal against its oracle, not outright.** It keeps a removal while a solver at that
  level, with no uniqueness techniques and no backtracking, still finishes. A finished solve proves
  the puzzle is proper.
