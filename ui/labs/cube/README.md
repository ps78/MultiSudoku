# Cube lab

Milestone **C1** of [docs/cube-plan.md](../../../docs/cube-plan.md): a page with no backend for
playing the 3D Sudoku, to find out which views work and what makes it fun before anything in `src/`
changes. Two shapes:

- **The cube** — the plan's 9×9×9. All 27 axis-aligned slices are Sudokus; 729 cells, each in three
  slices, 36 peers each.
- **The surface** — only the six outer slices: a hollow box whose faces are Sudokus sharing their
  twelve edges. 386 cells, 150 houses. The same idea at a sixth of the commitment.

And two ways of looking at the cube: the **planes view**, the cube laid out flat three slices at a
time with the 3D cube in a corner, and the **Space view** at `#space`, the key-move cube played in
3D one colour at a time (see [The Space view](#the-space-view)).

It is a prototype. It lives under `ui/labs/`, which the pnpm workspace type-checks and tests with
everything else but which `pnpm build` (`./apps/*`) leaves out. It is also **a screen of the
player**: the *Cube Lab* tile on the home screen, at `#cube` and `#cube/space`, which is how it is
deployed and how it is played on a phone — see [In the player](#in-the-player).

## Running it

From `ui/`:

```bash
pnpm --filter cube-lab dev
```

Then open http://localhost:5176. In the desktop app's browser pane it is the `cube-lab` launch
configuration. `pnpm --filter cube-lab test` runs its tests (node, no DOM).

**To playtest, use the production build** — the same page, built and served at
http://localhost:5177 (launch configuration `cube-lab-play`):

```bash
pnpm --filter cube-lab play
```

React's development build costs two to three times as much per click on this board as the
production one (see [Keeping it quick](#keeping-it-quick)), and a playtest's time per placement
should measure the player, not the build.

**A puzzle can be named in the address**, for demos, screenshots and handing a seed round:
`?make=cube&level=beginner&breadth=gentle&seed=7&fill=300` makes exactly that puzzle on arrival and
plays the first `fill` moves of its solve. A page opened that way saves nothing, so following such
a link never costs the game this browser had going (`src/demo.ts`). The Space view takes the same
address with `#space` on the end — `?make=cube&level=keymoves&seed=7#space` — and ignores `fill`.

### In the player

The player depends on this package (`"cube-lab": "workspace:*"`, whose entry is `src/CubeLab.tsx`)
and fetches it only when its route is opened, so the lab is part of the player's build and of every
deploy, costs a visit that never opens it nothing, and is kept for offline use by the player's
service worker like any other asset. Its games and settings stay in the browser under the same keys
as on its own page — which on the Pi is the same origin, so a game started at the old `/cube/`
carries on. It still calls no API and needs no sign-in. A puzzle named in the address works there
too: `/?make=cube&level=keymoves&seed=7#cube/space`. To try it as it ships, build the player and run
its preview (launch configuration `player-preview`, http://localhost:5175).

Its own page (`main.tsx`) and the player both mount it through `CubeLab`, which does three things:

- **It puts the lab in a shadow root.** Both stylesheets were written to own a page: both style
  `button` and `*`, both define `--bg`, `--text` and the symbol palette, and fifteen class names are
  in both. In a shadow root neither reaches the other. So `styles.css` says `:host` where a page's
  stylesheet would say `:root`, `html` or `body`, the theme is the host's `data-theme`, and the host
  fills the window and scrolls itself. Two rules follow for code inside: a listener on the window
  finds where a key was pressed with `composedPath()[0]`, since its `target` is the host; and a
  colour is read with `getComputedStyle` on an element inside the lab, never on
  `document.documentElement`, which inside the player carries the player's colours.
- **It gives the lab a React root of its own**, so that it runs without StrictMode wherever it is
  (see [Keeping it quick](#keeping-it-quick)).
- **It hands the lab a frame** (`src/frame.ts`): the page's one theme, so the toggle in the lab's top
  bar is the player's setting, and where the top bar's links go — `#` and `#space` here, `#cube`,
  `#cube/space` and a *Home* link back in the player.

The player keeps its own button sounds out of it (`data-sound="own"` on the screen, read by
`installButtonSounds`): the lab plays its own, and the player's first press would otherwise open a
second audio device and record every take, which was a frame of a second under a slowed CPU.

## What is on the screen

**The cube** is laid out as an L of three planes — the slices through the selected cell — with the
3D overview or the sub-cube close-up in the fourth corner:

- top left the **z-slice** (rows y, columns x), beside it the **x-slice** (rows y, columns z), under
  it the **y-slice** (rows z, columns x). Side by side the planes share their rows, one above the
  other their columns, so all 36 peers of the cell are on screen and a coordinate stays at the same
  height or column across planes. That is the plan's principle 4: nothing left to memory.
- **The navigator** on the left holds all 27 slices as thumbnails that fill with colour as their
  digits go in. Clicking one takes the selection into that slice.
- **The 3D overview** is the cube as a lattice of points in the digits' colours, the three planes
  through the selected cell drawn faintly in their axes' colours, and every completed slice a gold
  frame — a finished cube is a cage of 27 gold planes. The selected cell's sub-cube is a wire box,
  and so is every sub-cube the sub-cube rule has a move in. Drag to turn it, wheel to zoom, click
  to select.
- **The sub-cube close-up** (the corner's other tab, `V`) is the selected cell's 3x3x3: its three
  layers along the active plane's axis, side by side and drawn as that plane draws them, with every
  candidate; above them the same 27 cells as three plates in 3D, showing one digit only — where its
  copies are and where it can still go; and the nine digits, each with its copies in and, unless
  help is off, how many of its 36 arrangements are left. See [Key-move cubes](#key-move-cubes).

**The surface** is the box unfolded into a cross, each face turned so that wherever two faces touch
in the net their shared edge meets. The edge cells are drawn on both faces they belong to. Its 3D
overview is the box itself, faces and digits, and can be played from.

## Not having to hunt

The plan's worry is the narrow opening: a minimal cube offers a couple of moves at a time and keeps
coming down to one somewhere in 729 cells. The lab answers it four ways.

- **Every slice with a move glows**, in the colour of the easiest move it holds — on the
  thumbnails, on the planes' frames and on the faces. Six colours, easiest first:

  | | Move | What it is |
  | --- | --- | --- |
  | green | Full house | a house with one empty cell |
  | cyan | Cross-hatching | a digit with one place left in a box |
  | violet | Hidden single | a digit with one place left in a line |
  | orange | Naked single | a cell with one candidate left |
  | pink | Elimination | candidates to strike: an interaction, a pair or a triple |
  | lime | Sub-cube | a digit's three places in a 3x3x3 sub-cube — the cube only |

  A beginner puzzle never lights the last three: the engine's beginner band is what can be solved
  with singles alone, and only a key-move puzzle looks for the sub-cube rule. On a board whose
  singles fill themselves, only the moves that would set them off again are lit. **Help** in the
  settings raises or lowers how much is shown: off, slices (the default), houses (the lines and
  boxes a move is in are tinted), cells (the cells it writes in or strikes from are ringed). **Next slice** (`N`) jumps to a slice with the easiest move on offer,
  and the legend's rows jump to one of their kind. **Hint** (`H`) shows one move in full, in words,
  and can play it.
- **The lens.** Select a filled cell, or pin a digit (`Alt`+digit, the row under the pad, or a
  digit in the sub-cube close-up), and every board shows where that digit is and where it can
  still go, counting all 36 peers. A box with one lit cell is a cross-hatch, whichever slices the
  blockers are in.
- **The app keeps the candidates.** They follow from the values; what the player writes is only
  what they strike out (`Shift`+digit, or Strike mode). Candidates are off on screen by default — a
  mostly empty cube is a wall of digits — and `C` shows them.
- **Room to move.** A puzzle can be dug minimal, or *gentle* or *roomy*: clues handed back after the
  dig until no stretch of the solve has fewer than three, or six, things to do. See below for what
  that costs.

## Rewards

The plan's guess is that the cube is tedious where it is a search and satisfying where it cascades.
So every placement is made to be seen spreading:

- the candidates it takes from its peers evaporate in a ripple, nearest first;
- a line or box it completes sweeps gold from the cell outwards; a slice rings out and turns gold
  on the thumbnail and in the 3D cage; the last copy of a digit lights every copy;
- slices that had nothing to do and now have something ping, and are named;
- quick correct moves build a **combo** that climbs a pentatonic scale;
- **chain reactions**: a house a move leaves with one empty cell is filled by the app, and the
  houses that leaves, one beat apart and a step higher each — see below;
- a wrong digit bounces off with a thud rather than standing (it counts as a mistake), so a slip
  in the first hour never surfaces as a contradiction in the third. `Bounce wrong digits` turns it
  off;
- the finish is fireworks, with the 3D cube thrown apart and pulled back together.

### Auto-fill

On the cube about two placements in five are full houses — 256 to 287 of 653 to 676 in the
beginner cubes measured below. Nobody has to look for a full house, so typing every one is
busywork. **Auto-fill** in the settings says how much of that the app does:

- **Off**: nothing.
- **Chains** (the default): the chain a move sets off — the houses it leaves with one hole, and the
  ones those leave — one link a beat, never every full house on the board.
- **Singles**: every single of every kind, everywhere, in waves a beat apart that quicken as they
  go, until a wave comes up empty. On a beginner cube that is the whole cube falling at once; it is
  meant for the key-move puzzles, which always play this way.

Auto-filled cells are part of the move that set them off: one Undo takes the move and everything
it set off back. The playtest record counts them separately, because they are help.

## Key-move cubes

The first playtest — 45 minutes, about 125 cells, cross-hatching all the way — found the cube too
easy to think about and too slow to play: the logic was a 9x9's, and the time went on finding the
move across slices and entering it. A **key-move cube** turns that round. Every single fills
itself, and the player only makes the moves that set the board going again; each is a real
deduction, and the reward is the cascade. *Key moves* on the new-puzzle screen; the cube only.

**The sub-cube rule** is what they are made of. Each 3x3x3 sub-cube holds every digit three times,
no two copies sharing a layer in any direction — three rooks in a cube that cannot attack each
other, 36 ways to place them. Strike the arrangements the candidates rule out: a candidate no
survivor uses goes, a cell every survivor uses is the digit. Its simplest case is already a third
of a beginner cube's cross-hatches (33-37% over three cubes): two copies in, and the third goes
where neither's layers reach — a cross-hatch whose blockers are in *none* of the three planes
through the cell, which is why those felt like hunting, and a glance in the close-up. In general
it is a technique of its own: nine boxes from slices of all three directions at once, with no flat
counterpart, and the engine has nothing like it.

**How they are made** (`dig.ts`): dug with the singles and the sub-cube rule as the oracle and
nothing else, then played through as `rateKeyMoves` plays them — singles settled, and at each stall
the move that sets off the most. A cube is kept at once if the engine's ten techniques alone stall
on it, if every stall has one move that sets something off (no *blind* stall, where two strikes
would have to be made on faith), and if it has at least four key moves; otherwise up to eight
fresh cubes are dug and the closest kept. Over six seeds:

| Seed | Clues | Made in | Key moves | Blind stalls | Opening cascade | Cascades, in order |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 52 | 6.4 s | 10 | 0 | 22 | 8 11 2 16 25 12 68 1 69 443 |
| 2 | 46 | 0.9 s | 11 | 0 | 8 | 2 3 44 18 10 2 13 28 2 91 462 |
| 3 | 50 | 2.2 s | 6 | 0 | 24 | 15 5 2 63 189 381 |
| 4 | 48 | 2.5 s | 10 | 0 | 20 | 25 2 1 4 11 1 70 27 9 511 |
| 5 | 50 | 11.1 s | 12 | 10 | 32 | 7 12 6 3 1 24 60 1 1 2 15 515 |
| 6 | 52 | 8.5 s | 6 | 4 | 58 | 6 6 4 15 2 586 |

Seeds 5 and 6 ran out of tries and kept the closest. Played best, about half the key moves are the
sub-cube rule and half the engine's interactions and pairs, which stay on offer. The last cascade
is most of the cube: the collapse.

**On the board**: the sub-cube close-up opens by itself; the lighting shows only key moves — at the
first stall of seed 2, two of 123 deductions — worked out by playing each deduction forward once a
stall, never during a cascade; the legend says how many of how many; *Hint* shows a key move, the
easiest and nearest; and the playtest record counts key moves and the time between them.

**What a key move is, exactly**: a move of the player's that the app's cascade followed. A
sub-cube placement fills a cell, so the board lights it even when nothing follows; the record only
counts it once something does.

## The Space view

`#space`, or *Space* in the top bar: the key-move cube in three dimensions, built for **seeing the
patterns in space** rather than in slices. Its own game, kept apart from the planes view's cube.

- **The whole cube fills the page in 3D**, and the selected cell's **sub-cube sits beside it close
  up**, turned the same way: drag either and both turn. The cube turns slowly by itself while
  nobody is touching it — a still lattice of dots reads as flat — and stops the moment a pointer is
  over either view.
- **Both show one digit at a time, in its colour alone.** A copy of the digit is a solid ball (a
  clue has a bright rim), a cell where it can still go is a hollow glass bead, and every other cell
  is a grey speck that only marks the lattice. Numbers are never drawn in 3D. The nine colours
  beside the close-up choose the digit (or `1`–`9`); each is a ring that fills as its 81 copies go
  in.
- **Spread** (`S`, on by default) pulls the 27 sub-cubes a cell apart, so the 3x3x3 blocks the
  sub-cube rule reasons about are blocks you can see. Each is a faint wire box; the selected one is
  in the accent colour, a finished one is gold.
- **Every single fills itself** — full houses, cross-hatching, hidden and naked singles — in waves,
  as a key-move cube does in the planes view. In one colour a cascade is the digit's copies popping
  in and its beads shrinking away, wave after wave.
- **Pointing at a cell shows its reach**, in both views at once: its three lines through the whole
  cube in the axes' colours, and — when the digit could go there — a red ring on every bead it
  would take away; when it could not, a red line to the copy that stops it. The close-up draws the
  cell's three layers of the sub-cube, in which the digit sits once each: that is the rule. On a
  touch screen the selected cell stands in for the pointer.
- **With a sub-cube up close, the cube is narrowed to it**: only the cells its 27 can see are left —
  the three rods of 3x3x9 through it, 189 cells — and the other twenty sub-cubes are wire boxes. That
  is everything that bears on where the digit can go in it, and nothing else. The cells fade rather
  than cut. A click inside one of the empty boxes brings that sub-cube close instead; **a click on
  nothing, Escape, or *Whole cube*** (top right) opens the cube up again, with nothing close up. A
  new cube starts that way.
- **The cube is for finding, the close-up for doing.** In the cube a click brings a cell's
  sub-cube up close and a double click plays the digit there; in the close-up a click on a bead
  places the digit, or strikes it in Strike mode (`M`). A right click, or Shift, strikes in either.
  `Enter` plays the selected cell and `X` strikes it. A wrong digit, or a strike of the answer,
  bounces as in the planes view.
- **Help** is *Off*, *Where* (the default: the sub-cubes a key move for the digit is in are lime
  boxes, the colours that have one carry a lime dot, and the close-up says how many of the 36
  arrangements are left) or *What* (and the cell a key move fills gets a gold ring, the ones it
  strikes from red crosses). *Hint* (`H`) shows a key move in words and on both views, a move that
  sets something off first and the digit on show among those; *Next* (`N`) goes to the next
  sub-cube with one.

**Only moves about one digit are offered**, because one colour is all the view shows: the sub-cube
rule, which these cubes are dug for, and the engine's two interactions — a box's places for a digit
against a line through it, which in the cube is a sub-cube's layer against a line. Pairs and
triples are about several digits at once and are left out; a key-move cube never needs them, and
finding them was most of the cost of looking (`space/analysis.ts`).

### Kept smooth

The requirement is that the cubes turn without a stutter, cascade or no cascade. How:

- **WebGL2, written by hand** (`space/gl.ts`): a ball is a square that faces the camera and is
  shaded as a sphere in the fragment shader, a line is a strip a few pixels wide worked out in
  screen space. The balls are painted back to front, sorted each frame by a packed integer key
  with the engine's own numeric sort — a comparator was the largest cost of a frame.
- **React never draws a frame.** It hands each canvas a board; the canvas draws on its own
  `requestAnimationFrame` loop, and only when something moved — the board, the orientation, the
  pointer, an animation — so an idle page costs nothing. The orientation and the cell under the
  pointer live in a plain object both views read (`space/store.ts`), not in React's state.
- **The dear part of a stall runs in a worker** (`space/analysis.worker.ts`): every move played
  forward to see what it sets off, 10-15 ms here and several times that on a phone. On the page's
  thread a change costs the candidates and one sweep for singles, well under a millisecond.
- **Nothing is allocated per frame**: the scene, the instance buffers and the camera are rebuilt in
  place.
- **No `backdrop-filter` over a canvas**: the compositor would blur it again every frame.

Measured on 2026-10-14 in headless Chrome on the production build, on this machine's integrated
Intel GPU, dragging the cube continuously; the frame interval in milliseconds. Chrome ran at
240 Hz here, so 4.2 is a frame on time and anything under 16.7 is a frame on time at 60 Hz.
*Through a cascade* is a key move that fills 88 cells in waves, under the drag:

| | CPU | DPR | p50 | p95 | p99 | Worst | Frames over 20 ms |
| --- | --- | --- | --- | --- | --- | --- | --- |
| idle spin | full speed | 1 | 4.2 | 4.3 | 4.3 | 4.4 | 0 |
| dragging | full speed | 1 | 4.2 | 4.3 | 4.3 | 8.5 | 0 |
| dragging through a cascade | full speed | 1 | 4.2 | 4.3 | 4.4 | 8.5 | 0 |
| dragging through a cascade | full speed | 2 | 4.4 | 8.5 | 12.5 | 12.7 | 0 |
| dragging | slowed 4× | 2 | 8.3 | 8.5 | 12.5 | 12.6 | 0 |
| dragging through a cascade | slowed 4× | 2 | 8.3 | 12.6 | 20.8 | 45.8 | 11 of 769 |

So turning never misses a 60 Hz frame even on a machine four times slower; a cascade on one can
drop the odd frame where a wave's render and its sounds land with a draw.

Inside the player it is the same (2026-10-17, both production builds, dragging at DPR 1 with the CPU
slowed 4×): once the page had settled for twenty seconds, no frame over 16.7 ms in any run, worst
8.3 ms, as on the lab's own page. Within about ten seconds of a load one run in eight dropped two
frames (37 ms at worst), which the lab's own page did not.

| File | What it is |
| --- | --- |
| `space/Space.tsx` | the view: the game, the waves of singles, the actions, the keyboard, the layout |
| `space/View3D.tsx` | one canvas: its draw loop, the pointer, the palette read from the stylesheet |
| `space/scene.ts` | what is drawn, as flat arrays: the cells for one digit, the marks, the boxes; `seenBy`, what a sub-cube up close leaves of the cube; picking, hidden boxes included |
| `space/gl.ts` | the renderer: sphere impostors, screen-space lines, the painter's sort |
| `space/camera.ts` | the orbit camera both views share, and the same projection on the CPU for picking |
| `space/store.ts` | what both views share outside React: orientation, the cell under the pointer, the slow turn |
| `space/anim.ts` | what just happened, as a diff of boards: what went in, what went out, which sub-cube filled |
| `space/analysis.ts`, `useStall.ts`, `analysis.worker.ts` | singles, key moves at a stall in a worker, the hint |

## The model, and where it stands in for the engine

`src/model/` is plain TypeScript over typed arrays, tested in node:

| File | What it is |
| --- | --- |
| `geometry.ts` | both shapes: cells, slices, houses (each once), peers, box-line intersections. Cell ids are `x-y-z` name order, as in the experiment, so a value string from its `dig` pastes in unchanged |
| `solutions.ts` | the experiment's formula cube and its symmetries; a surface is the outside of a cube |
| `moves.ts` | every instance of the engine's ten beginner and intermediate techniques, with the engine's names and scores |
| `solver.ts` | the batch oracle the digger asks, the one-move-at-a-time walk a rating is measured on, a brute-force count for pasted puzzles, and the key-move rating (`settle`, `keyMoveOptions`, `rateKeyMoves`) |
| `dig.ts` | the experiment's digger, plus handing clues back for room, plus the key-move digger |
| `chain.ts` | chain reactions |
| `autofill.ts` | what the board fills by itself, and the waves of a singles auto-fill |
| `game.ts` | the game: values and struck candidates as one board, undo, bounce, the playtest log |
| `playtest.ts` | what the log says: first placement, pace, the longest wait, which colours were used |

**`moves.ts` is a stand-in, and principle 1 of the plan says the answers should be the engine's.**
The engine has no cube kind yet (that is C2), and the board needs more than a hint: every move, to
light the slices it is in. When C2 lands the browser's engine should take this over, through a
call that lists moves rather than one that picks one. **The sub-cube rule is the exception: it is
the lab's own**, not a copy, and if key-move cubes survive playtesting it becomes a cube-only
technique in `src/Core`, with a score of its own — the lab's 105 is a placeholder after the
intermediate band.

Until then it is held to the engine by `experiment.test.ts`, which plays a cube the experiment dug
(`fixtures/experiment-beginner-seed4.txt`) and expects the engine's own rating of it to the step:
beginner, 397 cross-hatchings, 270 full houses and 10 hidden singles. That one puzzle solving at all
is the check that the two number the cells the same way; the counts agreeing is the check that the
techniques are the engine's rules rather than cousins of them.

Puzzles are made in a worker (`generate.worker.ts`). Like the experiment's, every cube is the
formula cube moved by its symmetries — open problem 1 is untouched here.

## What it measured

Made by `makePuzzle` on the development machine, seeds 1 to 3 for each row. *Ready* is how many
cells a single of any kind the level allows could fill; *options* is that, or where nothing is
ready, the eliminations on offer; a *stall* is a step with nothing ready, where only an elimination
moved things on. All from a walk that takes the cheapest move each time, as the engine's solver does.

| | Clues | Made in | Ready at the start | Mean options, first 20 steps | Steps with one option | Longest run of them | Stalls |
| --- | --- | --- | --- | --- | --- | --- | --- |
| cube, beginner, minimal | 53–54 | 0.7 s | 5–13 | 4.3–8.6 | 2–9 | 1–5 | 0 |
| cube, beginner, gentle | 58–67 | 1.0 s | 17–29 | 15–26 | 0 | 0 | 0 |
| cube, beginner, roomy | 66–76 | 0.9 s | 27–37 | 27–31 | 0 | 0 | 0 |
| cube, intermediate, minimal | 48–53 | 1.6–2.2 s | 4–8 | 6–40 | 20–35 | 3–4 | 100–122 |
| cube, intermediate, gentle | 62–72 | 3.6–5.6 s | 16–29 | 10–26 | 10–16 | 1–3 | 61–115 |
| surface, beginner, minimal | 80–89 | 0.15 s | 9–17 | 6–14 | 1–4 | 1–2 | 0 |
| surface, beginner, gentle | 88–97 | 0.17 s | 15–20 | 14–19 | 0 | 0 | 0 |
| surface, intermediate, minimal | 77–83 | 0.4–0.6 s | 9–10 | 6–16 | 16–29 | 3 | 40–55 |
| surface, intermediate, gentle | 94–97 | 0.6–0.8 s | 15–24 | 9–21 | 8–20 | 2–3 | 26–41 |

- **Five to thirteen clues handed back take every forced step out of a beginner cube.** A minimal
  one is not narrow throughout: it narrows in a few places, and a clue that would have opened up a
  few steps later anyway, given early, widens exactly those places.
- **An intermediate puzzle cannot be widened the same way without losing what it was made for.** A
  clue that removes a stall makes the puzzle easier, not roomier. Its widening leaves the stalls
  alone, refuses any clue that would take away more than a quarter of them, and stops after three
  rounds; it halves the forced steps rather than removing them.
- **Full houses are 39–43% of a cube's placements** (256–287 of 653–676) and about 36% of a
  surface's. That is what chain reactions take off the player's hands.
- These are not the engine's numbers: the engine's options count pattern instances within a band,
  this counts cells. The plan's table and this one do not compare.

## The playtest record

**Playtest record** on the right reads the game's log: time to the first placement, time per
placement, the longest wait and when it ended, which colour of move each placement was, and — for
auto-fill on singles — the key moves made, the strikes, and the time per key move. *Copy the log
as JSON* puts the whole log and the puzzle, rating included, on the clipboard, which is the raw
material for the plan's question of which view to keep.

Games are kept in `localStorage`, one of each shape and one for the Space view. Undo history is not
kept across a reload.

## Keeping it quick

The first playtest reported pauses of two to three seconds when choosing a digit and when turning
the cube. Measured in headless Chrome over CDP on a cube 200 moves in, with the CPU slowed four
times to stand for a slower machine (each figure includes the two frames waited for):

| | Before | After, development build | After, production build |
| --- | --- | --- | --- |
| choosing a digit (the lens) | 0.71-0.95 s | 0.24 s | 0.17 s |
| selecting a cell | 1.25-1.76 s | 0.39-0.41 s | 0.19-0.23 s |
| an arrow key | 1.37-1.54 s | 0.60 s | 0.16 s |

At full speed every one is now 30-55 ms, from 100-250 ms. A move was worse than any of these
before, because a chain reaction is a render a beat. What it took, and the rules that keep it:

- **The clock is not state** (`clock.tsx`). The shared stopwatch re-rendered its owner twice a
  second, and here the owner was the whole lab.
- **The cells are a `CellLayer`**: SVG nodes made once and written to where something changed.
  React's development build spent most of a click *creating element objects*, 243 for three
  planes, each with an owner stack and a performance-track entry, even for cells memoisation then
  skipped.
- **The lens is CSS.** A cell carries its value and candidates as classes, the board names the
  lensed digit in `data-lens`, and each digit's colour is written into its own rules. A custom
  property on the board would be inherited by every node under it, and changing it restyled all of
  them; a rule ending in `*` is matched against every element on every restyle.
- **Handlers handed to memoised children are steady.** `jumpTo` changed with the selection, and as
  every thumbnail's click handler it redrew all 27 thumbnails, 81 squares each, on every click.
- **No StrictMode in the lab**: it renders everything twice in development. `CubeLab` mounts the
  lab in a root of its own so that this holds inside the player too, whose root has it.
- **No transition on a cell's fill**: a lens or a selection changes most of the board at once.

## Known gaps

- Desktop first. Below about 1000 px the columns stack into one — the board, the pad as a row of
  nine, the navigator as a strip of nine across — and the surface's net scrolls sideways at a size
  a finger can hit. Enough to playtest on a phone, not a phone design; whether there should be one
  is still one of the plan's open questions.
- The sounds are synthesised on the spot, without the player app's recorded takes, so Firefox can
  clip the front of one under a heavy redraw.
- The symbol palette is copied from the player's stylesheet into `styles.css`.
- In the planes view, finding a key move at a stall plays every deduction forward on the page's
  thread, a few dozen milliseconds on a fast machine. The Space view does it in a worker; the planes
  view could borrow it.
- The Space view needs WebGL2, and says so where a browser does not give it. Its phone layout puts
  the close-up and the nine colours side by side under the cube; like the planes view's, it is
  enough to try on a phone rather than a phone design.
- In one colour, the whole cube a few key moves in is a dense cloud of beads — three hundred places
  for a digit is what the position is. Narrowing it to a sub-cube is the answer so far: 189 cells,
  all of them relevant.
- In the player it is a prototype rather than a feature: its games are kept in that browser only,
  never on the server, and nothing it does reaches the player's record or leaderboard.
