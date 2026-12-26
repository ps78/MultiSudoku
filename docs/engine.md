# The engine

How puzzles are modelled, solved, rated and explained: everything in `src/Core`.

- [Domain model](#domain-model)
- [The proxy layer: describing a puzzle's shape](#the-proxy-layer-describing-a-puzzles-shape)
- [Solvers](#solvers)
- [Strategy catalogue](#strategy-catalogue)
- [Difficulty rating: how it works and where it is weak](#difficulty-rating-how-it-works-and-where-it-is-weak)
- [Technique explanations](#technique-explanations)
- [Puzzle geometries](#puzzle-geometries)
- [Measured behaviour](#measured-behaviour)

---

## Domain model

The model is a graph, not a matrix. Nothing outside the builders assumes a rectangular grid.

### `Symbol` / `SymbolSet`

`Symbol` ([Symbol.cs](../src/Core/Symbol.cs)) is an immutable struct pairing a display `char` with an
`Index` into its set. **Index 0 is always the "None" symbol** (empty cell). Implicit conversions to
`char` and `int` make `sudoku[r, c] == 5` and `cell.Value == '5'` both work.

`SymbolSet` ([SymbolSet.cs](../src/Core/SymbolSet.cs)) is immutable and supplies the default alphabet
`123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz$§£%&+*!?<>` — enough for a 71×71
puzzle in principle, though the fast solver's bitmask state caps practical use at **64 symbols**.
`NoneChars` lists every character parsed as "empty" (`0`, `.`, space, …).

### `PencilMarks`

[PencilMarks.cs](../src/Core/PencilMarks.cs) — the candidate set of one cell, a `bool[Count + 1]` with
index 0 unused, plus a maintained `CountSet`. Mutating a mark invalidates the owning partitions.

### `Cell`

[Cell.cs](../src/Core/Cell.cs) — an id, a name, a `Value`, its `PencilMarks`, and back-references to the
`Partition`s and `Sudoku`s it belongs to. A cell can legitimately belong to **more than one Sudoku**;
that is the whole mechanism behind overlapping puzzles. Accessors take the Sudoku as context:

```csharp
cell.Row(sudoku)          // the row partition of this cell within that grid
cell.Block(sudoku)        // the block partition within that grid
cell.GetPartitions(PartitionType.RowColumn, sudoku)
```

Assigning `Cell.Value` is not a dumb setter: it clears the cell's own marks, clears that symbol
from every peer's marks, and invalidates the partitions. Clearing a value back to `None` triggers a
full `ResetAllPencilMarks()` on every Sudoku the cell belongs to, because candidates cannot be
restored incrementally.

### `Partition`

[Partition.cs](../src/Core/Partition.cs) — a named group of exactly `SymbolSet.Count` cells that must
contain every symbol once. `Type` is `Row`, `Column` or `Block` (a `[Flags]` enum, so
`RowColumn` matches either). The constructor enforces the cell-count invariant.

Partitions are where most pattern detection lives, and they cache lazily: `SymbolCounts` and
`SolutionState` recompute only after an `Invalidate()`. The pattern helpers used by strategies
all hang off this class:

`GetNakedSingles` · `GetNakedPairs` · `GetNakedTriples` · `GetNakedQuadruples` ·
`GetHiddenSingles` · `GetHiddenPairs` · `GetHiddenTriples` · `GetHiddenQuadruples` ·
`GetCellsBySymbol` · `GetStrongPairs` · `GetConjugatePairs` · `GetIsolatedPairs`

### `Sudoku`

[Sudoku.cs](../src/Core/Sudoku.cs) — one grid: `Rows`, `Cols`, `Blocks`, all `Cells`, the `SymbolSet`,
the `BlockSize` (a `RowCol`, so 2×3 blocks are as valid as 3×3), and a precomputed
`Intersections` array of every non-empty partition pair. It also owns console rendering
(`Print`, `PrintMarks`, with red/yellow/green highlight sets) and string I/O (`AsString`,
`Assign`).

`Assign` accepts two formats — bare values (`"53..7...."`) or values-with-candidates where
columns are `|`-separated and each entry is the value followed by its pencil marks
(`"087|3|0142|7|9|1|04786|0214|2"`).

### `MultiSudoku`

[MultiSudoku.cs](../src/Core/MultiSudoku.cs) — a set of `Sudoku`s sharing cells and partitions.
**Every solver and every strategy operates on a `MultiSudoku`,** never on a bare `Sudoku`; a single
grid is wrapped via `sudoku.AsMultiSudoku()`. It exposes the deduplicated `Cells` and `Partitions`
across all sub-grids (indexed by `Id`), plus `SolutionState`, `AsString`, `ContentEquals`, and
`Apply(strategy)`.

For the built-in 5-grid cross with 3×3 blocks the numbers are: **5 sub-Sudokus, 369 distinct
cells** (5 × 81 − 4 × 9), **131 distinct partitions** (5 × 27 − 4), and **36 cells that belong to two
grids** and therefore have 5 partitions each instead of 3.

### State save / restore

`Cell`, `Partition`, `Sudoku` and `MultiSudoku` each implement a `GetState()` / `RestoreState()`
pair returning an opaque interface (`ICellState`, `IPartitionState`, …) backed by a private nested
`State` class. This is how the backtracking strategy speculates without corrupting the puzzle, and
it is what an undo stack in the frontend should be built on. Round-tripping a `MultiSudoku`
restores both values and pencil marks, including shared cells (verified).

---

## The proxy layer: describing a puzzle's shape

Geometry is declared separately from state. The `Build` namespace holds lightweight, mutable
description objects — `CellProxy`, `PartitionProxy`, `SudokuProxy`, `MultiSudokuProxy` — that
name every cell and partition and say which belongs to which. A real `MultiSudoku` is then
constructed from a proxy, and `MultiSudoku.Proxy` can regenerate the description from a live
instance.

`ProxyBuilder` ([Build/ProxyBuilder.cs](../src/Core/Build/ProxyBuilder.cs)) has three factories:

```csharp
ProxyBuilder.BuildStandardSudoku(blockSize, name, namePrefix)      // one N×N grid
ProxyBuilder.BuildStandardMultiSudoku(blockSize, name, namePrefix) // the same, wrapped
ProxyBuilder.Build5CrossMultiSudoku(blockSize, namePrefix)         // 5 grids in a cross
```

Names carry the structure. Cells are `"<prefix><row>-<col>"`, partitions are
`"<prefix>Row 3"`, `"<prefix>Column 7"`, `"<prefix>Block 2-3"`. The cross uses prefixes
`C `, `TL `, `TR `, `BL `, `BR `. Overlap is created by `MergePartitions`, which rewrites the
child grid's partitions to point at the parent grid's cells — so a shared block is literally the
same `Partition` object in two `Sudoku`s.

Ids are assigned by `Extensions.GenerateIds`, which sorts by **name as a string**. This is the
canonical ordering for `MultiSudoku.Cells` and hence for the serialized string format.
(See [Known issues](development.md#known-issues-and-gaps) — it is not row-major once N ≥ 10.)

Adding a new geometry means adding a `ProxyBuilder` factory. Nothing else in the engine needs to
change.

---

## Solvers

### `SimpleMultiSolver` — the machine solver and generator

[SimpleMultiSolver.cs](../src/Core/SimpleMultiSolver.cs). A fast backtracking solver that does **not**
use the domain model at all while running. It flattens the puzzle into two structs:

- `Structure` — geometry only, built once from a proxy: `PartByCell`, `CellsByPart`, and the
  symbol bitmasks. Reusable across puzzles of the same shape, which is why the solver is
  constructed with a proxy and validates the puzzles handed to it.
- `State` — `byte[] cells`, `ulong[] marks` (one bit per candidate, hence the 64-symbol ceiling),
  and a `byte[partition, symbol]` count matrix used to spot hidden singles in O(1).

`RecursiveSolve` propagates naked and hidden singles to a fixed point before branching on the cell
with the fewest candidates. `Solve(sudoku, maxSolutions = 2)` returns the solution count, capped —
which is exactly the uniqueness test the generator needs.

`CreateRandom(symbols, givenClues, mask)` is an **infinite lazy sequence** of puzzles. Each one is
built by adding random clues until the puzzle has exactly one solution, then `Minimize` strips
clues at random until removing any further clue would create a second solution. `givenClues` pins
specific symbols to specific cells and `mask` forces certain cells to carry a clue — that is how
you shape a puzzle's clue pattern; `PuzzleService.Build`, the builder's "finish this grid" button,
is the caller that uses both.

`Minimize` walks the clues **once**. Taking a clue out can only ever admit more solutions, so a clue
that could not be removed from this puzzle cannot be removed from any smaller one either — one
shuffled pass therefore ends somewhere minimal. It used to restart the pass after every successful
removal, at a cost of one brute-force solve per clue *per removal*.

`CreateTargeted(symbols, level, options)` is the same kind of sequence, aimed. It fills a complete
grid and then digs clues out of it, stopping the moment the puzzle reaches the wanted band — so what
it yields is the *easiest* puzzle of that difficulty rather than the hardest one below it, and the
clues it could have gone on removing are still on the board. Two oracles, because the cheap one does
most of the work:

- **Singles.** `SolvableBySingles` propagates naked and hidden singles and asks whether the board
  finished. A completed singles solve is a proof of uniqueness — every placement in it was forced —
  so this replaces the brute-force solution count outright, and a trial costs microseconds rather
  than the seconds a solution count costs on overlapping grids. The easiest band is produced
  entirely here, and held to `SolvableByHiddenSingles` as well: singles-solvable is not the same as
  beginner, because the naked single is an intermediate technique. Propagating hidden singles alone
  covers exactly the beginner band — a full house is a hidden single in a house with one cell left,
  and cross-hatching is one inside a block — so it asks directly whether a markless player could
  still finish what the removal left.
- **The human solver**, for the last few removals — the ones that carry the puzzle up into a band
  above the singles. One solve answers both questions at once (does it still solve at this level,
  and what level is it now), and the pass stops at the first removal that lands the band.

The level the digger measures is the level that will be stored, even though its oracle is held to
the target while a stored rating sees the whole catalogue. `MetaStrategy` applies the cheapest
technique that fires and starts over, so a larger catalogue only offers alternatives that are never
reached: what a restricted solver finished, a full one finishes the same way.

### `HumanStrategy` — the rating solver

`ISolverStrategy` ([Interfaces/ISolverStrategy.cs](../src/Core/Interfaces/ISolverStrategy.cs)) is the
contract every technique implements:

| Member | Meaning |
| --- | --- |
| `Name` | display name |
| `Type` | `Cell` (sets a value) or `PencilMark` (eliminates candidates) |
| `Level` | `Beginner` → `Intermediate` → `Advanced` → `Expert` → `Machine` |
| `Priority` | the technique's difficulty score; lower runs first, and the level is a band of it |
| `OnlyOneIteration` | stop after the first successful application |
| `RequiresUniqueSolution` | technique is only sound on proper puzzles (uniqueness arguments) |
| `Apply(MultiSudoku)` | returns the `CellSymbolGroup`s it changed |

`StrategyBase` ([Strategies/StrategyBase.cs](../src/Core/Strategies/StrategyBase.cs)) implements the
repeat-until-no-change loop; subclasses implement only `ApplyStrategy`.

`MetaStrategy` ([Strategies/MetaStrategy.cs](../src/Core/Strategies/MetaStrategy.cs)) runs a list of
strategies **in order and restarts from the easiest one after every success** — modelling a human
who reaches for a hard technique only when stuck. It records:

- `MaxStrategyLevel` — the hardest level actually needed
- `Steps` — one entry per firing of a technique, with how many ways forward that position offered
  → **the difficulty rating**, via `SolveMetrics`
- `Path` — the full ordered list of `(cell+symbols changed, strategy used)` → **the solution
  walkthrough**, and everything a hint system or a step-by-step replay needs

`HumanStrategy(level, includeBacktracking)` ([Strategies/HumanStrategy.cs](../src/Core/Strategies/HumanStrategy.cs))
is a `MetaStrategy` over every registered technique up to `level`, optionally with
`SingleBacktrackingStrategy` appended as a last resort. `StrategyFactory.Create(minLevel, maxLevel)`
discovers strategies **by reflection** over loaded assemblies — any public non-abstract
`ISolverStrategy` with a parameterless constructor is picked up automatically and sorted by
`Level * 1_000_000 + Priority`. Adding a strategy class is all it takes to register it.

`SingleBacktrackingStrategy` is the escape hatch: pick a bi-value cell, try each candidate, solve
with the normal strategies, and keep the one that works. `NumberOfBacktracking` counts how often
this was needed. **Any puzzle that needs it does not have an honest human rating** — the generator
marks these with a trailing `+`.

---

## Strategy catalogue

40 techniques plus the backtracking fallback. `Score` is the technique's difficulty score, which
decides both the order it is applied in and the level it is filed under — see
[Difficulty rating](#difficulty-rating-how-it-works-and-where-it-is-weak). It is carried by
`ISolverStrategy.Priority`. The last two columns are measured on the 400 bundled OpenSudoku
puzzles (easy + medium + hard + very_hard) using `HumanStrategy(Expert, includeBacktracking: true)`.

| Strategy | Slug | Level | Score | Type | Uniq. | Updates | Puzzles | Examples |
| --- | --- | --- | --: | --- | :-: | --: | --: | --: |
| Full house | `full-house` | Beginner | 4 | Cell |  | 7 997 | 400 | 2 |
| Cross-hatching | `cross-hatching` | Beginner | 5 | Cell |  | 10 206 | 400 | 2 |
| Hidden single | `hidden-single` | Beginner | 14 | Cell |  | 671 | 239 | 2 |
| Naked single | `naked-single` | Intermediate | 49 | Cell |  | 201 | 110 | 3 |
| Block-line interaction | `block-line-interaction` | Intermediate | 50 | Mark |  | 276 | 82 | 3 |
| Line-block interaction | `line-block-interaction` | Intermediate | 51 | Mark |  | 102 | 36 | 3 |
| Naked pair | `naked-pair` | Intermediate | 60 | Mark |  | 95 | 39 | 3 |
| Hidden pair | `hidden-pair` | Intermediate | 70 | Mark |  | 40 | 20 | 3 |
| Naked triple | `naked-triple` | Intermediate | 80 | Mark |  | 1 | 1 | 3 |
| Hidden triple | `hidden-triple` | Intermediate | 100 | Mark |  | 0 | 0 | 3 |
| Unique rectangle type 1 | `unique-rectangle-type-1` | Advanced | 101 | Mark | ✓ | 13 | 12 | 4 |
| Unique rectangle type 2 | `unique-rectangle-type-2` | Advanced | 102 | Mark | ✓ | 0 | 0 | 4 |
| Unique rectangle type 5 | `unique-rectangle-type-5` | Advanced | 103 | Mark | ✓ | 0 | 0 | 4 |
| Unique rectangle type 3 | `unique-rectangle-type-3` | Advanced | 104 | Mark | ✓ | 0 | 0 | 4 |
| Unique rectangle type 4 | `unique-rectangle-type-4` | Advanced | 105 | Mark | ✓ | 18 | 9 | 4 |
| Hidden unique rectangle | `hidden-unique-rectangle` | Advanced | 106 | Mark | ✓ | 40 | 29 | 4 |
| Bi-value universal grave | `bivalue-universal-grave` | Advanced | 107 | Cell | ✓ | 13 | 13 | 4 |
| Remote pair | `remote-pair` | Advanced | 110 | Mark |  | 2 | 2 | 4 |
| Turbot fish | `turbot-fish` | Advanced | 120 | Mark |  | 76 | 45 | 4 |
| Empty rectangle | `empty-rectangle` | Advanced | 121 | Mark |  | 18 | 11 | 4 |
| Naked quadruple | `naked-quadruple` | Advanced | 122 | Mark |  | 0 | 0 | 4 |
| Skyscraper | `skyscraper` | Advanced | 130 | Mark |  | 3 | 3 | 4 |
| X-Wing | `x-wing` | Advanced | 140 | Mark |  | 12 | 7 | 4 |
| Finned X-Wing | `finned-x-wing` | Advanced | 145 | Mark |  | 2 | 2 | 4 |
| Swordfish | `swordfish` | Advanced | 150 | Mark |  | 7 | 3 | 4 |
| 2-string kite | `two-string-kite` | Advanced | 151 | Mark |  | 0 | 0 | 4 |
| W-Wing | `w-wing` | Advanced | 152 | Mark |  | 19 | 15 | 4 |
| Simple colouring | `simple-colouring` | Advanced | 153 | Mark |  | 10 | 4 | 4 |
| Hidden quadruple | `hidden-quadruple` | Advanced | 154 | Mark |  | 0 | 0 | 4 |
| Long string kite | `long-string-kite` | Advanced | 155 | Mark |  | 1 | 1 | 4 |
| XY-Wing | `xy-wing` | Advanced | 159 | Mark |  | 24 | 15 | 4 |
| Jellyfish | `jellyfish` | Advanced | 160 | Mark |  | 0 | 0 | 4 |
| XYZ-Wing | `xyz-wing` | Advanced | 180 | Mark |  | 14 | 13 | 4 |
| Finned swordfish | `finned-swordfish` | Advanced | 201 | Mark |  | 2 | 2 | 4 |
| WXYZ-Wing | `wxyz-wing` | Advanced | 210 | Mark |  | 34 | 20 | 4 |
| X-Chain | `x-chain` | Expert | 260 | Mark |  | 0 | 0 | 4 |
| XY-Chain | `xy-chain` | Expert | 261 | Mark |  | 16 | 8 | 4 |
| Double implication chain | `double-implication-chain` | Expert | 280 | Mark |  | 0 | 0 | 4 |
| ALS-XZ | `als-xz` | Expert | 300 | Mark |  | 9 | 3 | 4 |
| Contradiction chain | `contradiction-chain` | Expert | 500 | Mark |  | 1 | 1 | 4 |
| *Single backtracking* |  | *fallback* | 1000 | Cell |  | 0 | 0 |  |

### Soundness

Every technique has been run on its own over the 400 bundled puzzles, first reduced with the
beginner set so that the harder patterns actually appear. All 40 fire, and **none of them ever
removes a candidate that belongs to the true solution**. `TestStrategies.TestForInconsistencies`
is the same check in the test suite; every eliminating strategy calls it.

### Redundancy

Ten techniques score zero in the table above even though they work in isolation. That is not a
bug: `MetaStrategy` restarts from the easiest technique after every success, so a harder one only
gets a turn once everything cheaper has failed. The number in brackets is what the technique finds
on the same corpus when it is the *only* one applied, after a reduction with the beginner set.

| Scores zero in the pipeline | Alone | Because |
| --- | --: | --- |
| Hidden triple | 441 | the pairs and the naked triple have already thinned those cells |
| Naked quadruple | 90 | the complementary smaller subset is found first |
| Hidden quadruple | 244 | as above |
| 2-string kite | 189 | turbot fish is scored lower and reaches the same positions first |
| Jellyfish | 108 | X-wing, swordfish and the finned fish get there first |
| X-chain | 499 | simple colouring does the same single-digit reasoning over whole components |
| Double implication chain | 229 | the XY-chain and the wings cover its closed loops |
| Unique rectangle type 2 | 14 | the frames are rare, and the cheaper types reach them first |
| Unique rectangle type 3 | 2 | as above |
| Unique rectangle type 5 | 14 | as above |

Every one of these counts rose, some of them fivefold, when the beginner band lost the naked
single: the reduction that precedes the measurement is weaker than it was, so the positions handed
to the technique are fuller and more patterns survive in them. The ordering of the column is
unchanged, and so is the point it makes — none of these ten is dead code, they are all simply
outbid.

**Which technique gets credit follows from the score, so a wrong score is a wrong rating.** Three
were wrong against the HoDoKu table this catalogue claims to follow, and were corrected: the
swordfish was 141 where HoDoKu says 150, the naked quadruple 131 where it says 120 — which had also
pushed it over the 130 boundary into `Advanced/` — and the finned X-Wing 200, which is HoDoKu's
score for the finned *sword*fish, where the finned-and-sashimi range is 130-150. A fourth, the
hidden quadruple, moved 150 → 154 to leave 150 to the swordfish. Each class comment now records what
its score is anchored to.

Re-rating the 400 bundled puzzles afterwards changed **no puzzle's label**, and moved the
correlations by at most 0.001. The three barely fire: across the whole corpus the swordfish accounts
for 7 cell updates, the finned X-Wing 2, and the naked quadruple none. It was a fix to the
provenance, not to the ratings.

The three rare unique rectangles are the scarcest of the ten. Type 2 and type 5 need a rectangle
where the corners with extra candidates all carry the *same single* extra; a scan of 1 564 positions
from the OpenSudoku and top1465 corpora found no diagonal or three-corner instance at all, which is
why `TestUniqueRectangleType5Strategy` builds its position by hand. They do now fire in isolation —
14 updates each against the 0 they managed under the old beginner reduction — so what is rare is the
frame in a *reduced* position, not the frame itself.

### What is not implemented

Techniques a human solver might still reach for, none of them implemented here: **grouped chains
and grouped X-cycles**, **AIC / nice loops** in their general form (the double implication chain
covers only closed bi-value loops), **forcing chains, forcing nets and Nishio**, **3D Medusa /
multi-colouring**, **ALS-XY-wing**, **ALS-XY-chain**, **death blossom**, **Sue de Coq**,
**aligned pair and triple exclusion**, **franken and mutant fish**, **finned jellyfish**,
**unique rectangle type 6** and **extended unique rectangles**, and the exotic patterns
(**exocet**, **SK loops**, **fireworks**, **pattern overlay**, **Bowman's bingo**).

**Avoidable rectangles cannot be implemented soundly on this engine.** The technique argues that
three *solved* corners of a rectangle must not have been placed in a way that makes the fourth
corner deadly — but that only holds if those three values were derived rather than given. A `Cell`
records its value and nothing about where the value came from, so the distinction is not available.
Adding it means tracking givens through `MultiSudoku`, `Sudoku.Assign` and the serializers.

### Chain infrastructure

[SingleChain.cs](../src/Core/SingleChain.cs) (cells linked by one shared candidate — X-chains,
colouring) and [DoubleChain.cs](../src/Core/DoubleChain.cs) (bi-value cells linked by shared candidates
— XY-chains, remote pairs) are immutable chain builders with `TryAppend`, closed-chain detection
and `IsUnderExclusiveInfluence`. They are general enough to support most of the missing
chain-based techniques above.

[AlmostLockedSet.cs](../src/Core/AlmostLockedSet.cs) enumerates the *n* cells of a partition holding
*n+1* candidates and knows when a symbol is a restricted common candidate of two such sets.
[AlsXzStrategyBase](../src/Core/Strategies/AlsXzStrategyBase.cs) turns that into the ALS-XZ rule,
which is the single argument behind the whole wing family; `WXYZWingStrategy` and `AlsXzStrategy`
differ only in the size of set they accept. The missing ALS techniques (ALS-XY-wing, death
blossom) build on the same two classes.

[DeadlyPattern.cs](../src/Core/Strategies/DeadlyPattern.cs) enumerates the frames every unique
rectangle technique starts from: four empty cells on two rows, two columns and **exactly two
blocks** that all still hold both symbols of a pair. The two-block condition is what makes the
swap a second solution rather than a block violation; unique rectangle type 2 was missing it and
has been corrected.

---

## Difficulty rating: how it works and where it is weak

A rating is a **level** and the numbers it was written from. The level is the harder of two things:
the hardest technique class the solve needed, and how much effort the solve took per deduction. A
`+` is appended if backtracking was needed, and a puzzle the catalogue could not finish is
`machine`.

The second half of that was added because the first half alone was a poor ordering. It no longer
is, and the section below is the record of how it got there — the effort rule has been overtaken by
the bands it was propping up, and is kept for pathological cases rather than for the rating.

### Why the hardest technique is not enough

Measured against the four bundled OpenSudoku collections — a hundred puzzles each, labelled easy
through very hard by whoever published them:

| the source calls it | needs only beginner techniques | it is rated |
| --- | --- | --- |
| easy | 100 of 100 | 100 beginner |
| medium | 91 of 100 | 91 beginner, 3 intermediate, 6 advanced |
| hard | 49 of 100 | 49 beginner, 28 intermediate, 23 advanced |
| very hard | 16 of 100 | 16 beginner, 37 intermediate, 36 advanced, 11 expert |

The two columns now agree exactly, and that is the whole of the current rating: `Level` ranks the
source's own ordering at **0.674** and `MaxLevel` alone at **0.674**, the same number to three
places. The effort rule that separates them has stopped firing, and the history of that is worth
keeping, because it is the same lesson twice.

The band used to run to a score of 70, taking in locked candidates and the pairs, and the
hardest-technique rating ranked at 0.46: a puzzle that could not be solved without a hidden pair
was still filed as needing nothing. Narrowing it to the singles lifted that to 0.58 and left 32 of
the very hard puzzles "needing only beginner techniques" — true, but they were not as easy as the
easy hundred, and the effort rule was added to promote them, taking the rating to 0.67.

Re-banding around what a player without pencil marks can see does the same job again, and does it
in the bands rather than on top of them. Moving the naked single out and splitting cross-hatching
from the line scan takes the hardest-technique rating on its own from 0.58 to 0.674 — the whole of
what the effort rule was contributing. Those 32 very hard puzzles are now 16, and the 16 are the
ones a markless player really can finish. A grid search over both remaining effort ceilings buys
0.005 more, so the rule is kept for pathological cases and is no longer carrying the rating.

### What is measured

`SolveMetrics` reads all of this off a path the solver already walked, so everything except the
last three costs nothing:

| Metric | What it is | ρ vs the corpora | was |
| --- | --- | --- | --- |
| `MaxScore` | score of the hardest technique needed | 0.80 | 0.77 |
| `TotalScore` | every deduction's score added up | 0.83 | 0.82 |
| `Effort` | `TotalScore / DeductionCount` — the mean cost of a move | **0.84** | 0.78 |
| `TechniqueCount` | how many different techniques the solve called on | 0.81 | 0.78 |
| `MinOptions` | fewest ways forward any position offered | −0.70 | −0.37 |
| `ForcedStepCount` | positions offering exactly one way forward | 0.74 | 0.43 |
| `LongestEliminationRun` | longest stretch that placed nothing — where the grid seems stuck | 0.60 | 0.60 |
| `FirstMoveScore` | how hard it is to get started at all | 0.08 | 0.34 |
| `MeanOptions` | ways forward per position over the opening 20 steps | −0.07 | −0.64 |
| `FirstPlacementScore` | how hard it is to place the first value | — | — |
| `CellsLeft` | cells the solve left empty — 0 when it finished | — (see below) | — |

The `was` column is the same measurement before the catalogue was re-banded around the markless
player, and two rows moved far enough to change what they are for.

**`Effort` is now the best single predictor**, ahead of `TotalScore`, which it never was before. It
is also size-independent, so it is the one number worth showing a player beside the label — which
is what the app does.

**`MeanOptions` and `FirstMoveScore` have collapsed**, and neither is a regression in the rating so
much as a measurement that stopped meaning anything. Both are read against the band the solve was
in: `MetaStrategy` offers a position only to the techniques in the level band that fired, and
`FirstMoveScore` is the score of whatever opened. Nearly every puzzle now opens with a full house
or a cross-hatch, at 4 or 5, so the opening score is almost constant; and the beginner band lost
the naked single, which was most of what a beginner position had to offer. `MinOptions` and
`ForcedStepCount`, which ask how *narrow* the tightest position was rather than how wide the
average one is, went the other way and are now worth more than they were.

The deductions are counted **per firing of a technique**, not per changed cell. `MetaStrategy.Steps`
is that sequence; `MetaStrategy.Path` is still one entry per cell, and scoring the cells would weigh
a technique by its blast radius — one ALS-XZ that kills five candidates would count as five ALS-XZs.

**`CellsLeft` is the only one of these that means anything about a solve that did not finish**, and
it is there because none of the others do. Every score above is a sum or a maximum over the
deductions that *happened*, so on a solve that stopped they measure how far the catalogue got — and
measure it backwards. The three unfinished solves in the bundled corpora make the point:

| puzzle | claimed | `TotalScore` | `CellsLeft` |
| --- | --- | --- | --- |
| `889e39ff58ef81d2` (5-cross) | machine | 17 335 | **2** of 369 |
| `4a4687a941426b1b` (9×9) | 11.90 | 500 | **58** of 81 |
| `cd865ac2f13b8a5d` (9×9) | 11.90 | 500 | **59** of 81 |

The first is two cells from done and totals 35× the two that barely started — and more than the
dearest *finished* solve in the store, which is 13 961. So a large constant added to the total for
being unsolved could not fix the ordering: it would lift the whole band above the solved ones and
keep the inversion inside it. It would also have to move with every new geometry to stay above
them, and it would poison `Effort`, which is that total divided by a deduction count of one. There
is no cost to report for a solve that did not happen; what there is to report is how much was left,
so that is what is stored.

`CellsLeft` is nullable in the `Rating` row rather than a `MetricsVersion` bump, so that every
rating already measured stays current: three million puzzles do not need measuring again to gain a
column they can live without. A row without it says so instead of reporting a zero.

`FirstMoveScore` and `FirstPlacementScore` are Sudoku Explainer's diamond and pearl ratings under
different names: together with `MaxScore` they separate a puzzle that opens brutally and then
relents from one that is gentle until a single hard step at the end.

### How many ways forward a position offers

The hardest technique a puzzle needs says how hard its worst step is to *understand*. It says
nothing about how hard that step is to *find*. A position with ten available naked singles and a
position with one are not equally easy, and no technique-based rating can see the difference.

`MetaStrategy` can count it. At each step it rewinds the board with `GetState`/`RestoreState` and
offers the same position to every technique in the band that fired, counting the pattern instances
they report. Only that band: a cheaper technique has already been tried and found nothing, and a
dearer one is no help, because a solver who cannot see an X-chain gains nothing from one existing.

This is Pelánek's *dependency* metric, which he evaluates against thousands of hours of human
solving and scores at 0.67–0.69 — close to what the hardest-technique metric manages there. Here it
scores −0.64 on its own, and it is worth knowing what it does **not** do: it is correlated at −0.74
with `TotalScore`, so most of what it knows the free metrics already knew, and no blend of the two
beat `TotalScore` alone on this corpus. It earns its place as a stored, comparable number rather
than as a term in the score.

It is off by default because it roughly doubles a solve — 1.5× to 9.5× on a 9×9, about 2× on a
5-cross, with the overhead smallest exactly where the solve is already slow. Turn it on with
`multisudoku rate --options`, `multisudoku analyze --options`, or `?options=true` on
`POST /api/rating/run`. It is not something to run over the three-million-puzzle corpus.

### Why the level is the harder of the two

Effort alone would lie about a puzzle of two hundred trivial steps and one ALS-XZ: it has a low
`Effort` and cannot be solved without an expert technique. The old rating was never wrong, only
silent. So the level may only ever be **raised** — every label stays true, and the long grinds stop
hiding among the genuinely easy puzzles.

`Effort` rather than `TotalScore` is what does the raising, because the total grows with the board:
a 5-cross totals 2 200–7 500 where a 9×9 totals 125–3 900, so a threshold on it would call every
cross puzzle expert. Dividing by the deductions removes the size and keeps almost all of the signal
— the same 5–65 range on both geometries. The thresholds (7, 12, 30, in `SolveMetrics`) are
calibrated against the bundled corpora and are a judgement call; moving one re-labels puzzles
without changing a deduction, which is what `Rating.MetricsVersion` exists to make visible.

### Where the levels come from

Every technique carries a **difficulty score** in `ISolverStrategy.Priority`. The scores are taken
from HoDoKu, which is the most widely used quantitative ranking of Sudoku techniques. The
[documented table](https://hodoku.sourceforge.net/en/docs_solv.php) does not print the numbers; the
authoritative list is the `StepConfig` array at the top of
[`Options.java`](https://github.com/1to9only/hobiwan-s-HoDoKu/blob/master/src/sudoku/Options.java),
where the fifth constructor argument is the score. **Check a score against that file, not against
the docs.**

The few techniques HoDoKu does not name (long string kite, WXYZ-wing) are scored next to their
closest relative. Where a family shares one HoDoKu score, its members are given consecutive scores
so that the order in which they get credit for a deduction is deterministic rather than an accident
of reflection order — the six uniqueness techniques and BUG+1 are all 100 in HoDoKu and run 101-107
here, and the five techniques HoDoKu puts at 150 run 150-154. **A nudge needs a tie to nudge off.**
Applying one where HoDoKu had no tie is how two scores went wrong; the [redundancy](#redundancy)
notes record what correcting them did.

`Level` is then a band of that score, and the folder a strategy lives in follows its level:

| Level | Score | What the band claims |
| --- | --- | --- |
| `Beginner` | ≤ 14 | solvable with no pencil marks at all |
| `Intermediate` | 15 – 100 | marks kept, and read locally |
| `Advanced` | 101 – 210 | uniqueness arguments and single-digit chains |
| `Expert` | ≥ 211 | chains and almost-locked sets |

**The bands are a claim about the solver, not a quartering of the score range.** This app does not
keep pencil marks for anyone: a board opens with none, and the only way to fill them is a keyboard
shortcut with no on-screen control, so a player on a phone never has them. The beginner band is
therefore what such a player can finish — a full house, a block cross-hatched, a symbol with one
place left in a line — and the boundary above it is the point where a puzzle starts requiring
written candidates.

That is also the one place the catalogue departs from HoDoKu's *ordering* rather than its bands.
HoDoKu scores a naked single 4, below the hidden single's 14, which is right for a solver looking
at maintained candidates: verifying that one cell has a single candidate left is local and cheap.
It is wrong for a solver without them, because the cost is not verifying a naked single but
*finding* one — nothing about a grid says which cell is down to one, where a hidden single is found
by a directed scan. The naked single is scored **49** here and is an intermediate technique.

It costs the beginner band almost nothing, which is why the departure is defensible. Of the 400
bundled puzzles only 42 need a naked single at all, and none of the hundred easy ones do; the 8 160
times it used to fire were an artefact of being scored cheapest and so tried first. Given first
refusal, cross-hatching does that work instead — 10 206 firings, against the naked single's 201.

The two hidden-single techniques are split for the same reason. Cross-hatching is the hidden single
restricted to a block, where the blocking lines run visibly through the unit and the whole argument
is one look; the unrestricted hidden single is in practice the scan along a row or column, whose
blockers are scattered over nine columns and three blocks. The difference is measurable: of the 400
puzzles, full house plus cross-hatching alone finishes 95 easy, 46 medium, 8 hard and 0 very hard,
where adding the line scan finishes 100, 91, 49 and 16.

A rating answers "did this need nothing but block scanning?" without a further band, since
`MaxScore <= 5` says exactly that.

Because `StrategyFactory` orders by `Level * 1_000_000 + Priority` and the level is derived from
the score, the catalogue is simply sorted by score — easiest first, which is the order the solver
tries them in. `TestStrategyCatalogue` pins all of this: the band, the namespace, the uniqueness
flag and the fact that no two techniques share a score.

Three consequences worth knowing:

- **The bands are a judgement call, the ordering is not.** Which four names the continuous score
  is cut into is arbitrary; the relative order of the techniques is not. Moving a band boundary
  re-labels puzzles without changing a single deduction.
- **Scores are not comparable across sources.** SudokuWiki's four grades disagree with HoDoKu in
  places — it files the empty rectangle and the finned fish under "Extreme" where HoDoKu scores
  them 120 and 200. This repository follows HoDoKu throughout rather than mixing the two, with two
  stated exceptions. HoDoKu scores a finned X-Wing 130, *below* a plain X-Wing at 140, which is hard
  to defend when the fin is extra work; it is 145 here, between HoDoKu's finned (130) and sashimi
  (150) values, since `FinnedFishStrategy` finds both. And the naked single is 49 rather than 4,
  because this app does not keep pencil marks for the player — see
  [Where the levels come from](#where-the-levels-come-from).
- **The sum is dominated by the easy techniques, so that is where a wrong score would hurt.** Across
  the 400 bundled puzzles the beginner band is **51.5%** of all score — cross-hatching 28.4%, full
  house 17.8%, hidden single 5.2% — with the naked single a further 5.5%, and everything Advanced
  and up together under 28%. Every one of those high-frequency scores matches HoDoKu except the
  naked single, which is the stated exception above. An error in a rare expert technique is nearly
  invisible in a rating; an error in `cross-hatching` would not be.

### Three honest limitations

1. **The ground truth here is not human solving times.** Every correlation above is measured
   against the corpora's *own* claimed labels, which were themselves almost certainly produced by a
   technique-based rater. That flatters technique-based metrics and penalises the option count,
   which is the regime where "the ways forward add nothing on top" is least trustworthy. Pelánek's
   0.95 came from real human solves; nothing here has been checked against a person.
2. **Ordering still decides who gets credit.** Several techniques overlap: turbot fish, skyscraper
   and the two kites are all two-strong-link single-digit patterns, and simple colouring subsumes
   the X-chain. Whichever scores lowest takes the deduction and the others show zero. The scores
   are now anchored to a published source rather than chosen ad hoc, but the effect remains. The
   contradiction chain is the extreme case: scored last on purpose, it only ever sees positions
   nothing else could move, so what it fires on is a measure of where the rest of the catalogue
   ends.
3. **Backtracking is not a human technique**, and it is now almost never reached. The
   contradiction chain below solves every puzzle the fallback used to be needed for, so the
   fallback survives only as a guard for whatever neither of them can crack.

Two more that are worth knowing about and are not built:

- **Refutation sum** — for each wrong candidate, the fewest simple steps needed to show it is
  inconsistent. Pelánek scores it 0.68–0.83 and it is genuinely orthogonal to everything above.
  `ContradictionChainStrategy` now has most of the machinery; the cost is the problem.
- **Escape rate** — [The Chaos Within Sudoku](https://www.nature.com/articles/srep00725) maps a
  puzzle to a continuous-time dynamical system and measures transient chaos. Predictive, and a
  whole separate solver.

### The contradiction chain

Assume a candidate, follow the consequences with nothing harder than singles, locked candidates and
pairs, and see whether the grid breaks. If some cell is left with no candidate at all, or a symbol
lands twice in one house, the assumption was impossible and the candidate goes.

It was added because the catalogue had no case analysis in it at all. The technique named `Double
implication chain` sounds like it does and does not: read it and it is a *closed* loop of bi-value
cells — a continuous nice loop — which assumes nothing. So the only thing in the engine that ever
reasoned by cases was the guessing fallback, and that is not a technique.

What that cost, measured on `top1465` before it existed:

| | |
| --- | --- |
| puzzles that stall on techniques alone | **831 of 1 465** (56.7%) |
| of those, rescued by the guessing fallback | 660 — every one needing *exactly one* guess |
| not rescued even then | 171 |

One assumption, over and over, is the shape of a missing technique rather than of a missing search.
And the fallback was the weaker instrument: it needs one branch of a bi-value cell to solve the
puzzle *outright*, so a branch that merely contradicts tells it nothing and it walks away from a
finished proof. That is why those 171 defeat it while a contradiction is available in 64% of them.

With the technique in place, `top1465` solves **completely on techniques alone** — 1 465 of 1 465,
no guessing — where it used to manage 634. Turning it off through its own `MaxAssumptions` ceiling,
over the first 400 of the corpus and with the fallback still available:

| | solved | per puzzle |
| --- | --: | --: |
| contradiction chain off | 344 of 400 | 219 ms |
| contradiction chain on | **400 of 400** | **166 ms** |

It solves more and costs less, because it displaces the exhaust-everything path that dominated the
runtime. The restriction to propagating with singles, locked candidates and the pairs is what keeps
it a technique rather than a search: it is what a person does in their head, and it is worth 86% of all stalls on its own —
letting the whole catalogue propagate would reach 97% and would be a much less honest claim.

The reservation is real and worth stating. HoDoKu scores a forcing chain 500, which is the score
used here, and files it under *last resort* rather than among the techniques; not everyone accepts
case analysis as human solving. The difference from the fallback below it is that this one ends in
a proof — not "this branch looks wrong" but "this branch is wrong, and here is the cell that says
so".

---

## Technique explanations

Every technique has a page in the player at `#/learn/<slug>` — its argument in prose, and two to
four worked positions with the pattern drawn on the board. The pages are reached from the Learn
tile on the home screen, and from the hint: a hint names the technique it used and links straight
to it.

### Strategies explain themselves

A strategy used to compute its whole premise — the pivot and pincers, the base and cover lines, the
rectangle corners, the chain links — and then throw all of it away, reporting only which cells it
changed. `Explain/` adds a side channel for the rest:

```csharp
int mark = updated.Count;
// ... the existing detection loop, unchanged ...
Report(new PatternInstance(this)
{
    Candidates   = [new(pivot, x, EvidenceRole.Pivot), ...],
    Eliminations = [.. updated.Skip(mark)],
});
```

`StrategyBase.Evidence` is null unless a sink is attached, and everything inside that argument is
short-circuited when it is — so an ordinary solve pays one null check per firing and allocates
nothing. Attribution is per *instance* rather than per `Apply`, because `FullHouseStrategy` is
re-entered by the base class and `UniqueRectangleType1Strategy` does not return after a hit; hence
the mark-and-slice. `TestEvidence.TestReportedInstancesAccountForEveryChange` pins that what a
technique says it did is what it did.

Three techniques eliminate from a cell that is part of their own pattern — unique rectangle type 4,
the hidden unique rectangle, simple colouring's wrap — and the XY-chain can too. Those build the
annotation *before* mutating and fill in the eliminations afterwards, through
`Report(instance, updated, mark)`.

### One vocabulary, ten roles

| Role | What it marks |
| --- | --- |
| `Pattern` | the cells the technique is about, where the pattern has no two sides |
| `SetA` / `SetB` | the two sides of a two-sided argument |
| `Pivot` | the cell the argument turns on |
| `Pincer` | the cells that do the eliminating |
| `Fin` | a candidate that spoils the pattern and is dealt with anyway |
| `Extra` | a candidate the pattern carries over and above its defining ones |
| `Witness` | supporting evidence, usually an absence claim about a house |
| `Target` / `Placed` | what the technique removes, and what it puts in |

`SetA`/`SetB` deliberately covers a fish's base and cover lines, simple colouring's two colours, an
ALS-XZ's two sets and a unique rectangle's floor and roof. They are the same idea, and giving each
family its own pair of colours would defeat the point of having a legend a reader can learn once.
The wording specific to a family rides along in each annotation's `Note` ("base line", "roof").

The renderer stays geometry-agnostic. A house is outlined by exactly the rule that draws block
borders — an edge is on the boundary when the neighbouring position is not in the set — so a row
band comes out right on a cross without the renderer knowing what a cross is.

### Where the examples come from

`multisudoku mine-examples` walks the corpora and writes `Resources/techniques/examples.json`, and
the practice boards beside it in `Resources/techniques/practice/`.

The search needs one solve per puzzle, not one per technique. `MetaStrategy` applies the cheapest
firing technique and restarts from the easiest, so at every position the pipeline visits, every
technique cheaper than the one that fires has just been tried and failed. **Each visited position
is a strictly minimal example for whatever fired there**, and one instrumented solve produces them
for all thirty-nine at once.

Ten techniques nonetheless yield nothing that way, and it is the same ten the
[redundancy table](#redundancy) lists: a technique a cheaper one always beats is never the cheapest
thing that fires, anywhere. Two things reach them. The `top1465` corpus is much harder than the
bundled OpenSudoku sets and rescues the hidden triple, unique rectangle types 2 and 3, and the naked
quadruple. For the rest the miner *branches* — at a stall where several techniques fire it also
follows the ones that are not cheapest, reaching positions the pipeline never visits. That is
expensive — about half a minute a puzzle — so it runs over a hundred and fifty puzzles rather than
the corpus, one per core. They are *unrelated* puzzles: the front of `top1465` is crowded with
families a clue or two apart, which give boards that look alike, so a puzzle sharing more than half
its clues with one already taken is skipped (`ExampleMiner.Relatives`). And no one puzzle may
contribute more than four positions to a technique: without that bound a branched walk meets the
same pattern from dozens of neighbouring steps, and the per-technique cap filled from thirty-odd
puzzles while the rest of the walk was thrown away.

Every candidate is then verified: the position is rebuilt, brute-forced to confirm it is still
proper, and every cheaper technique is run on it. What that check finds decides the example's
**minimality tier**, which the page states plainly rather than glossing:

| Tier | The claim | How it is checked |
| --- | --- | --- |
| `Minimal` | nothing easier applies anywhere on the board | every cheaper technique is run and returns nothing |
| `Focused` | cheaper techniques fire elsewhere, but none makes *these* eliminations | their updates are disjoint from the recorded ones |
| `Illustrative` | a cheaper technique reaches these cells too, and is named | the recorded list of them is accurate |

Thirty-five of the forty are fully `Minimal`. The others degrade honestly: the X-chain and the
double implication chain are `Focused`, and unique rectangle type 5, the hidden quadruple and the
jellyfish are mixed.

`tests/Api.Tests/TestTechniqueLibrary.cs` re-checks all of it — every example is rebuilt, the
technique is re-applied with a collector, and the tier's claim is re-run against the live engine.
The file also carries a hash of the catalogue's classification, so re-rating a technique fails a
test saying to re-mine rather than quietly serving examples chosen under the old scores.

### Practice boards

The same run keeps twenty more positions per technique as **practice boards** (`--practice`), picked
from the same spread after the worked examples so a player never practises on a board the page has
solved in front of them. The pick is spread over the shape of the pattern, and **no two boards of a
technique are the same picture** — practice boards and worked examples alike. Each comes from a
different puzzle, and no two agree in more than two cells in three (`ExampleSelector.LookAlike`):
a different puzzle is not enough on its own, because two of top1465's relatives solved a little way
in can reach the very same position. It used to be a soft quota of two per puzzle, and the second
was as often as not the next step of the same solve — the same digits with one candidate fewer.
Every technique gets its twenty, each from its own puzzle, and
`TestTechniquePractice.TestNoTwoBoardsOfATechniqueAreTheSamePicture` holds the files to it. The
tiers degrade where the examples' do: the dominated techniques' boards are `Focused` or
`Illustrative`.

A practice board is served without its answer. It carries every instance of the technique that
applies on it — so a player who finds the other X-Wing has found an X-Wing — and the solution, and
both stay on the server: the player's move is sent to be judged, and the pattern comes back only
with a move that makes it, a hint, or giving up. `tests/Api.Tests/TestTechniquePractice.cs`
re-checks every board the way the examples are re-checked, and holds the judge to the stored data.

In the player, **Practice** on the home screen lists the techniques with how far each has got, and
every technique page links to its own. A board asks for one move; a hint comes in three steps — the
digit, the cells of the pattern, the answer — and any of them makes the board count as found with
help. After five boards found unaided, a finished board offers to tick the technique as known.

Mining is slow — about nine minutes — and entirely offline. Use `--dry-run` to see, per technique,
how many positions were found, how many are distinct, how many puzzles they come from and how many
different pictures those make — the number that has to reach the examples plus the twenty — before
writing anything; and `--collection`, `--limit`, `--branch`, `--branch-limit` and `--cap` to narrow
it.

---

## Puzzle geometries

### Standard N×N

`ProxyBuilder.BuildStandardSudoku((r, c))` builds a grid of `r*c` symbols with `r`×`c` blocks —
so 2×3 (6×6), 3×3 (9×9), 4×4 (16×16) all work, as do non-square blocks. Generation of a 16×16
takes about a second.

### The 5-grid cross

`ProxyBuilder.Build5CrossMultiSudoku((3, 3))` places a centre grid and four grids at the diagonals,
each sharing one full corner block (9 cells) with the centre:

```
┌───────┐       ┌───────┐
│  TL   │       │  TR   │
│     ┌─┴───────┴─┐     │
└─────┤     C     ├─────┘
┌─────┤           ├─────┐
│     └─┬───────┬─┘     │
│  BL   │       │  BR   │
└───────┘       └───────┘
```

The shared blocks are the only coupling, but they are enough that a deduction in one grid
propagates into another. Note that **strategies split into two groups** in how they handle this:

- Partition-scoped techniques (singles, pairs, triples, quadruples, full house, the wings, the
  chains, simple colouring, ALS-XZ, double implication chain) iterate `sudoku.Partitions` and
  therefore see the whole MultiSudoku, overlaps included. `Cell.Sees` and
  `Extensions.CommonPeers` are the two helpers that keep them geometry-free.
- Geometry-scoped techniques (all fish including the finned ones, the kites, skyscraper, turbot
  fish, empty rectangle, the unique rectangles, block-line interaction) iterate
  `foreach (Sudoku subSudoku in sudoku)` because they are defined in terms of rows, columns and
  blocks. They cannot find a pattern that spans two grids through a shared block.

A shared block is also a trap for anything reasoning about a *shape* rather than a partition. A
cell in a shared block sits in the rows and columns of two grids at once, so a rectangle that
looks like a deadly pattern inside one grid can be one whose symbol swap breaks the other —
`DeadlyPattern.IsDeadly` is where that is caught, and getting it wrong made a stored cross puzzle
unsolvable before it was fixed.

That asymmetry used to be a plausible partial explanation for why over half the generated cross
puzzles ended up rated "machine". With the larger catalogue, 16 of the 18 now solve with human
techniques, so what is left is a much smaller residue.

### Composed shapes

`ProxyBuilder.BuildComposedMultiSudoku((3, 3), origins)` is the general form the cross is one
instance of: *N* standard grids of one block shape, each placed at an origin in the shared space,
sharing every cell where two of them overlap. Five grids at the cross's origins produce the cross's
figure, cell for cell — `TestComposedBuild` pins exactly that, because it is the only way to know
the general path is the same path.

**An origin must be a whole number of blocks from the corner.** That is the one thing the general
builder does *not* generalise, and it is not a simplification:

- A block is `blockSize.Row` cells tall and `blockSize.Col` wide, so a grid nudged by a single cell
  puts a shared cell inside two different block partitions. "These nine cells hold nine different
  symbols" is then two claims about overlapping sets of nine, and `CellLayoutDto.BlockId` — one
  block per cell, which is what the renderer draws borders from — has no answer to give.
- With the rule, every overlap is a union of whole blocks, and two grids covering the same block
  each brought a partition to it that says the same thing. `MergeIdenticalPartitions` collapses
  those into one shared object, so a composition of two grids sharing a corner is structurally what
  `MergePartitions` builds by hand for the cross rather than the same constraint stated twice.

Two grids in the same place are refused as well: that is one grid with every constraint doubled.

A composition of grids that do not all touch is a well-formed structure but not one figure — it is
two puzzles drawn on one sheet, held in a single value string. `ProxyBuilder.IsConnected` answers
that from the origins alone, without building anything, and `GeometryEditor` refuses one; the
builder asks the same question while a shape is still being dragged.

**One grid is a shape too.** The editor offers block shapes up to 5x5 and the built-in catalogue
stops at 16x16, so refusing a single grid meant a 25x25 was the one thing ten grids could be made of
and one could not. What stops somebody re-creating `standard-9x9` under a new name is not the grid
count but the `StructureHash`, which already refuses a duplicate figure — and can say which existing
shape it is.

**A shape is a row, not a deploy.** A composition is stored as a `Geometry` of kind `composed`
whose parameters carry the block shape and the origins, plus the `PuzzleType` that lets puzzles be
saved against it. `GeometryEditor.ComposeAsync` writes both and registers the result in the running
`GeometryCatalog`, so a shape saved in the builder is selectable immediately rather than after a
restart. Origins are moved to the corner and put in reading order first, so the same figure dragged
into place in a different sequence is the same shape — and the stored `StructureHash` is then a
fingerprint the store can refuse a duplicate on.

**A shape can be changed until something depends on it.** Clicking a saved shape in the editor puts
it back on the canvas, and one with no puzzles on it can be rearranged, renamed and saved again under
the id it already has — which is the state a shape spends its first few minutes in, and exactly
when somebody wants to nudge it. The figure is read back from the stored grids rather than kept
anywhere in the client: `Grid.origin` is where the server says each grid sits, in the order the row
lists them, which is the order that names them.

Once puzzles exist the figure is fixed, and this is the same rule deleting follows for the same
reason: a puzzle is a value string in cell-id order, so moving a grid re-numbers the cells and would
silently make every stored puzzle of that shape a different puzzle. `/api/geometries/usage` is what
a client asks before offering the button — the count is a question about the store, and the
catalogue that lists the shapes is an in-memory cache that has never seen a puzzle. A rename keeps
the id, the way renaming a collection does, and carries the new name to the shape's `PuzzleType`.

Deleting one is refused while puzzles are stored against it, and refused outright for a built-in: a
value string means nothing without its geometry, and the seed would put a built-in back on the next
start anyway. Editing a built-in is refused for the same reason.

### Adding a new geometry

Write a `ProxyBuilder` factory that names cells and partitions and wires the sharing. Everything
downstream — solver, strategies, rating, state — works off partition membership and needs no
change.

Two things the factory owes a renderer:

- **A position for every cell**, in `SudokuProxy.Topology`, 0-based within that grid.
  `BuildStandardSudoku` fills this; if you merge partitions, `MergePartitions` carries the position
  across to the surviving cell.
- **An origin for every grid**, via `MultiSudokuProxy.SetOrigin`, placing that grid's coordinates in
  the shared space.

`MultiSudokuProxy.HasTopology` then reports true and `Topology` composes the two into one map from
cell name to position. Overlapping grids must agree on where a shared cell sits; if they do not,
`Topology` throws rather than drawing something wrong.

Finally, register the factory in `GeometryCatalog` under a stable id to make the geometry reachable
from the API, the CLI and both UIs.

**A composition of standard grids needs none of this.** If the shape is *N* grids of one block
shape overlapping in whole blocks, it is a row: compose it in the builder, or post it to
`/api/geometries`. Write a factory when the shape is something the composed kind cannot express —
irregular blocks, a diagonal constraint, grids of different sizes in one figure.

---

## Measured behaviour

Measured on this repository at the current commit, Release build, single-threaded unless noted.

**Human solver on the 400 bundled OpenSudoku puzzles** — all 400 are solved; the question is how:

| Set | Solved without backtracking | Needed backtracking | Mean | Slowest |
| --- | --: | --: | --: | --: |
| easy | 100 / 100 | 0 | 1 ms | 26 ms |
| medium | 100 / 100 | 0 | 2 ms | 55 ms |
| hard | 100 / 100 | 0 | 7 ms | 96 ms |
| very_hard | 100 / 100 | 0 | 24 ms | 285 ms |

Median over all 400 is 1 ms, and the backtracking fallback is now never reached: the contradiction
chain takes the one puzzle that used to need it. Before the wing, chain, fish and rectangle
techniques were added, 37 of these needed backtracking and the same run took 36 s instead of 2 s —
a larger catalogue is *faster* here, because the expensive part is not applying techniques but
exhausting all of them on a puzzle none of them can crack.

**`top1465`**, the harder bundled corpus, is where that shows most clearly. With the contradiction
chain it solves **1 465 of 1 465 on techniques alone, no guessing**, where the catalogue before it
managed 634.

**The 18 stored cross puzzles**, `HumanStrategy(Expert, backtracking: true)`:

- 17 solve with human techniques (1 intermediate, 5 advanced, 11 expert), and none of them needs a
  guess — it was 8 before the catalogue was extended, and 16 before the contradiction chain
- 1 is `machine` — the full strategy set cannot finish it, and it is the slow one, because every
  technique is exhausted before giving up
- rating all 18 takes 56 s, down from 250 s
- brute force solves the same puzzles in ~30 ms with ~34 search iterations

The practical read: **a 9×9 is now interactive, a cross puzzle still is not.** This is why
`/api/analysis` is a background job rather than a plain request, and why the player asks for a
single next step (`/api/puzzles/hint`) instead of a whole solve.

`/api/puzzles/build` is a job for a related but separate reason. Its work is brute-force solves, not
human ones, so a build is usually quick — but nothing bounds it: the generator places a clue, counts
the solutions, and starts again wherever that led nowhere, and on a figure with a lot of shared cells
that search can run for tens of seconds. A request has no way to say "enough", so the build is a job
whose token the generator watches, and the builder's Build button turns into Stop while one runs.
