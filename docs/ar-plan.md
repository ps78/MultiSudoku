# Scan plan: checking a printed puzzle through the camera

**Status: done.** Milestones M0–M6 are built and shipped: Scan is on the home screen, reads a
printed puzzle and the handwriting on it from a photo or live through the camera, judges it with the
engine, keeps a proper puzzle in the player's *Scanned* list, draws a hint and the solution onto the
paper, and works with no signal. Each milestone below keeps what was built and what was measured.
What remains is under [Later](#later) — ideas with a sketch, not commitments. Two things were never
closed and are not planned as work of their own: the reader and the frame budget have not been
timed on the phones in the house, and the acceptance set stops at 21 photos of one writer's hand —
so M3's bar for handwriting (no misread entry called wrong) is still not met, and a wrong entry is
worded "wrong, or misread".
Reading pencil marks is **not** planned: marks are tiny digits at camera resolution and will not
read reliably, so they stay what they are now — clutter that reads as an empty cell.

**What it is.** The player points a phone — or a laptop's webcam — at a sudoku on paper. The app
finds the grid, reads it, and says one of:

| What is on the paper | What the app answers |
| --- | --- |
| clues only | a proper puzzle (exactly one solution), an ambiguous one (several), or an impossible one (none, with the clashing clues ringed if there are any) |
| clues and some entries | still on track, or which entries are wrong — and if the clues are not proper, whether the board can still be completed at all |
| a full board | solved correctly, or which cells are wrong |

and offers a **hint** and the **solution**, both drawn onto the live picture so that they sit on the
paper and follow it as it moves.

A puzzle that was read completely and has exactly one solution is **kept**: it goes into the
player's *Scanned* collection, credited to whoever scanned it first, and becomes a puzzle like any
other — saved as it is played, recorded when it is solved, on the leaderboards.

---

## Table of contents

- [Principles](#principles)
- [How it works](#how-it-works)
- [Keeping what was scanned](#keeping-what-was-scanned)
- [Milestones](#milestones)
- [Later](#later)
- [Risks](#risks)
- [Open questions](#open-questions)

---

## Principles

1. **The picture never leaves the device.** Every frame is processed in the browser that took it,
   in a worker. No endpoint receives an image, so there is nothing to store, secure or explain. This
   is the same bargain as solving in the player, and the reason it is affordable is the same: the
   engine is already in the browser. What *does* leave, once, is 81 characters of clues — and only
   for a puzzle that is going to be kept.
2. **The answers are the engine's.** Reading the paper is new code; judging what was read is not.
   Solution count, the answer, the hint and its evidence all come from `Solver` — the WebAssembly
   engine with the server as fallback — so a verdict on paper means what Check means on screen.
3. **A verdict says what it was a verdict *on*.** A misread digit changes the answer, so the reading
   is always shown, cell by cell, before or with the verdict, and any cell can be corrected by a tap.
   "Wrong at r4c7" over a cell the camera read as 1 when the paper says 7 is a bug the player can
   see and fix; a verdict without the reading is one they can only distrust.
4. **Stills first, live second.** Every stage works on one frozen frame before it works on a stream.
   The overlay is projected onto the photo from the start, so going live is "do it again every
   frame", not a second renderer.
5. **9x9 first, and say so.** The reader is built for a standard 9x9 with digits. Other sizes and
   multi-grid shapes are [later](#later), and until then a grid that is not a 9x9 is reported as
   such rather than misread.
6. **No dependency where a page of code will do**, in the spirit of `print.ts` and the icons: the
   geometry is a few hundred lines, and the digit model is a small network run by a hand-written
   forward pass. M0 is where that is checked rather than assumed.

---

## How it works

```
camera ─▶ frame (luminance, 640 px on the long side) ─▶ worker
           │
           ├─ 1. find the grid      adaptive threshold → largest convex quadrilateral → 4 corners
           ├─ 2. homography         corners ↔ the layout's corners (4-point DLT), smoothed over frames
           ├─ 3. rectify cells      sample each cell through the homography to 28×28, trim the lines
           ├─ 4. classify cells     empty · printed 1–9 · handwritten 1–9 · pencil-mark clutter
           └─ 5. vote               per-cell votes over recent frames → a reading with confidences
                                                 │
main thread ◀────────────────────────────────────┘
           ├─ 6. judge              clues = printed, entries = handwritten → Solver (count, solve, hint)
           └─ 7. draw               SudokuGrid's SVG, transparent, under CSS matrix3d(homography)
```

**Finding the grid.** Adaptive threshold on an integral image, contours, the biggest four-cornered
convex outline that is roughly square in perspective, ordered corners. Then a check that it *is* a
9x9: the rectified image should show ten evenly spaced lines each way, heavier every third. That
check is also what refuses a 6x6 or a newspaper's crossword.

**Reading a cell.** A small convolutional network (two or three conv layers, ~50 KB of weights)
classifies each 28×28 cell into 20 classes. The split between *printed* and *handwritten* is what
tells clues from entries, and is the whole of the difference between "unsolved", "partially
solved" and "solved" — the verdicts above are worded on it. **Pencil-mark clutter is a class of its
own and reads as empty**: a partly solved puzzle on paper is mostly small digits in corners, and a
reader that takes a corner 3 for a value turns every honest solve into a wrong one.

The network is trained by `scripts/train-digits.py`, the way the icons and backgrounds are made by
a script and committed: printed digits rendered from a spread of fonts (Helvetica first — it is what
`print.ts` uses), handwritten ones from EMNIST plus our own samples, clutter from synthesised
corner marks, all pushed through the same warp, blur, noise and shadow the camera adds. The weights
are committed; the training data is not.

**Judging.** What gets asked depends on what was read:

- Duplicates in a house are reported first, with no solve at all — the cheapest and most legible
  verdict there is.
- The clues go to `countSolutions` (a new method on `Solver`; `PuzzleEngine.CountSolutions` already
  exists in the engine). **Not `solve(…, 2)`** — see *Known traps*: proving there is no second
  solution has to go through `CountSolutions`.
- One solution: every entry is compared against it, exactly as Check compares.
- None or several: the paper cannot be "right" or "wrong" against an answer that does not exist, so
  the question becomes whether clues plus entries still have a solution, and a full board is checked
  against the rules alone.
- If nothing reads as handwritten but the board is full or nearly so, it is taken as all clues and
  answered that way — a solution printed in the back of a book is a fair thing to point a camera at.

**The hint** is `solver.hint` with the reading as the values and no marks. That is the case the hint
already handles: a cell with no marks keeps the engine's candidates, and a wrong value is reported
before any deduction. The marks on paper are not read — and will not be — so the hint may be one the
player has already made in pencil; that is the accepted cost.

**Drawing on the paper.** The overlay is the shared `SudokuGrid` on a transparent background, laid
out from the `standard-9x9` geometry, with a CSS `matrix3d` built from the homography — a 3×3
projective map is exactly what `matrix3d` can express. So the hint's rings and evidence roles, the
solution's digits and the error callouts are the drawings the player already has, in perspective,
with no second renderer to keep in step. Corners are smoothed with a one-euro filter so the overlay
neither jitters nor lags.

**On a laptop.** The same page: `getUserMedia` asks for `facingMode: 'environment'` and takes
whatever camera there is when that fails. The preview is **not mirrored** — mirroring is right for a
face and wrong for print. Webcams are 720p and fixed-focus, which puts the paper at 30–40 cm and the
grid at roughly half the frame; the reader needs about 20 px per cell, and the on-screen guide says
how close to come. **Freeze** matters most here: holding a sheet steady at a webcam is awkward, and
a frozen frame keeps the overlay while the player puts the paper down and writes.

**The devices it is built against** are the ones in the house: a **Google Pixel 8** (Chrome,
Android), an **iPhone 17** (Safari, iOS) and the laptop's webcam. Two recent phones are a high floor,
so the frame budget is set at **half of what the Pixel 8 can do** — the slower of the two — to leave
room for a friend's older phone that nobody here can test on. The laptop is the floor for picture
quality rather than for speed. What iOS changes:

- The `<video>` needs `playsinline` and `muted`, or Safari takes it full screen and the overlay with
  it.
- Safari has no `BarcodeDetector` (it matters for [L1](#later)), and runs the worker's canvas through
  `OffscreenCanvas`, which it has had since iOS 16.4 — fine for an iPhone 17, and the reason not to
  promise anything older.
- An iPhone 17 has several rear cameras and may pick the ultra-wide close up. Ask for the main one
  (by a `width`/`height` ideal and, if needed, by `deviceId` from the picker) rather than trusting
  `facingMode` alone.
- Safari can ask for camera permission again on every visit; the screen must treat a refusal as a
  normal state with a way to try again, not as an error.

**Camera access needs a secure origin.** The published app is HTTPS and `localhost` counts, so both
work. A phone opening the dev server by LAN address over plain HTTP gets no camera at all — the
launchers need an HTTPS option for that (M0).

---

## Keeping what was scanned

**Which puzzles qualify.** Every cell has a settled reading — read with confidence, or confirmed by
the player's tap — and the clues have exactly one solution. Only the clues are kept, never the
entries and never the picture: the puzzle is what was printed, and whatever was written on it is a
game. A corrected cell counts as read; the server's own check below is what stops a wrong correction
becoming a stored puzzle, since a mistyped clue almost always leaves zero solutions or several.

A board with no empty cell is never kept, even when it is all print: a solution from the back of a
book is worth checking and not worth storing as an 81-clue puzzle.

**Where it lives: the user store, not the corpus — decided.** A collection
is a corpus thing today, and the corpus is the wrong file: `./pi.sh push-db` **replaces** the Pi's
corpus with the one authored on this machine, so a scan stored there would be destroyed by the next
push — the exact loss the two-file split was made to prevent. A scanned puzzle is made where puzzles
are played and cannot be made again, which by the store's own rule ("split by lifecycle, not by
subject") puts it beside `Player`, `PlayerResult` and `SolvedPuzzle` in `UserDbContext`. "A dedicated
collection" is therefore what the player *sees* — a *Scanned* list among the collections — and not a
`Collection` row.

Two new entities, and a migration for `UserDbContext`:

| Entity | Holds | Why separate |
| --- | --- | --- |
| `ScannedPuzzle` | `PublicId` (key), `GeometryId`, `Givens`, `Solution`, the rating, `FirstScannedBy`, `CreatedAt` | one row per *puzzle*: two people scanning the same newspaper get the same puzzle, the same id, and so one leaderboard |
| `PlayerScan` | (`PlayerId`, `PublicId`), `ScannedAt`, `Label` | one row per *player who scanned it*: this is the list each player sees, and the label is theirs ("Zeit, Saturday") |

"Assigned to the user that uploaded it" is `FirstScannedBy` — the credit, shown as *scanned by Anna* —
while `PlayerScan` is what puts it in each scanner's own list.

**The server decides, as it does for everything that is kept.** `POST /api/players/{id}/scans` on
the player surface, first-person like recording a solve, with the geometry and the clues in the body:

1. The id is **computed** by `PuzzleContentHash`, never accepted from the client — the store's rule.
2. **Already in the corpus** (the hash matches a stored puzzle): nothing is copied. The answer is that
   puzzle's id, name and difficulty — "this is *Daily 2026-10-09, advanced*" — and the player opens
   the real one. This was going to be a later item; it falls out of the same lookup for free.
3. **Already scanned** by somebody: add this player's `PlayerScan`, keep the first scanner's credit.
4. **New**: `SimpleMultiSolver.CountSolutions` must say one — the client's verdict is a courtesy, not
   evidence — then a full human solve rates it, the rule the builder's Check keeps: counted before
   rated, never the other way round. A 9x9 rates in a millisecond on average and 285 ms at worst, so
   this is inline, not a job.

It needs a line in `TestSurfaces._writesThatAreNotAdmin` ("keeps a puzzle you scanned, credited to
you"), because it is the first player write that adds a *puzzle* — and a rate limit
(`TestWhatCostsSomethingIsRateLimited`): it spends a solve, and a scan screen that re-submitted every
frame would spend one per frame. A per-player cap per day as well, since the store is now something
a player can grow.

**Playing a kept puzzle** reuses everything that already copes with a puzzle the corpus does not
have, because `SolvedPuzzle` built that path:

- `GET /puzzles/{id}` falls back to `ScannedPuzzle` when the corpus has no such id.
- `StageSolveAsync` already accepts a puzzle "heard of" through `SolvedPuzzle`; `ScannedPuzzle` is a
  third place it has heard of one, and its `Solution` is what a solve is checked against.
- A `SavedGame` already carries its own geometry and givens, so saving, resuming on another device
  and restore points work unchanged once the puzzle has an id.
- Points: the stored rating gives the difficulty and `standard-9x9` the shape, so `pointsOf` needs
  nothing new.

**Ratings go stale like any other.** `RatingRunner` walks the corpus only, so a scanned puzzle's
rating carries its `CatalogueHash` and `MetricsVersion` and is re-rated on read when either is old —
cheap for a 9x9, and there are only as many as people have bothered to photograph.

**Who sees them.** The scanner, and their friends — the circle that already sees solves
(`FriendLibrary.CanSeeAsync`). A puzzle is not a game in progress; it is the thing two friends race
on, and a newspaper's Saturday puzzle both of them scanned is exactly the head to head the
per-puzzle leaderboard is for. A friend's scans appear in the *Scanned* list under the scanner's name.

---

## Milestones

Each one ships something usable, and each one's tests are what the next one leans on.

### M0 — Spike: prove it fits on a phone (a few days)

- Camera on the phone and on the laptop webcam, through the published hostname and through an HTTPS
  dev server (`@vitejs/plugin-basic-ssl`, or a `-Https` switch on `run_player*.ps1`).
- Grid finding and the homography on still photos, in a worker, timed on the Pixel 8 and the
  iPhone 17: the target is **< 15 ms per frame** for steps 1–2 at 640 px on the Pixel 8 — half of a
  30 ms budget, for the phones that are not in the house.
- **Decide** hand-written geometry versus OpenCV.js (lazy-loaded, ~8 MB, cached by `sw.js`). The
  default is hand-written; OpenCV.js wins only if the detection quality gap on real photos is large.
- **Collect the acceptance set**: 30–50 real photos, phone and webcam, good light and bad, clean
  prints, half-solved in pen, full, with pencil marks — and type in the truth for each. This set is
  the bar every later milestone is measured against.

**What was built.**

- **The scan lab**, `#scan-lab` in the player, linked from nowhere and fetched only when opened:
  camera (rear camera preferred, not mirrored, `playsInline`/`muted`, a picker when there is more
  than one, a refusal shown as a state to retry from), capture, a photo from the device, detection
  live on the camera or on a still, a 50-run timing in the worker, a debug view of the ink and the
  flattened grid, and a report to copy. The 9x9 is drawn over the picture through CSS `matrix3d`
  from the start, as principle 4 asks, and it sits on the printed lines.
- **Steps 1–2**, hand-written, in `ui/apps/ui-app/src/scan/` (`image.ts`, `grid.ts`,
  `homography.ts`), run in a module worker (`scan.worker.ts`) that Vite bundles. Block-mean
  adaptive threshold → one-pass union–find labelling → convex hull of each large shape cut to four
  corners → each corner re-taken from lines fitted to the fifth of its two sides nearest it → the
  homography → a look along where the twenty lines of a 9x9 should be. Shapes are tried largest
  first and the first that verifies is the grid.
- **`-Https` on both player launchers**: the dev server on every interface with a self-signed
  certificate, so a phone on the LAN gets a camera.
- **The acceptance set** lives in `Resources/scans/`: `<name>.jpg` and `<name>.json` with the
  corners, the printed digits, the handwritten ones, whether there are pencil marks, and notes. The
  dev server serves and stores it at `/__scans` (`ui/apps/ui-app/scan-set.mjs`), so a phone on the
  HTTPS dev server can photograph a puzzle, have the truth typed in and land both in the repository;
  a photo is never overwritten. "Run the set" in the lab measures the detector against it on the
  device in hand.

**What was measured** (2026-10-09).

- The first eight photos — Pixel 8, newspaper puzzles, two clues-only, four part-solved (one with
  pencil marks and four wrong entries in marker), two complete — with their truth typed in and
  checked by a solver: every clue set has exactly one solution, and every handwritten digit agrees
  with it except those four, which are wrong on the paper. **8 of 8 grids found at 640 px, worst
  corner 0.32 % of the side** against a tolerance of 2 %, with neighbouring grids half in frame and
  last week's 9x9 solutions printed small beside the puzzle in most of them.
- **Steps 1–2 at 640 px on the long side: about 6 ms median in Chrome** on the development laptop
  (i7-11800H), 7 ms at the 95th percentile; 4–5 ms in Node. Labelling and the threshold are most of
  it. Drawing a 12-megapixel photo down to the frame costs another 10 ms, a still's cost only.
- **"640 px" is the long side, not the width.** A portrait photo 640 wide is 850 tall, 1.8× the
  pixels for no gain in cells: the grids in these photos are 260–350 px across at 640 on the long
  side, 29–39 px a cell against the 20 the reader needs.
- **Pages bow.** A newspaper's border is curved by several pixels over a side, so a line fitted
  through the whole side meets its neighbour inside the real corner — 1.5 % of the side on three of
  the eight, the largest error there was until each corner was fitted from the stretch nearest it.
  One homography then puts the middle lines a few pixels off on such a page; the line check forgives
  it, and the per-cell fit in *Risks* is the answer if M1's cells suffer.

**Decided: hand-written geometry, not OpenCV.js.** There is no detection gap to close — nothing was
missed and no corner was off by a tenth of the tolerance — and it is a few hundred lines against an
8 MB download. (The second batch below did find misses; they were fixed in a few lines each, which
is the argument for owning the code.)

**On a phone** (2026-10-09, through `run_player.ps1 -Https`): the camera opens, and *Time 50 runs*
gives **4.8 ms median for steps 1–2**, every step on its own between 0.3 and 1.5 ms — a third of
the 15 ms target, and faster than the laptop. The budget is not where the risk is.

**The second batch** (2026-10-09): thirteen more, saved from the lab on the phone — four completed
puzzles captured from the Pixel 8's **camera stream** (1080×1920 frames, not photos) and nine
pictures with no 9x9 in them, five from the laptop webcam: crosswords, a children's puzzle page,
advertisements, rooms, and a monitor showing the app's own background of tilted sudoku pieces.
Truth typed in and checked as before; every printed set has one solution and is 180°-symmetric, as
newspaper puzzles are, which cross-checks which digits were printed.

- **All nine no-grid pictures were refused**, from the first run on.
- **Three of the four camera frames were missed at first**, and they are the input live scanning
  will feed it. Two causes, both fixed:
  - *The threshold compared each pixel with the mean of its neighbourhood.* In a grid full of heavy
    handwriting the digits drag that mean down until a hairline — a single faint pixel once a
    1080-wide frame is drawn down to 640 — is no darker than the "average", and the thin rules came
    out in pieces. Lowering the contrast did nothing; comparing with the **paper** (each block's
    brightest pixel, averaged over the blocks around it) did.
  - *The line check asked whether any ink lay near each point on a line.* In a full grid the space
    between lines scored nearly as high as the lines, so the window could not be widened to forgive
    a bent page. It now takes each line a cell's length at a time and asks how many points find ink
    at **one** offset: a rule is straight and scores all of them, a digit a few. The window went from
    a fifth of a cell to three tenths, and the thresholds were re-centred on the new scores — lines
    0.92–1.00 on every grid found, at most 0.74 on anything else.
- **20 of 21 right in the browser, worst corner 0.44 % of the side.** The one miss, completed004, is
  a page tilted steeply away and curved: down its left edge the rows are 25, 24, 20, 24, 25, 26, 27,
  29 and 29 px tall, which no single homography fits. That is the curled page in *Risks*, now with a
  photograph; it is a known miss rather than something to tune for. If live scanning shows it often,
  the per-cell fit is the answer.
- The new line check costs about 2 ms where the old one cost 0.5: about 6.8 ms median on the laptop
  for steps 1–2 on a full camera frame.

**Left open from M0**, and only doable with the devices in hand:

- The iPhone 17, and the published hostname once this is deployed; paste the lab's reports here.
- Grow the set from 21 to 30–50: the iPhone, bad light, a clean print, more pencil marks, a
  clues-only puzzle from the camera stream, and a 6x6 if one turns up.

### M1 — Read a printed puzzle from a photo

*Built — see below for what was measured.*

- A **Scan** screen (`Scan.tsx` beside `App.tsx`, a `scan` case in `renderScreen`, a tile in
  `Home.tsx` — behind a setting until M6). Take a photo or pick one from the device.
- Grid, homography, cells, and printed digits only (11 classes).
- The reading drawn **onto the photo** through the homography, with tap-to-correct per cell.
- Verdict for clues: proper / ambiguous / impossible, duplicates ringed. `countSolutions` on `Solver`.
- **Play it here**, offered for a proper puzzle: the clues go through `describe` (already in the
  `Server` the solver uses) to become a `Puzzle` with no id, and `start` opens it like any other.
  The player already guards everything that needs an id — saving, the restore point, recording,
  the leaderboard — on `puzzle.id`, so the board plays with hints, Check and Fill marks and simply
  writes nothing. Until M2 that means **the game is not kept** and **the solve is not recorded**, and
  the board says so before the first move. M1 is behind a setting, so this is a stage of the build
  rather than something a player lives with.
- A **fixture harness**: `scripts/make-scan-fixtures.py` renders puzzles, warps and dirties them, and
  writes greyscale PGM plus a JSON truth — PGM because it is parsed in ten lines and needs no image
  library in vitest. Tests pin grid-found rate, cell accuracy and whole-board accuracy on both the
  synthetic and the acceptance set, so a model or threshold change that makes things worse fails.
- A debug view (`#scan?debug`): threshold, outline, rectified grid, each cell's class and confidence.

**What was built** (2026-10-09).

- **Scan**, `Scan.tsx` at `#scan`, fetched only when opened, with a *Scan a puzzle* tile across the
  foot of the home screen's Play group while the *Trying out* setting is on (off by default). Take a
  photo or choose one; the grid is shown cropped round the paper, and each digit read is drawn in
  the corner of its own cell **on the photo**, through the homography — blue when sure, amber when
  the reader was not (below 0.9), green where the player put it right. A tap on a cell offers 1–9
  and *No clue*. The verdict is reworded on every change: clashes ringed, then impossible,
  ambiguous or proper. *Play it here* opens a proper one through `puzzleFromClues` — no server call,
  so it works offline — and the status line says *Not saved or recorded yet* until the first move.
  `#scan/debug` (a segment, since the router reads segments) adds the ink, every cell as cut, what
  the network was shown and each cell's class and confidence.
- **`countSolutions` on `Solver`**: the engine's `CountSolutions`. The server has no counting
  endpoint for a player, so the fallback while the engine loads is `solve(…, 2)` — the same answer,
  and fast on the only shape that asks, a 9x9. A counting endpoint is the fix if it ever matters.
- **Two resolutions** (`read.ts`). The grid is found at 640 on the long side, as M0 measured it; the
  cells are read from a frame at 1280 through the same homography scaled up. The 640 frame is made
  from the 1280 one in code (`downscale`, a tent filter), so the worker, the tests and the training
  script find the same grid in the same pixels. A plain area average was tried first and lost
  empty002's hairlines; the tent finds 20 of 21 as before.
- **Cutting a cell** (`cells.ts`): each cell sampled edge to edge at 32 px, its contrast against its
  own paper, ink at 0.4 of the board's ink contrast (never below 0.12, which is about what the other
  side of a newspaper reaches), a 3-px band at the edge rubbed out, then any long straight run near
  an edge, then the shapes that reach the middle kept and centred in 28×28. **Nothing is scaled to
  fit**: a digit's size on the input is its size in the cell, which is most of what tells print from
  a hand. A cell with nothing kept is empty without asking the network.
- **The network** (`digits.ts`): conv 3×3 ×8, pool, conv 3×3 ×16, pool, dense 32, dense 11; int8
  weights with a scale per output, 36 KB as JSON. The forward pass is a page of loops, about a
  millisecond a cell.
- **Training** (`scripts/train-digits.py`, numpy only — no torch here, and none needed): 800 drawn
  pictures from `scripts/make-scan-fixtures.py` — newspaper pages with 43 print faces and 20
  handwriting ones, show-through, neighbouring puzzles and text, a tilted, bowed, unevenly lit,
  blurred, noisy, JPEG'd camera, grids 18 to 90 px a cell — cut twice each with jittered corners by
  `ui/apps/ui-app/scripts/extract-cells.ts`, which is `readBoard` itself bundled by esbuild: 77 000
  cells, 14 epochs, about ten minutes on the laptop. The acceptance set is measured, never trained on.
- **Tests** (`read.test.ts`): six committed drawn fixtures (PGM, 2 MB) and, where this machine has
  it, the acceptance set as PGM (`make-scan-fixtures.py --acceptance`, git-ignored), each held to
  the numbers below with a little room.

**What was measured** (2026-10-09), cells cut from where the finder put the grid:

- **The acceptance set: 358 of 359 printed digits read right.** The one miss is a printed 3 on a
  completed board, read as handwriting. Every clues-only and part-solved puzzle reads exactly
  except partial004, where a handwritten 6 is taken for a clue — drawn in amber, and ringed because
  it clashes with the printed 6 in its row, so one tap puts it right. That is the plan's third
  principle doing its job.
- **Handwriting is where it is weak, as expected of M1.** 9 of the 532 handwritten or empty cells
  are read as clues, 8 of them on the completed boards, mostly 1s, 2s and 4s written upright and
  neat. On a completed board that makes the clues impossible as read. Telling the two apart
  properly — real handwriting to learn from, and the pen's colour, which the reader throws away —
  is M3.
- **What fixed the reading was not the network.** The first model read 352 of 359. Half its misses
  were a grid line a few pixels inside the cell — the page bows — joined to the digit beside it, so
  the network saw "5|". Rubbing out long straight runs near the edges before keeping shapes took it
  to 358 with the same pictures and the same network.
- **The drawn fixtures are harder than the newspapers**: 119 of 123 printed digits, and the finder
  misses two of the six — a faint grid at webcam size under heavy handwriting, and a handwritten 4
  across the border. Neither shape is in the acceptance set yet; both are pinned in the test as
  known misses of `grid.ts`.
- **Time, on the laptop in Chrome, per still**: 20–40 ms to draw it at 1280, 25–55 to find the grid
  (the downscale to 640 included), about 30 to cut the cells and 30–80 to read them — a millisecond
  for each cell with ink in it. Two tenths of a second is nothing for a photo and too much for M5's
  every frame; the cut (a sort per cell for its paper level) and the forward pass (plain loops, no
  im2col) are where to look then, and M5 only reads the cells that changed anyway. Not yet timed on
  the phones.

### M2 — Keep what was scanned

- `ScannedPuzzle`, `PlayerScan` and their migration; `POST` and `GET /api/players/{id}/scans`; the
  corpus lookup, the solution count and the rating, all on the server, as
  [above](#keeping-what-was-scanned).
- `GET /puzzles/{id}` and `StageSolveAsync` taught to find a scanned puzzle.
- A *Scanned* list in the player beside the other collections — the player's own and their friends',
  each with its scanner's name — and a label the player can give their own.
- The scan screen keeps a qualifying puzzle as soon as it qualifies and says so ("kept in Scanned"),
  and Play it here opens it **by id** — saved, recorded, on the leaderboard. M1's id-less path goes:
  nothing playable is unkept any more.
- Tests: the surface allow-list and the rate limit, a second scanner sharing the first one's row, a
  corpus puzzle answered by reference and never copied, an ambiguous or impossible board refused
  whatever the client claimed, and a scanned puzzle played to the end and recorded.

**What was built** (2026-10-10).

- **The store**: `ScannedPuzzle` (one row per puzzle: clues, solution, the rating as a JSON
  document, `FirstScannedBy`, `CreatedAt`) and `PlayerScan` (one per player who scanned it, with
  their own label), in the user store, migration `ScannedPuzzles`. The rating is a document rather
  than a row of the corpus's rating table, because that table is keyed by a corpus row in the other
  file and nothing filters scans by difficulty; it carries its own catalogue hash and metrics
  version, and `ScanLibrary.Remeasure` measures it again on read when either is old.
- **`ScanLibrary`** (`src/Api/Services/`) is the whole of the server's half. `KeepAsync` refuses a
  shape other than `standard-9x9` (`ScanLibrary.Shapes`), a full board, and clues without exactly
  one solution — counted with `CountSolutions`, never a two-solution search — then answers in one of
  four ways: `library` (the hash matches a corpus puzzle; nothing copied), `kept` (new: rated with
  the full catalogue, uniqueness included, since the count said one), `shared` (somebody scanned it
  first; this player gets a row, the credit stays) or `again`. The id is the hash of the clues on
  the puzzle type built on the shape — the corpus's own computation, so a page later imported is
  recognised and a scan of a library page is recognised now. **50 new puzzles per player per day**
  (`MaxNewPerDay`), counted on the `(FirstScannedBy, CreatedAt)` index; a scan that adds nothing is
  not counted.
- **Endpoints**: `POST`, `GET /api/players/{id}/scans` and `PATCH /api/players/{id}/scans/{puzzleId}`
  for the label, all first-person. The list is the reader's circle — their own scans and their
  friends', one row per puzzle, named by the reader's own label else a friend's. Keeping has its own
  rate limit, 60 an hour per caller (`ScanPolicy`), beside the daily cap.
- **Playing one**: `GET /puzzles/{id}` falls back to `ScanLibrary.FindAsync`, named with the
  caller's own label. `PlayerLibrary.FindPuzzleAsync` looks in the corpus, then the scans, then the
  copies of solved puzzles, so recording, the leaderboard and restore points take a scan as they
  take anything else; a result, a game and a leaderboard row about a scan carry its rating and say
  `InStore` — openable by id — so the player app asks for it by id and `pointsOf` has a difficulty.
- **The scan screen** keeps a puzzle as soon as it qualifies — proper, every reading settled, and a
  cell left to fill — and says what became of it under the verdict. Tapping an amber digit and
  choosing what was read now *confirms* it, which is how a doubtful reading becomes a settled one.
  *Play it here* is offered only once the server has answered, and opens the puzzle by id; M1's
  id-less path is gone, and so is the board's "Not saved or recorded yet". With no photo open the
  screen lists *Scanned*: the circle's kept puzzles with their difficulty, who scanned them, a tick
  for the ones this player has solved, and *Name* on the player's own. There is no list of
  collections in the player to put it beside — the home screen replaced that — so it lives behind
  the Scan tile.
- **Tests**: `TestScanLibrary` (26) and `TestScans` (4, over HTTP), plus the lines in
  `TestSurfaces`.

### M3 — Read a solve in progress

- The full 20 classes: handwritten digits and pencil-mark clutter.
- The partially-solved and solved verdicts, wrong entries called out with the error callout the
  board already uses, the "taken as all clues" rule for a printed solution.
- **Play it here carries the handwritten numbers across as the player's entries, never as clues**, so
  a puzzle half done on the train is finished on the phone. They are what Erase and Check act on,
  drawn in the entry weight, and wrong ones go across as they are — they are the player's, and
  Check is what finds them. The clues stay exactly the printed digits, which is also what keeps the
  puzzle's id the paper's puzzle rather than a new one per scan. Before M3 the handwriting is not
  read at all, so this is the first milestone where there is anything to carry.
- `start` has no way in for a board that is not a saved game today; this adds one, and it is one
  `edit`, so Undo can take the paper's entries back. If the player already has a game in progress
  on that puzzle, they are asked which board to keep — the one in the app or the one on the paper —
  rather than either silently replacing the other.
- The solve is recorded like any other, with no flag for having started on paper. A puzzle can
  already be printed, solved on paper and typed in, so marking the scanned route would single out
  the honest way of doing the same thing.
- Acceptance: on the real set, no clean print misjudged, and wrong-entry calls correct on the boards
  written in pen. Pencil is best effort and the screen says so.

**What was built** (2026-10-10).

- **Twenty classes** (`digits.ts`): empty, printed 1–9 (classes 1–9), handwritten 1–9
  (`HANDWRITTEN + d`, 10–18) and pencil marks (`CLUTTER`, 19), which read as an empty cell. The
  network is M1's with a wider dense layer (48 rather than 32), 54 KB. Pencil marks turned out to be
  mostly the cutter's job rather than the network's: `cells.ts` keeps only ink that reaches a cell's
  middle, so of 120 000 training cells with ink only 186 were marks — the rest never reach the
  reader at all.
- **Drawing** (`make-scan-fixtures.py`): a solver pencils in none of the grid or up to half of it,
  in one of two styles — a keypad of nine, or a row along the top — and an entry is often written
  over the marks, as on partial004. The committed fixtures are not redrawn.
- **Judging** (`judge.ts`): the clues first, as before, then the handwriting. Against the one answer
  when there is one: *solved*, *on track*, or the wrong entries ringed. Against the rules when
  there is not: entries that repeat a digit are ringed, then a full board is *valid*, and otherwise
  the clues and entries are counted again — *stuck* or *still completable*. A board printed full is
  taken as all clues and called a correct solution (or its clashes ringed), and is never kept.
- **The Scan screen** draws an entry as an outlined tile beside the clues' filled ones; the
  corrector has *Printed* and *Written in* over one row of digits, and *Nothing*. A wrong entry is
  worded "wrong, or misread: tap it to check what was read" — see the numbers below for why.
- **Carrying on**: *Play it here* reads *Carry on here* when there is handwriting, and the entries
  go onto the board through `start`'s new fourth argument (`paperBoard` in `saves.ts`) — as entries,
  wrong ones included, over the puzzle's own clues, as **one step** on the undo stack. When there is a
  game of it in progress already (`hasProgress`: an entry or a mark beyond the clues), the screen
  asks *the one on paper* or *the one in the app*; taking the paper's keeps the app's one Undo away.
- **Deleting a scan**, added beside M3: *Delete* on each of the player's own rows in Scanned, asked
  with `window.confirm` like the app's other deletions. `DELETE /api/players/{id}/scans/{puzzleId}`
  (`ScanLibrary.DeleteAsync`) takes the player's own row, their game in progress and their restore
  point on it — which would otherwise name a puzzle they asked to be rid of, and could no longer be
  recorded once it was gone. The puzzle itself goes only when no other player lists it and nobody
  else has a game of it, alone or together, so one player's delete is never a friend's loss; the
  first scanner's credit stays with it. Solves stay, through their `SolvedPuzzle` copy, as for a
  puzzle deleted from the library. A puzzle deleted on the day it was kept stops counting against
  `MaxNewPerDay`, which is a cap on what the store holds; the rate limit still bounds the solves.
- **Tests**: `judge.test.ts` (every verdict), `saves.test.ts` (`paperBoard`, `hasProgress`),
  `read.test.ts` (handwriting and the wrong-entry calls on the acceptance set, with a small
  backtracking solver of its own since vitest has no engine), five in `TestScanLibrary` and one in
  `TestScans` for deleting, and the line in `TestSurfaces`.

**What was measured** (2026-10-10), on the acceptance set through the app's own pipeline:

- **Print: 359 of 359**, up from 358, and 7 cells taken for clues that are not (9 before).
- **Handwriting: 235 of 284 (83%)**, one cell read as an entry that has none. The drawn handwriting
  held back from training reads at 87%, so the gap to real hands is there but is not the whole
  story; 3 read as 5 and 1 read as 7 are most of it.
- **The acceptance bar is not met.** The six part-solved and completed boards whose clues read clean
  have no wrong entry on the paper, and 24 misread entries are called wrong between them — many at
  full confidence, so amber does not catch them. No entry that is really wrong is missed. That is
  why a wrong entry is worded as *wrong, or misread*, and why the reading is always on show.
- **A wider network made it worse.** 12/24 convolutions and a dense layer of 64 over 1 800 pictures
  read the drawn handwriting at 92% and the real at 78%, print at 358, in twice the bytes: it learns
  the twenty script fonts better, which is not the problem. **Real handwriting is** — EMNIST's
  digits, which this plan named from the start, or samples written in the house — and that is the
  next step for M3. Pen colour, which the reader throws away, is the other lever.
- partial004, the one board with wrong entries on it, was still not judged as it read: a
  handwritten 7 at r3c2 and 9 at r4c2 are taken for clues, and the clues come first. Two taps on the
  photo put it right, and then its four wrong entries are the judge's to find.

**EMNIST, and the hands it does not have** (2026-10-10, the same day).

- **`scripts/fetch-emnist.py`** fetches EMNIST Digits (the Hugging Face copy `ernestchu/emnist-digits`,
  as parquet; needs pyarrow) and keeps the training split's 1–9 — 216 000 digits by thousands of
  writers — in `.run/emnist/digits.npz`. Not committed and not shipped: it is what the reader learns
  from, as the fonts are. Its test split is never fetched.
- **They are drawn onto the page, not fed to the network.** EMNIST's digits are scaled to fit their
  box, and the reader tells print from a hand partly by size in the cell — `cells.ts` never
  rescales. So `make-scan-fixtures.py --train` writes the entries *with* them, through the same
  camera and the same cutter as everything else. The committed fixtures do not use it.
- **EMNIST alone did not help: 228 of 284**, and a wider network on it 235. Looking at the misreads
  said why. EMNIST was written in America, and the acceptance set's hand is continental: a 1 with a
  long flag, read as a 7; a 3 with a flat top, read as a 5 or a 9; a crossed 7. So the drawing grew
  a third hand, **European digits as pen strokes** (`EUROPEAN` in `make-scan-fixtures.py`): two or
  three ways of writing each digit, one chosen per writer and kept for the page, with the pen's
  width, the slant and an unsteady hand varied. Pages are now 45% EMNIST, 35% strokes, 20% fonts.
- **The cutter changed with it** — so this was a retrain, as AGENTS.md says it must be. A cell whose
  ink is fainter than the print's gets a threshold from its own ink, and shapes are found on the ink
  grown by a pixel, so a pen stroke the threshold broke stays one shape. Before, a light 7 could
  reach the reader as its top bar alone.
- **The network is wider**: 12 and 24 convolutions and a dense layer of 64, 105 KB, twice the
  arithmetic. Wider was worse when the only handwriting was twenty fonts — it learnt them — and
  better once the handwriting was varied enough to need it. The forward pass in `digits.ts` was
  rewritten to pay for it: the input padded once and each of the nine taps run along whole rows,
  rather than every tap of every pixel asking whether it fell off the edge. The same answers, and
  reading partial002's 47 written-in cells in Chrome went from 300–400 ms to about 95.

| | printed (of 359) | taken for clues | handwritten (of 284) | misreads called wrong |
| --- | --- | --- | --- | --- |
| fonts only (M3 as first built) | 359 | 7 | 235 | 24 |
| EMNIST added | 359 | 10 | 228 | — |
| EMNIST, wider network | 359 | 6 | 235 | — |
| EMNIST, European strokes, new cutter, wider network | **358** | **6** | **249** | **19** |

- **A caveat on that last number.** The European styles were chosen by looking at the acceptance
  set's misreads. No photo of it is trained on, but it steered what the drawing contains, so it now
  measures the reader a little kindly — and it is one or two people's handwriting. A second
  writer's pages in the acceptance set are what would say how much of the gain is general.
- **What is left** is mostly that one writer's tall Z-topped 3 and hooked 7, and digits written so
  large they run into the grid lines and are clipped. The pen's colour, which the reader still
  throws away, would separate a blue entry from black print outright and is the next lever.

### M4 — Hint and solution, on the still

- **Hint**: `solver.hint` on the reading, drawn in perspective with its evidence roles; the "why?"
  leads to the technique's Learn page and back to the scan, the way it does from a board.
- **Solution**: offered only when there is exactly one. One cell at a time (tap a cell to see its
  value) or the whole board, entries the reading disagrees with drawn as errors rather than covered.

**What was built** (2026-10-10).

- **The overlay is the board's renderer now**, as *Drawing on the paper* intended: `SudokuGrid`
  takes `overlay`, which draws no cell backgrounds and no lines, fills the view box with no margin,
  fades a cell by washing it over in white, and puts a white rim round values and chains. **Paper is
  light whatever the theme**, so overlay colours are the light palette — the fallback in each
  `var(…)`, the way `print.ts` draws a PDF — rather than the theme's. The Scan screen lays it under
  its reading (which stays on top and takes the taps) in the same `matrix3d` projection.
- **Hint**, `scan/help.ts` → `drawHint`: `solver.hint` with the clues and entries as the values and
  no marks, so every empty cell keeps the engine's candidates, exactly as a board with no marks does.
  A wrong entry comes back first and is ringed in the error colour. Otherwise the pattern is the
  board's "more…" — the conclusion stage of `buildStages`, with what the argument is not about faded
  — and since the paper's pencil marks are not read, the engine's candidates are pencilled into
  the empty cells the argument covers so that the candidate roles have something to sit on. The
  changed cells are ringed as a board's hint is. The line under the photo names the technique and
  its note; **why?** opens its Learn page.
- **Coming back from why?** The board survives that trip because it is state above the routes; a
  scan is a screen of its own and would not. So *why?* puts the photo (as its file), the reading as
  corrected, the hint and the answers on show by in the module, and the next Scan to open takes
  them back — once. The photo is measured with `createImageBitmap`, as the reader decodes it,
  rather than an `<img>`'s `decode()`, which waits for a hidden page to be shown.
- **Solution**: *Show a cell* turns a tap on the photo from correcting a reading into showing that
  cell's answer (and again to hide it), with a line saying what the cell holds — printed, right as
  written, or "the answer is 3, not the 7 read there — wrong, or misread". *Solution* shows every
  answer. `answersToDraw` draws only into cells blank on the paper: a right entry needs nothing over
  it, and a wrong one keeps the verdict's ring rather than being covered.
- Offered only on a proper puzzle that is not yet solved. Nothing is counted: a scan is not a game,
  and its hints are nobody's record.
- **Tests**: `help.test.ts` (the wrong-entry ring, a pattern's fading, pencilling and target, a
  technique that annotates nothing, which cells get answers, and the per-cell wording).
- **Not done**: following the paper as it moves is M5's; on a still the projection is fixed.

### M5 — Live

- The video loop: `requestVideoFrameCallback`, `createImageBitmap` transferred to the worker, frames
  dropped rather than queued when the worker is busy.
- Detection every frame; **classification only when the grid is steady**, and then only the cells
  whose rectified patch changed or whose vote is still undecided. Votes per cell across frames, so a
  reflection in one frame does not flip a verdict.
- Tracking: the overlay follows the paper, holds for a moment when the grid is lost, then fades.
- **Writing on the paper while the camera watches** updates the verdict: write the hinted digit and
  see it accepted. That is the moment the feature is for.
- Freeze/unfreeze, camera picker when there is more than one, torch where the device offers one.

**What was built** (2026-10-10).

- **Live on the Scan screen**: *Use the camera* puts the camera's picture where the photo goes, shown
  whole rather than cropped (a crop that followed the paper would move the picture under it), never
  mirrored, with the reading, the verdict, the hint and the solution exactly as on a still — the
  live reading is handed to the rest of the screen in a still's shape, so there is one screen and
  not two. The camera is `useCamera` in `scan/camera.ts`, shared with the scan lab: the rear camera
  at up to 1920×1080, a picker when there is more than one, *Light* where the track says it has a
  torch, and a refusal kept as a state to try again from.
- **The loop** (`Scan.tsx`): `requestVideoFrameCallback` where there is one, `createImageBitmap`
  handed to the worker, and a frame dropped when the worker is still busy. Nothing runs while the
  page is hidden, because neither callback fires then.
- **`track` in the worker** (`scan.worker.ts`): the grid found in the frame drawn at 640, as M0
  measured; and on a steady frame the same bitmap drawn at 1280 and its cells cut through the same
  homography, as a still's are. **Only the cells that changed are shown to the network.**
- **`LiveTracker`** (`scan/live.ts`), which holds what the frames agree on and touches no pixels:
  - *align* — the corners are put in the order they had last frame, so a phone turned past 45°
    does not renumber the cells under the votes.
  - *steady* — cells are read once no corner has moved more than 2% of the side for two frames.
  - *changed* — a cell is classified again only when its input differs from the one last
    classified there, or its votes are undecided; otherwise it votes again with what it said.
    The comparison is blurred and at the best of nine one-pixel shifts: a cut cell is centred a
    whole pixel at a time, so compared straight a half-pixel wobble came to 0.3–1.3 of the ink on
    the drawn fixtures, and compared like this to under 0.3, while two different digits come to 0.4
    and up. The threshold is 0.35. On a steady drawn fixture a frame classifies 0–3 cells of 81.
  - *votes* — the last five readings per cell, decided when three agree; an undecided cell is drawn
    as a doubt, which also keeps the puzzle from being kept. One frame of glare is outvoted; a digit
    written while the camera watches wins on the third frame after it appears.
  - *lost* — fifteen frames in a row with no grid forget the votes, and the screen forgets the
    corrections, the hint and the answers on show with them: the next grid may be another page.
- **Following the paper**: `Follower` puts the corners through a one-euro filter each, holds the
  drawing where the paper was for half a second once it is not found, then fades it over 0.4 s. The
  fade is timed from when it began, so a device slow enough for one frame to span both still shows it.
- **Writing while it watches**: a hint's placement written on the paper turns the hint into *That
  is the one: row 3, column 4 is 7* — unless the verdict rings that cell. A correction made live
  lasts until the cell's reading settles on something else, which means something new was written
  there.
- **Freeze** pauses the video and the reading; the overlay stays and takes taps, the paper can be put
  down and written on, and *Go on* picks up where it was. *why?* from the camera puts the frame on
  show by as a photo, so the trip to Learn comes back to a still.
- **Keeping** waits for the clues to have read the same for 1.5 s (`KEEP_AFTER_MS`) as well as for
  every cell to be decided: a reading still settling can pass through a proper puzzle on its way to
  the right one, and keeping that would spend a solve and a place in the list.
- `#scan/debug` live shows the frame rate, where each frame's time goes, how many cells were
  classified and every cell's vote.
- **Tests**: `live.test.ts` (15) — the votes, the change measure, alignment, steadiness, glare,
  a digit written mid-stream, losing the grid, the one-euro filter and the fade — and a drawn
  fixture read frame by frame through the tracker with a wobbling grid, which must come to what a
  still read of it says and stop asking the network about nearly anything once it has.

**What was measured** (2026-10-10), on the laptop in Chrome with a newspaper photo fed in as a fake
camera: about 85 ms a steady frame in the worker — 13–18 drawing at 640, 11–16 finding, about 47
cutting the cells at 1280 and 7–9 reading the two or three that changed — so about eleven frames a
second, and about 30 ms on a frame that is not steady. **The cut is now the cost**, as M1 predicted:
a sort per cell for its paper level and its ink, 81 cells every steady frame whether or not anything
changed. A histogram in place of the sorts, or cutting only the cells whose patch moved, is where to
look; both are changes to `cells.ts`, and so a retrain. Not yet timed on the phones.

### M6 — Ship

- Off the setting and onto the home screen. The model cached by `sw.js` beside the engine, so a scan
  works with no signal.
- Low-end budget: lower resolution and frame rate when frames are slow, measured not guessed.
- The verdict also as text and sound (`sound.ts`), not only as colour on the paper.
- Rows in AGENTS.md's *Where things live* for the scan pipeline, the model, the fixtures, the
  training script and the scanned-puzzle store, and a *Scanning* section with the rules above.

**What was built.**

- **On the home screen.** The *Scan a puzzle* setting is gone; Scan is the fifth tile of the Play
  group, across both columns — a way into a puzzle, the one you bring yourself, which answers the
  open question of where it lives.
- **Offline.** `keepScannerOffline` (`scan/offline.ts`) fetches the Scan chunk and the worker —
  which carries the weights — once an installed app is idle and controlled, so `sw.js` keeps them
  as it keeps any fingerprinted asset; without it they were first fetched the first time somebody
  opened Scan, which may be the moment there is no signal. The worker is fetched by its URL
  (`?worker&url`, which `scanner.ts` starts it from too), never started. Checked in `vite preview`:
  all four files are in the cache before Scan has been opened.
- **The budget** (`FrameBudget` in `live.ts`). The median cost of the last eight frames that read
  the cells decides the rung; over 150 ms steps down, under 60 ms back up. Only reading frames
  count, because a frame of moving paper only finds the grid and is cheap anywhere. The rungs, and
  what each was measured to cost the reading on the acceptance set (2026-10-10):

  | Rung | Finding at | Cells cut at | Cells read | On the acceptance set |
  | --- | --- | --- | --- | --- |
  | 0 | 640 | 1280 | every steady frame | 11 of 12 grids; 359/359 clues, 251/284 entries |
  | 1 | 480 | 960 | every steady frame | 11 of 12; 358/359, 251/284 |
  | 2 | 480 | 960 | one frame in two | as rung 1, seen half as often |

  Finding at 400 lost a grid, which is why nothing goes below 480. The cut itself costs about the
  same at every size — about 24 ms in node, per cell rather than per pixel — so what a smaller frame
  saves is drawing it, and what reading one frame in two saves is the cut. Still slow on the last
  rung, the loop rests half a frame's cost between frames, so the worker is busy two thirds of the
  time and the page still answers a tap. The tracker and the overlay see corners at 640's scale
  whatever the rung, so stepping moves nothing on screen. The debug line says which rung is in use.
- **The verdict heard and said.** Check's `success` for a reading that is right so far, `fail` for
  clashing or impossible clues or a wrong entry, nothing for what is merely unfinished; once per
  board read, and live only once the board has read the same for `KEEP_AFTER_MS`. The verdict's
  banner is a status region, so a screen reader says it.
- **AGENTS.md** has rows for the budget, the verdict's sound and the offline scanner, and a
  *Scanning* section.

---

## Later

**L1 — The app's own prints carry their identity.** A QR code in the corner of the page `print.ts`
writes, holding the puzzle id and geometry id. Then the scanner knows the exact layout and the clues
before it reads a thing, which is what makes **multi-grid shapes** possible: fitting a known figure to
the picture rather than discovering one. Needs a QR encoder in `print.ts` (hand-written, small) and a
decoder in the scanner (`BarcodeDetector` where the browser has it — Chrome on Android — and a small
JS decoder where it does not, which includes Safari and Firefox).

**L2 — Other sizes.** 6x6 and 4x4 are a different line count and fewer classes; 16x16 needs letters
in the model and more pixels per cell than a webcam gives a whole sheet.

**L3 — Scans into the corpus.** If the scanned puzzles turn out to be worth having in the builder —
in a generated set, a challenge — an importer can read them out of a pulled user store
(`pull-db-user`) into a corpus collection. The user-store row stays the original and the corpus copy
is one an import can always make again, so `push-db` replacing it loses nothing.


---

## Risks

| Risk | What contains it |
| --- | --- |
| Handwriting is far less reliable than print | Correction by tap; the reading is always shown; acceptance set with real handwriting; pen first, pencil best effort |
| Pencil marks read as values | A clutter class trained for it; marks are small and off-centre, which the network sees |
| Laptop webcams: low resolution, fixed focus, glare | Freeze; guidance on distance; measure on the acceptance set's webcam photos, not just the phone's |
| Older phones too slow for live | Stills work from M1; live drops frames rather than queueing them, and reads only the cells that changed, so it degrades frame rate before it degrades reading |
| A curled or folded page is not a plane | One homography is wrong for it; acceptable for a first version — flatten the page. A per-cell grid fit from the detected lines is the fix if it matters |
| No camera on a plain-HTTP origin | HTTPS dev option in M0; the published app is HTTPS already |
| A misread puzzle is kept | The server counts the solutions itself, and a misread clue almost always breaks uniqueness. One that does not is a real, proper puzzle — just not the one on the paper — and the player saw the reading before it was kept |
| A player fills the store | A rate limit and a daily cap per player; 81 characters per puzzle; duplicates share one row |

---

## Open questions

- ~~**Should the hint know what the paper's pencil marks already say?**~~ — no. Marks are not read
  and will not be, so a hint on paper may offer a step already pencilled in. That is accepted.
- **Is a scan's credit worth more than a name?** *Scanned by Anna* costs nothing; anything more — a
  count of scans, points for finding puzzles others go on to solve — belongs in
  [the social plan](social-plan.md), not this one.
- ~~**Where does the scan tile live**~~ — the home screen's *Play* group, as its fifth way into a
  puzzle (M6).
