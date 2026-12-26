# Cube plan: a 9×9×9 Sudoku you play in three dimensions

**Status: researched; C1 prototype built.** The cube works mathematically and on the engine: the
experiment in [tools/cube-experiment](../tools/cube-experiment/README.md) builds it, solves it,
digs puzzles out of it and rates them. The interaction prototype is
[ui/labs/cube](../ui/labs/cube/README.md), a page with no backend that plays the cube and a
six-faced surface variant (see [From the C1 lab](#from-the-c1-lab)), and the player app carries it
as a screen, *Cube Lab* on the home screen, so that it can be played on the test phones. The first playtest found the
plain cube tedious, and the lab now also makes **key-move cubes** — the singles fill themselves and
the player finds the moves that set them off, most of them a rule only the cube has (see
[The first playtest](#the-first-playtest-and-key-move-cubes)); those are waiting on a playtest of
their own. Open problem 1, **truly random solution cubes**, is untouched. Everything below the
findings is a plan, not a commitment.

**What it is.** A 9×9×9 cube of cells. Every axis-aligned slice (9 along each of x, y and z, so 27)
is an ordinary 9×9 Sudoku, and every cell lies in three of them. A puzzle gives a few dozen digits,
and the player fills in the other ~680.

---

## Table of contents

- [Findings](#findings)
  - [The structure](#the-structure)
  - [It exists: a formula](#it-exists-a-formula)
  - [On this engine](#on-this-engine)
  - [Puzzles](#puzzles)
  - [Other sizes](#other-sizes)
  - [Can a person solve it, and is it fun](#can-a-person-solve-it-and-is-it-fun)
  - [From the C1 lab](#from-the-c1-lab)
  - [The first playtest, and key-move cubes](#the-first-playtest-and-key-move-cubes)
- [Principles](#principles)
- [Difficulty](#difficulty)
- [Open problem 1: random cubes](#open-problem-1-random-cubes)
- [Open problem 2: seeing and playing it](#open-problem-2-seeing-and-playing-it)
- [Integration](#integration)
- [Milestones](#milestones)
- [Open questions](#open-questions)

---

## Findings

Measured on 2026-10-11 with `tools/cube-experiment` on the development machine (one core per
solve, Release build).

### The structure

| | 9×9 Sudoku | 9×9×9 cube |
| --- | --- | --- |
| cells | 81 | 729 |
| houses | 27 | 486: 243 lines and 243 boxes |
| houses per cell | 3 | 6: 3 lines, and a box in each of its 3 slices |
| peers per cell | 20 | **36**: 24 along its lines, plus 4 more from each box |

**Every line belongs to two slices; every box to one.** The row of slice z = 3 that runs along x is
also a row of a y-slice. So the houses are all 243 axis-parallel lines, which makes the cube a Latin
cube, plus the 9 boxes of each of the 27 slices.

**Inside every 3×3×3 sub-cube, each digit appears exactly three times**, once in each layer in each
direction. Each layer of the sub-cube is a whole box of some slice, which forces this. It's a strong
structural fact and probably the key to open problem 1.

### It exists: a formula

Split each 0-based coordinate into band and position, x = 3·x₁ + x₂ (the same for y and z).
Then

```
value(x, y, z) = 3·((x₂ + y₁ + z₁ + z₂) mod 3) + ((x₁ + y₂ + z₂) mod 3) + 1
```

is a valid cube. It is linear over GF(3)², so it is a solution exactly when:

- each axis's map is invertible, which gives the lines, and
- the three position columns, (1,0), (0,1) and (1,1), are pairwise independent, which gives the
  boxes of each slice direction.

The same formula works with 2 in place of 3, so a 4×4×4 exists too. Composing it with the cube's
symmetries gives a large family of cubes: relabelling digits, shuffling bands and the lines within
them on each axis, and swapping axes. It is not all of them: the formula's own z = 1 slice has more
than one completion.

### On this engine

**Solving works unchanged.** A cell may belong to several Sudokus already, each slice is a proper
9×9 `SudokuProxy`, and strategies that iterate `foreach (Sudoku subSudoku in sudoku)` stay sound.
`DeadlyPattern.IsDeadly` checks every partition a cell is in, which is what a cube needs. The
formula cube is accepted as `Solved`.

**One axis's lines are stated twice, and that is forced.** Each slice calls one line direction
`Row` and the other `Column`, and `Partition.Type` is fixed per partition. With z-slices
(row = y, col = x), y-slices (row = z, col = x) and x-slices (row = z, col = y):

- lines along x are a Row in both their slices, so they merge into one partition
- lines along z are a Column in both, so they merge too
- lines along y are a Column in one slice and a Row in the other, so they stay two partitions over
  the same nine cells

No orientation avoids this. Three slice directions give three Row occurrences, and pairing them up
needs an even number. The engine therefore holds 567 partitions for 486 houses. That is sound, but
a deduction in a y-line can be found and counted twice, which inflates option counts and ratings
slightly. See [Integration](#integration).

**Layout does not work.** `MultiSudokuProxy.Topology` gives every cell one 2D coordinate and throws
when two grids disagree. An x-slice and a z-slice cannot both be laid flat and agree on their shared
line. The experiment sets no origins (`HasTopology` false), so the engine solves the cube and
nothing can draw it.

**Generation does not work.** Both repository generators begin by filling an empty grid by brute
force. On the cube:

- `CreateTargeted`'s fill gives up after 20 × 250 000 steps.
- A plain `Solve` of the empty cube was still searching after 60 s.
- Given one slice of the formula cube, the solver completes the rest in 50–150 ms.
- Given a random 9×9 Sudoku as a slice, it never completed within 20–60 s, about 30 tries.

### Puzzles

The experiment's own digger starts from a symmetry-moved formula cube. It removes clues in random
order while a solver at the chosen level still finishes. That solver has no uniqueness techniques
and no backtracking, so a finished solve proves the puzzle has one solution.

| Dug at | Clues of 729 | Dig time | Rate time | Techniques the solve used |
| --- | --- | --- | --- | --- |
| beginner | 49–52 (6.7–7.1%) | 12 s | 12 ms | cross-hatching, full house, hidden single |
| intermediate | 46–53 (6.3–7.3%) | 16–24 s | 50–600 ms | + block-line and line-block interactions, naked singles and pairs |
| advanced | 49–51 (6.7–7.0%) | 50–123 s | 2–2.5 s | + turbot fish, empty rectangle, simple colouring, finned X-wing, hidden pairs and triples |
| expert | no puzzle | > 30 min | n/a | n/a |

- **About 50 clues is enough at every level.** Difficulty comes from which digits are given, not
  how many. A 9×9 needs at least 17 clues, 21% of its cells.
- **Every puzzle rated at the level it was dug at.**
- **A solve is ~500–750 deductions**, against ~50–60 for a 9×9. Full house fires ~280 times per
  solve: completed houses cascade.
- **Beginner cubes need no pencil marks.** Above beginner, beginner techniques alone stall with
  630–670 of 729 cells still empty.

**The opening is narrow.** With `measureOptions` on:

| Cube | Clues | Opening options, mean (first 20 steps) | Fewest at any step | Steps with exactly one move |
| --- | --- | --- | --- | --- |
| beginner #1 | 52 | 2.0 | 1 | 23 of 512 |
| beginner #2 | 51 | 2.0 | 1 | 9 of 498 |
| beginner #3 | 49 | 2.0 | 1 | 17 of 472 |
| intermediate | 46 | 1.9 | 1 | 10 of 599 |

A beginner cube never stalls; that is what beginner means. But it repeatedly comes down to one
move somewhere in 729 cells, and finding it means looking across slices.

### Other sizes

- **4×4×4 (2×2 boxes) works and is trivial.** It has 64 cells, 12 slices and 112 partitions. The
  repository's generators run unchanged: an empty fill takes 22 ms. There are exactly **768**
  solution cubes, 32 up to relabelling digits; a flat 4×4 has 288 grids.
  - Every minimal puzzle has 4–6 clues and is beginner, about 25 steps, never down to one move.
  - Asking `CreateTargeted` for intermediate, advanced or expert still returns beginner. Across 24
    puzzles, none needed anything above cross-hatching.
  - It is a two-minute toy with no difficulty range.
- **6×6×6 does not fit.** A 2×3 box needs each axis to be the "2" side in one slice and the "3"
  side in the other, and the three axes cannot agree.
- **16×16×16 exists** by the same formula over GF(4)² but is 4 096 cells.

The 9×9×9 is the cube.

### Can a person solve it, and is it fun

An estimate, not a measurement:

- **Volume:** ~680 placements is about 12 ordinary Sudokus. A beginner cube is plausibly 1–2
  hours with an interface that does the looking-up, and much longer on paper.
- **The logic is easy; the looking is hard.** Every cross-hatch needs cells from two slices that
  are not the one on screen. That is a working-memory problem, and it is what would make the cube
  tedious rather than hard.
- **The cascade is the reward.** Each placement removes a digit from 36 peers, and once a region
  opens up it snowballs.
- **The narrow opening is the risk.** Two moves on average, and repeatedly one, somewhere in 27
  slices.
- **Pencil marks are out by hand.** From intermediate up, the app has to keep them.

So **whether it is fun is decided by the interface**: that is open problem 2.

### From the C1 lab

Measured on 2026-10-13 in [ui/labs/cube](../ui/labs/cube/README.md), whose README has the full
table. Its move finder is a TypeScript copy of the engine's ten beginner and intermediate
techniques, so these are its numbers, not the engine's.

- **The narrowness is local, and cheap to fix.** A minimal beginner cube (53–54 clues) has 2–9
  steps with one thing to do, in runs of up to five. Handing back five to thirteen clues — each a
  cell the solve would have filled a few steps after a narrow moment — takes every one of them
  out: 17–29 cells ready at the start and never fewer than three after. Digging and widening a
  cube takes about a second in a browser worker.
- **An intermediate cube's narrowness is its stalls**, 100–122 steps where no single is ready and
  only an elimination moves things on. Widening that does not remove them halves the forced steps
  and no more.
- **Two placements in five are full houses** (256–287 of 653–676 in a beginner cube). The lab
  fills them as *chain reactions* — the houses a move leaves with one hole, and the ones those
  leave — which turns the busiest part of the solve into the reward for a good move. Whether a
  chained cell should count against a solve, as Fill marks does, is a question for the
  leaderboard.
- **The surface is a smaller game of the same kind.** Six faces sharing twelve edges: 386 cells,
  80–89 clues minimal, about 300 placements, made in 0.15 s, and its uniqueness can be checked by
  brute force in milliseconds — which the full cube's cannot.

### The first playtest, and key-move cubes

On 2026-10-13, a beginner cube in the lab: **45 minutes, about 125 cells, every one by
cross-hatching** — about 22 seconds a cell, where a cross-hatch on a 9×9 takes a couple. Liked, and
too tedious to go on with. The time did not go on thinking: the logic was a 9×9's, and the cost was
finding the move across slices and entering it. That is the plan's worry about the opening, in
practice. (It also met pauses of two to three seconds; those were the lab's rendering, not the
puzzle, and are fixed — see the lab README's *Keeping it quick*.)

**The cube has a rule of its own.** Every 3×3×3 sub-cube holds each digit three times, no two
copies sharing a layer in any direction — the structural fact under [The structure](#the-structure)
— so a digit's copies sit in one of 36 arrangements, and striking the ones the candidates rule out
is a deduction:

- **Its simplest case is a third of a beginner cube's cross-hatches** (33–37% over three cubes):
  two copies in, and the third goes where neither's layers reach. As a cross-hatch, its blockers
  lie in none of the three planes through the cell — the cross-hatches that felt like hunting. As
  the sub-cube rule it is one glance at a 3×3×3.
- **In general it is a technique the engine does not have**, a fish over nine boxes from slices of
  all three directions. Cubes dug with the singles and this rule as the oracle take 46–54 clues, and
  on about two in three of them the engine's ten beginner and intermediate techniques together stall
  with 530–565 cells empty.
- **It is where seeing in three dimensions pays.** The lab's close-up draws the sub-cube's layers
  side by side and as plates in 3D, and lights the sub-cubes with a move in the 3D overview. Its
  **Space view** (`#space`, 2026-10-14) goes all the way: the key-move cube in WebGL, the whole
  cube and the selected sub-cube close up, one digit at a time and only as colour, with only the
  single-digit moves on offer. Whether a player finds key moves faster that way than in the planes
  is the question for its playtest.

**Key-move play.** With every single filling itself (auto-fill on *singles*), what is left for the
player is the moves that set the board going again:

| Cube | What is left for the player |
| --- | --- |
| beginner, chains as now | ~400 placements |
| beginner, cross-hatching filled too | 0–22 moves; the cube falls in one cascade of 290–660 cells |
| intermediate, every single filled | 6–12 key moves (a move that sets off a cascade), and some stalls where no one move does |
| dug for the sub-cube rule, every single filled | 5–12 key moves, mostly with no blind stall |

So filling the singles is too fast for a beginner cube, as the playtester guessed, and right for a
cube made for it: each decision a real deduction, each answered by anything from one cell to a
hundred, ending in a collapse of several hundred. The lab's *Key moves* level digs such cubes — the
sub-cube rule required, every stall one move from a cascade, at least four key moves — in one to a
dozen seconds; its README has the table. At a stall the board lights only the moves that would set
something off: two of 123 deductions at the first stall of one cube.

---

## Principles

1. **The answers are the engine's.** A cube is a `MultiSudokuProxy` like any other shape, solved,
   hinted and rated by the same code. Nothing about a cube forks `src/Core`'s strategies.
2. **Beginner and intermediate are the product; harder levels are a curiosity.** Advanced cubes
   exist, but a person will not keep marks for 680 cells, and expert cannot be generated yet.
3. **Difficulty is what it is like to play, not only what it takes to prove.** See
   [Difficulty](#difficulty).
4. **Every peer is visible from the cell.** No view may leave a constraint to the player's memory.
   Cross-hatching against a slice you cannot see is the tedium the interface exists to remove.
5. **A cube is a puzzle in the store like any other**: a 729-character value string in cell-id
   order, a content-hash id, a rating, a leaderboard.

---

## Difficulty

The level label alone does not describe a cube. All three beginner cubes above are the same level,
yet one has 23 single-move steps and another 9. A cube's difficulty should combine three
measurements:

1. **The hardest technique**: `Rating.MaxLevel`, as now.
2. **How wide the opening is**: the mean number of moves available early on (`MeanOptions`).
3. **How often it narrows to one**: steps with exactly one move (`ForcedStepCount`).

The existing `Rating.Level` = max(technique level, effort level) generalises naturally: add an
"options level" from 2 and 3, and take the maximum. A level may only ever be raised, as now.

What has to change before these numbers mean anything for a cube:

- **Count moves once each.** The duplicated y-lines can report the same conclusion twice. Options
  should be counted as distinct conclusions (cell plus digit placed, or candidate removed), not
  pattern instances.
- **Scale the window.** `SolveMetrics.OptionWindow` is 20 steps, tuned against 9×9 corpora of ~55
  steps. On a ~500-step cube that is the first 4%. Try a window proportional to the step count, and
  compare with the fixed 20.
- **Normalise the forced count.** Report forced steps per 100 placements, or the longest run of
  forced steps, so cubes of different lengths compare. A run of single-move steps is likely what
  people quit on.
- **Consider how far away the one move is.** In 729 cells, a single move in the slice you are
  looking at differs from one three slices away. A candidate measure: how many slices from the last
  placement the next available move lies. It needs the interface decided first.
- **Calibrate on people.** `MeanOptions` stopped ranking the 9×9 corpora once the bands moved (see
  its comment in `SolveMetrics`). The cube thresholds come from playtests: time to solve and where
  people stop, against these three numbers.

Measuring options costs about 4–25× a plain solve on a cube: 240–600 ms instead of 12–160 ms. That is
affordable here, unlike on the 3.1M-puzzle corpus, because cubes will be generated by the hundred,
not imported by the million.

---

## Open problem 1: random cubes

The 9×9×9 puzzles so far all come from one family: the formula cube moved by symmetries. A game
needs solution cubes drawn fairly from all of them, or at least from far more of them. Nobody knows
yet how many there are, or how they are structured.

**Questions to answer first:**

- **Is every 4×4×4 a moved formula cube?** Compute the orbit of the formula cube under the
  symmetries and compare it with the 768. If the orbit is all 768, the small case is entirely
  linear, a strong hint for the large one.
- **Which 9×9 Sudokus can be a slice of a cube?** The random slices that never completed were
  either impossible or a lost search. An exact-cover solver (below) settles it.
- **How many 9×9×9 cubes are there**, at least up to symmetry? Even a lower bound changes which
  approaches are worth building.

**Approaches, cheapest first:**

1. **Exact cover with a better search.** The cube is an exact-cover problem:
   - 6 561 rows: a cell and a digit.
   - 729 cell constraints, 243 × 9 line-digit constraints and 243 × 9 box-digit constraints.

   Knuth's Algorithm X with dancing links, branching on the constraint with the fewest options and
   randomising the order, fills grids where a cell-by-cell search thrashes. `SimpleMultiSolver`
   branches on cells only. This is a contained experiment: a DLX filler in the tool, timed on the
   empty cube and on random slices.
2. **Use the sub-cube structure.** Each 3×3×3 sub-cube holds each digit three times, once per
   layer per direction, so its digit placements are permutation patterns. Fill sub-cube by
   sub-cube, or band by band, choosing among valid patterns rather than digit by digit.
3. **A random walk over cubes.** Start from any cube and repeatedly make a local change that keeps
   it valid. Two candidate moves:
   - Blank a region (a slab, a sub-cube, a random set of cells) and re-solve it with a randomised
     solver.
   - Cycle switching as used for Latin squares and cubes: swap two digits along a closed cycle of
     cells.

   This needs the moves to reach every cube, and enough steps to forget the start. Both can be
   checked exactly on the 4×4×4, where all 768 cubes are known: does the walk visit them all, and
   evenly?
4. **Characterise the cubes.** If they turn out to be (nearly) all affine maps over GF(3)², then
   "random cube" is a random invertible map plus symmetries. That is uniform by construction and
   instant. This is the outcome to hope for, and the 4×4×4 orbit check above is the first evidence
   either way.

**Done when:** a generator yields a fresh 9×9×9 solution cube in under a second. Either it is shown
uniform over all cubes, or its family is known and is large: far more than the symmetry orbit of
one cube.

---

## Open problem 2: seeing and playing it

The board has to show a cell's **36 peers**:

- 3 lines of 8
- 3 boxes, which add 4 cells each

and let the player place a digit with as little effort as a 9×9. On a phone too, eventually.

**Candidate views:**

- **Three slices, side by side.** Show the selected cell's z-slice large, with its x- and y-slices
  beside it, like the three-plane view of a medical scanner. The shared lines are drawn as
  crosshairs that continue from one slice into the next, and all 36 peers are highlighted. Tapping
  a cell in any slice re-centres all three. All peers are visible at once.
  - Risk: three 9×9 boards are a lot for a phone.
- **A stack of layers.** Show the nine z-slices in a 3×3 arrangement: 27×27 cells, the whole cube
  at once.
  - Lines along z are the same position in every layer.
  - The boxes of x- and y-slices become three-cell segments across three consecutive layers, which
    a highlight can show.
  - Good for overview and for spotting moves anywhere. Too dense for a phone.
- **The cell's own world.** Show only what matters to the selected cell: its 6 houses as six strips
  of 9 (3 lines, 3 boxes) arranged around it. It is compact and phone-sized, and every candidate
  and conflict is in view.
  - Risk: it hides the geometry, so it is good for entering digits and poor for finding where to go
    next.
- **A real 3D cube.** Rotatable, with layers that peel away, in WebGL or CSS 3D. Interior cells are
  hidden, so it is unsuitable for input, but it is likely the most fun as an overview: progress,
  completed slices lighting up, the celebration.

The likely answer is a pair: an **overview** to find where to go (the stack, or the 3D cube) and
a **focus** view to make the move (the three slices, or the cell's world).

**Interaction:**

- Select a cell, then the digit pad as now.
- Arrow keys move within a slice, and PgUp/PgDn (or a swipe) move along the third axis.
- On the overview, highlight cells that have exactly one candidate left. This is optional help,
  recorded like Fill marks.
- From intermediate up, the app keeps the marks (`Board` already holds them) and Fill marks is
  offered from the start.

**What would make it fun:**

- **Sub-goals:** the 27 slices and 243 lines are visible milestones.
- **Feedback when one completes:** the flashes and sounds from `flashes.ts` and `sound.ts`.
- **The cascade made visible:** peers updating across slices as a digit goes in.
- **A cube that fills up.**
- **Saving matters more than on any 9×9.** Nobody finishes in one sitting, and `SavedGame` already
  carries a game across devices.

**How to decide:** build two or three views as a throwaway page, with no backend. Load beginner
cubes exported from `tools/cube-experiment`, and play them. Measure, or at least watch, time to the
first placement, time per placement, and where people get stuck. Decide on the view before
anything in `src/` changes.

---

## Integration

What the experiment worked around, and where each piece lands for real:

| Piece | Where | Notes |
| --- | --- | --- |
| a `cube` geometry kind | `ProxyBuilder.{BuildOfKind,CanBuild}`, `GeometryCatalog`, `CatalogueSeed` | names cells by `x-y-z`, as the tool does, which fixes the ids and the value-string order for good |
| the duplicated y-lines | `src/Core` | either accept them and count options by conclusion, or give a slice a way to use a shared partition under the other type. The second touches `Sudoku.Rows/Cols` and `Cell.Row(sudoku)`, so measure first whether the duplicates actually distort ratings |
| 3D topology | `MultiSudokuProxy`, `CellLayoutDto`, `types.ts` | a third coordinate per cell. The flat `Topology` stays for 2D shapes; a cube has `(x, y, z)` and the views derive their own 2D layouts from it |
| cube generation | `SimpleMultiSolver` or a sibling | whatever answers open problem 1, plus a digger. The tool's `dig` is the starting point; the targeted digger's singles-first cheap pass applies unchanged once a fill exists |
| difficulty | `SolveMetrics`, `Rating`, `RatingRunner` | the options measures above; adding nullable metrics needs no `CurrentMetricsVersion` bump, changing a level formula does |
| the browser's engine | recipe in `GeometryDto.Recipe` | a cube is `kind: cube, block 3x3`, with no origins. Check hint latency in WebAssembly: a cube hint walks 567 partitions |
| the board | `ui/apps/ui-app` | a new board component per [open problem 2](#open-problem-2-seeing-and-playing-it); `SudokuGrid` stays the 2D renderer |
| the builder | `ui/apps/ui-builder` | probably nothing at first: cubes come from a generation run, not hand-authoring |

---

## Milestones

### C0: research (no product code)

- In `tools/cube-experiment`: the 4×4×4 orbit check, a DLX filler, and a timing of random fills on
  the 9×9×9.
- Answer whether random slices extend.
- Settle open problem 1 or narrow it to one approach.
- Re-rate the dug cubes with options counted by distinct conclusion and with a scaled window.

### C1: interaction prototype (no backend)

- A static page with two or three of the candidate views, loading exported cubes. **Built:**
  [ui/labs/cube](../ui/labs/cube/README.md) — the three planes and the 3D overview for the cube, the
  unfolded net and the 3D box for the surface, every slice lit by its easiest move, chain reactions,
  a playtest record. It makes its own puzzles and takes the experiment's pasted.
- Playtest on desktop and on the test phones (Pixel 8, iPhone 17). **Not done**, but reachable now:
  the lab is the player's *Cube Lab* screen, in its build and in every deploy.
- Choose the overview and focus views. **Not done.**

### C2: the engine knows cubes

- The `cube` kind, 3D topology on the wire, the generator, and the difficulty measures.
- Cube puzzles in a store collection.
- `TestEveryGeometryIsDrawable` and friends extended, and `TestPuzzleEngine` covering a cube hint.

### C3: the player plays cubes

- The chosen views as a board component.
- Saving, hints and checks through the existing paths, and a home tile.

### C4: polish

- The 3D overview, slice and line completion effects, and the leaderboard's shape value for a cube.

---

## Open questions

- How many 9×9×9 cubes exist, and are they all affine?
- Can a random 9×9 Sudoku be a slice of a cube?
- Do the duplicated y-lines distort ratings enough to matter?
- What opening width and forced-step count do people actually tolerate? That gives the thresholds
  for the options level.
- Can expert cubes be generated at all? The digger's expert oracle did not finish one cube in 30
  minutes, and nobody may want one.
- **Is key-move play the cube's game?** A playtest of the lab's key-move cubes has to answer it:
  time per key move, where people stop, and whether a cube of five to twelve decisions is a game or
  over too soon. If it is, the sub-cube rule moves into `src/Core` as a cube-only technique with a
  score of its own (the lab's 105 is a placeholder), the digger with it, and the rating gains the
  key-move count beside the options measures in [Difficulty](#difficulty).
- **Points:** `standings.ts` values a shape at one per grid, and a cube is 27 overlapping grids, so
  counting it as 27 would make one cube worth 27 Sudokus. Something like the ~12 Sudokus of
  placements it contains is fairer.
- Is there a phone layout at all, or is the cube a desktop and tablet game?
- Is the surface a product of its own, the cube's beginner level, or neither?
- The lab's board lists every move on offer, which the engine's hint cannot. C2 needs the
  browser's engine to answer that question too, or the lab's copy of the techniques becomes a fork.
