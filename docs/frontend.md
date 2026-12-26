# The front ends

What the builder and the player do today, why they work the way they do, and what is left.

## Roadmap: the frontend

Both views now exist and talk to the core through the API. What each one does today, and what is
left.

### Builder — desktop, `ui/apps/ui-builder`

The authoring and inspection tool. Dense, mouse-driven, assumes a wide window.

**Working:** pick any of the seven built-in geometries, or compose one of your own out of one to
ten grids and keep it — **Shapes…** opens an editor where grids are dragged about a block at a
time, a saved shape opens back onto the canvas when it is clicked and can be rearranged until
puzzles depend on it, each shape carries a five-character short name that the libraries show against
every puzzle built on it, and a shape saved there is in the geometry picker straight away; browse and open the
bundled corpora a hundred at a time,
filtered by difficulty and shape; edit cells by clicking and typing, with candidates recomputed by
the core on every change; brute-force solve with a verdict on how many solutions exist; human-solve
and read back the difficulty, the per-technique counts and the whole path; select a step and see
exactly which cells it touched highlighted on the grid; read a board as colours rather than as
digits.

Opening a rated puzzle shows what it cost straight away — the scores, the effort and the techniques
it took, read back from the store. Only the path needs **Check**, because only the path is not
stored: it is one entry per changed cell and means nothing away from the board it was measured on.

**Naming.** A puzzle's id is the first 16 characters of its content hash, which is the right identity
and tells you nothing, so a library of your own reads as a list of hex strings. The ✎ beside a row
gives a puzzle a label, and the label is then shown wherever the id would be — the listing, the
toolbar, and the header over the board in the player. Clearing it brings the id back. A label that
is a date is what the player's daily and weekly challenges are addressed by.

Unlike deleting, naming is allowed on an imported puzzle. The label is a column of its own rather
than a use of `Puzzle.Name`, precisely so that it can be: Name is what the corpus called the puzzle
and the next import rewrites it, while nothing but a person writes the label. It is not part of the
content hash either, so naming a puzzle leaves it the same puzzle at the same url with its ratings
intact.

**Listings come back by name.** The puzzles somebody has named sort first, in name order, and
everything else follows in the order it was stored — so a collection nobody has named anything in
reads exactly as it always did, and one whose labels are dates reads as a diary. The order can be
changed to stored order, newest or oldest first, easiest or hardest first, or any of the cost
orderings that were already there. "Easiest first" is the level the label shows with the cost of the
solve breaking ties inside it; like the other orderings that read a rating, it reaches only the
puzzles this catalogue has measured.

Every stored puzzle also carries when its row was written, shown beside the clue count for whatever
is open and in the tooltip of every listing row. It is the age of the row rather than of the puzzle:
the three million imported ones all share the timestamp of the import that brought them in.

**Deleting** works on what this installation made: a puzzle row in an editable collection carries
an × that removes the puzzle, its ratings and its place in every collection, asking first. A puzzle
an importer owns has no button and is refused by the server if asked anyway — the next import would
put it back, which is the argument that already stops one of its collections being renamed. That is
also the way out of "this shape has puzzles stored against it": delete them, then the shape goes.

**One importer hands its collection over, and it is worth saying why.** The eighteen bundled
5-cross puzzles come in as *5-cross puzzles*, and that collection is editable like any the user
made. The rule protecting a corpus is not "an importer wrote it" but "the next import would undo
whatever you did to it" — and there is no next import of these unless somebody asks for one, since
they are a folder of files in this repository rather than a set that gets refreshed. So renaming
and deleting them is the user's, and `multisudoku import --source cross5` is how they come back.
An importer now declares this per collection, and every other one still says no.

The shape editor takes the whole working area, so the button that opens it is the button that
closes it — it reads **Shapes…** and then **‹ Library** — <kbd>Esc</kbd> leaves as well, except
while the name box has the focus, and the board's own actions are disabled while it is open so the
toolbar cannot be mistaken for the board's.

**Check** rates a draft as soon as it finds one solution, and **Save** keeps that measurement. The
rating used to die with the draft — the puzzle it described had no identity yet, so there was
nothing to attach it to and saving produced an unrated row. The measurement is now held by
`RatingMemo` until saving gives the content an id, which is cheaper than re-running a solve whose
answer is known: on a cross puzzle that is up to half a minute to arrive at the same number.

**Making puzzles** is the panel under the library, and it is a different shape of thing from
**Build** on the toolbar: Build tightens the one board in front of you, this makes a number of new
ones at a difficulty. Pick a shape, a target and a count, press Start, and they arrive in the
collection marked as the save target, each already carrying the rating that decided it matched.

Below expert the generator is aimed: `CreateTargeted` digs a puzzle down to the wanted band and
stops there, so a beginner or intermediate run is about one attempt per puzzle whatever the shape. A
beginner 5-cross 9×9 takes around 125 ms, where sampling for one was not a thing you could sit
through. Expert has no digger — an expert puzzle wants to be minimal, which is what `CreateRandom`
already makes — and still reaches its target the old way: make puzzles and discard the misses. Four
consequences the panel is built around:

- **It uses every core.** Attempts are independent, so there is a worker on each with its own
  solver out of `SolverPool`. A 16-core machine made three intermediate 9×9s in one second.
- **It can be stopped, and stopping loses nothing.** Each puzzle is stored the moment it matches.
- **A dug puzzle is not minimal, and that is the point.** Digging stops on arrival at the band, so
  the clues it could have gone on removing are still there. That is what an easy puzzle *is*: a
  minimal puzzle is the hardest presentation of its solution grid, and asking for a gentle one out
  of a pile of minimal puzzles was always going to be a long wait.
- **An expert target may be out of reach, and that cannot be detected** — an expert 4×4 does not
  exist, and a run looking for one is indistinguishable from one that is about to succeed. So the
  panel reports what the attempts turned out to be instead: 268 000 attempts, all beginner, is the
  answer. This is now only about expert; every other level arrives or says it cannot.

The target is matched as the word a rating is *labelled* with, so asking for `intermediate` and then
filtering the library by `intermediate` are the same question. That is `SolveMetrics.Level` and not
`MaxLevel`, and the two do not pick the same puzzles — many 9×9s have `MaxLevel = Beginner` and
`Level = Intermediate`, because effort can raise a level and never lowers one. `multisudoku generate`
used to match `MaxLevel` and now matches the label as well, which it had to: a digger aiming at
intermediate hands back exactly such a puzzle, and the old test would have called it a miss and then
never found anything else.

**Left to do:**

1. **Irregular geometry authoring** — compositions of standard grids can be laid out and stored
   (see [Composed shapes](engine.md#composed-shapes)); drawing a block by hand, as jigsaw needs, cannot.
   See [Missing pieces](development.md#missing-pieces).
2. **A richer difficulty score** computed from the path.
3. **Undo/redo** over the edit history.

### Player — desktop and mobile, `ui/apps/ui-app`

**Working:** open the app on a home screen of tiles — what you were in the middle of, four ways
into a new puzzle, the explanations — and get into a game in two or three taps; enter digits with a
number pad sized to the symbol set or with a keyboard; take marks (see below); move the
selection with the arrow keys; undo, right back to the start; ask for a hint, which rings the
cells the next technique would change — landing on them and pulsing, so they are found at a glance
on any board; check the board against the real solution and see which
entries are wrong; read the board as colours rather than as digits; leave a puzzle and come back to
it, board, marks, undo stack and clock intact.

#### The home screen is a few questions, not a library

**All but the daily read their collections out of the store by name.** A collection whose name
begins *Weekly Challenge* is a weekly shape, one beginning *Monthly Challenge* is a monthly one,
and one beginning *Surprise* is a bag — in every case called by whatever is left of the name once
the prefix is off it. Before that each screen held a list of three — clover/cross/triple, and
9x9/12x12/16x16 — matched by word, so adding a fourth of either meant deploying the app, and a
collection named anything the list had not anticipated was invisible while sitting in plain sight
in the collection listing. The cost of the convention is that the name carries the meaning:
renaming a collection renames the row, and taking the prefix off it takes the row away. The daily
challenge is still one named collection, because a family of dailies is not a thing.

**Each family is listed smallest figure first**, by the cell count of the geometry its puzzles are
laid out on, and never in the order the store lists collections. That order is by id, and an id is
fixed when a collection is made: moving a collection between families by renaming it — the twin
from the surprise bags to the weekly challenge — kept its `surprise-…` id, which put it at the head
of the weekly shapes, while the 6x6 bag sorted after the 16x16. Size is what a person chooses by,
and it stays right however the collections are moved about next. The lists wait for the figures
before they draw, because a row that jumped to a new place as the page settled would be tapped in
its old one.

**The weekly and the monthly challenge are one screen**, `Series.tsx`, taking a record that says
what a period is called, how its labels are spelled, ordered and written out, and what its
controls are named. Two copies of a two-hundred-line screen is one place for the next fix not to
be applied, and the differences between these two are all answers rather than structure.

It used to be one screen: every collection in the store, with difficulty, shape and total-score
filters over it. That is the right shape for the *builder*, where the store is the subject. It is
the wrong one for somebody who wants to play a sudoku, because it makes them answer "which corpus?"
first — a question about how the data is filed, which nobody outside this repository has any way to
have an opinion about.

So the player asks a question per tile instead, and each of them is a decision somebody actually
has:

- **Daily Challenge** — a day, and how hard you want that day to be. One screen, because most
  visits are "today, at the level I usually play" and putting the day behind a tap of its own would
  cost that a tap for nothing. It opens on today when today has a puzzle and on the most recent one
  that does otherwise, and nothing later than today is ever on the list: the store is filled a year
  ahead, and a screen that let you open next March's would be handing out a series that has not
  happened.
- **Weekly Challenge** — a week, then a shape, then a difficulty. Two screens rather than one
  because the shapes are not interchangeable, and the week comes first because it narrows what
  they can offer: a shape that was not set that week says so before it is tapped rather than after.
  The week lives in the route, so stepping back to February, opening the clover and pressing back
  returns to February. **Which shapes there are is the store's answer, not the app's**: every
  collection whose name begins *Weekly Challenge* is one, listed under whatever is left of the
  name. Three of them used to be written into the build, so making a fourth meant a deploy, and a
  collection named anything the list had not anticipated was invisible while sitting in plain
  sight in the collection listing — *Weekly Challenges XCross 9x9* is not the word "cross", and
  the row for it said there was no collection.

  **And the dates are optional.** Naming a collection's puzzles for the weeks they belong to is
  something somebody does in the builder, and until they have, the whole collection is one pool:
  no week strip, every difficulty the collection holds, and a puzzle drawn at random rather than
  looked up by date — drawn from what is left, the way Surprise me does it, because otherwise
  every visit would hand back the same puzzle. Requiring the dates made the screen say "nothing
  has been set yet" about collections holding forty puzzles each, which describes the store rather
  than the convention it has not followed. Where the dates *are* there, the week names one puzzle
  and it is looked up, so whoever opens Tuesday's expert twice gets Tuesday's expert twice.
- **Monthly Challenge** — the weekly challenge at a different pace, and *the same screen*: a
  month, a shape, a difficulty, with its collections found under the prefix *Monthly Challenge*.
  What differs is entirely in how a period is spelled, and that is not a detail. `LabelEditor`
  writes a month as `2026 March` — spelled out, invariant, because a month is read rather than
  sorted and a stored label must not depend on the server's locale — so a month label is **not a
  date**, and the machinery the other two screens use on dates does not apply to it. In particular
  it cannot be sorted as a string: the label index comes back `2026 December, 2026 November, 2026
  October, 2026 September, 2027 April, 2027 February…`, which is alphabetical and reads like an
  order right up until you notice April is in front of January. The screen orders by the date the
  period *starts*, which is a function the series carries, and that is also what decides whether a
  period has come round yet.
- **Surprise me** — a shape, a difficulty, and whatever the server draws. Nothing here is dated:
  these collections are a bag rather than a series. **Which bags there are is the store's answer
  too**, by the same rule as the weekly challenge: every collection whose name begins *Surprise*
  is one, listed under whatever is left of the name. Three sizes used to be written into the
  build, so a store holding a fourth had a collection nothing could reach. The line under each
  name — "12 symbols, 3x4 blocks" — used to be written down beside the size and is now read off
  the geometry the bag's own puzzles are laid out on, which is where that fact always lived; a bag
  called *16x16* that somebody filled with 9x9s says nine symbols rather than repeating its name
  back at them.

  **And it draws from what is left**: a puzzle already finished, or one half-played in this
  browser, is excluded, because the one thing a surprise cannot be is one you have had. Those two
  travel differently — the solves are rows the server can look up from a player id, and the games
  in progress are in the browser and nowhere else — so the draw carries `?unsolvedBy=` for one and
  `?exclude=` for the other. A level whose puzzles have all been played says so rather than
  handing one back.

Above them is **Progress & History**, and below them **Learn**. The half-finished puzzle is the
likeliest reason for opening the app at all, so it is at the top; the explanations are reference,
and reference goes at the bottom. Everything else — who is playing, statistics, settings — is behind
one hamburger at the top right, which is what freed the right-hand end of every header for it.

All five are the same full-width row, and are meant to be. The three challenges used to be squares
side by side, which said "these are alternatives" at the cost of giving each of them a third of a
phone to say what it was — so none of them said anything, and the rows above and below were a
different shape for no reason a reader could see. Stacked, they are still evenly weighted, and each
has room for a line about what is behind it.

The weekly screen's shapes show the figure rather than describe it. "Four grids around a
shared centre" is a sentence somebody has to build a picture from; the row draws the picture, and
draws it from the geometry the first puzzle in that collection is actually laid out on — so a
collection filled with something other than what its name promises says so.

**The difficulties on offer are the ones that exist.** Each of those screens is built from
`GET /api/collections/{id}/labels`, which answers the two questions a dated series is browsed by at
once: which names its puzzles carry, and which difficulty words can be served under each. A row
offering *Expert* on a day that holds three beginners is a tap that answers nothing, and the person
tapping it has no way to tell that from a bug. The puzzles nobody has named come back as a single
row with no label, which is how the same call answers "what does this bag hold?" for Surprise me.

**The collections are found by name, not by id.** `Daily Challenges 9x9 Sudoku` is filed as
`daily-challenges`; the id is not derived from the name, so hard-coding one would be a second,
invisible naming convention that whoever fills the store has no way of knowing about. The match is
on a set of words — `surprise` and `16x16`, in any order, with case and punctuation ignored — so
"Surprise 16x16" and "Surprise 16x16 Sudoku" are the same collection. A tile whose collection is
missing says which name it was looking for rather than disappearing: these are filled by hand, and
a store that has not got round to one yet is a normal state and not a fault.

**The board is not a route.** Every screen before it is addressed by the hash; the open puzzle is a
piece of state above them. That is what makes leaving a puzzle return to wherever it was opened
from — the daily screen, the week, the list of games in progress — without any of them having to be
remembered anywhere. The one route that outranks an open board is `learn`, which is how the "why?"
beside a hint reaches the technique's page and comes back to the puzzle exactly as it was.

The line above the board says what the open puzzle is worth: its difficulty and, beside it, the
total score the measurement was made at — what separates two expert puzzles that cost twenty
deductions and two hundred. It draws the same three-way distinction the builder's library does,
because a puzzle does not become a different puzzle by being opened: a measurement from the running
catalogue reads plainly, one from an older catalogue is bracketed and dimmed, and a difficulty the
corpus merely claimed is set in italics. A game carried on from the list keeps it too — that game
is rebuilt from what is in the browser rather than asked for again, so the rating is written down
with it.

#### An installed copy keeps itself current

A tab reloads eventually. **An installed app on a phone does not**: resuming it from the home screen
returns the document that was opened days ago, with no navigation, so the service worker's
network-first shell — the thing that makes a deploy visible on the next load — never runs. It can
sit on one version for as long as the system keeps it in memory.

The usual answer is the service worker's own update lifecycle, and it does not apply here. `sw.js`
is a static file with no build stamp in it, so it is byte-identical in every deploy; the browser
fetches it, compares it against itself, and correctly concludes that nothing has changed. Stamping a
version into the worker would make every deploy replace the worker as well as the app, for the sake
of a number.

So the app asks the question directly. Every build emits `version.json` holding its build id, and
the same id is compiled into the app. It is compared on the three occasions that between them cover
how the app is used: when it starts, whenever it comes back to the front, and on a slow timer for a
copy left open. `version.json` is fetched with no caching and is the one path besides `/api` the
service worker refuses to touch — a cached answer to "are you still the current build" is the one
answer that is never useful.

What happens then depends on whether it would cost anything. **With no puzzle open it reloads by
itself**, which is what makes an installed app quietly current the next time it is opened. With a
puzzle open it does nothing and waits: a board survives a reload, being written to storage on every
change, but the sitting around it does not, and taking that away to install something nobody asked
for is not an improvement. Leaving the puzzle brings up a strip offering it, and **Settings** carries
the build id and a *Check for updates* that answers on the spot.

Reloading is all that is needed: the new `index.html` names new fingerprinted assets, which miss the
cache and are fetched. The old ones are dropped first, by a message to the worker — they are
addressed by fingerprint, so nothing ever overwrites them and nothing ever asks for them again.

#### It says which backend it reached

An amber `local` pill beside the title, whenever the host that answered `/api/health` is not running
in `Production`. Nothing at all against the Pi: a marker that is present most of the time is
furniture, and furniture is not read.

This exists because the page cannot work it out. Both dev servers proxy `/api` to whatever
`MULTISUDOKU_API_TARGET` pointed them at, so the browser is always on one origin and the address bar
reads `localhost:5174` whether the answers are coming from the Pi's three-million-puzzle store or
from a host started two minutes ago against a local database. That is a pleasant property — no
CORS, no cookie trouble, one UI that can be aimed anywhere — and it is how an afternoon gets spent
wondering why a change to the store had no effect.

So the host says instead. `/api/health` reports its ASP.NET environment, `deploy/docker-compose.yml`
pins that to `Production`, and anything else is a host somebody started by hand. A backend built
before this was reported answers without the field, which reads as "no idea" rather than as "local":
a badge that appeared against the real Pi because it is running last week's code would teach
everyone to ignore the badge.

`HostTag` lives in `@multisudoku/shared` and **the builder wears it too**, on its toolbar beside the
title — which is where getting this wrong is expensive rather than merely confusing, since every
control on that toolbar writes. It is self-contained: it asks the host what it is unless something
already has, so only the builder's copy costs a request. The player reads `/api/health` before it
renders anything anyway — it needs `signIn` to know which way in to offer — and hands the answer
over.

#### A picture behind it, and a scrim in front of that

There is a background image — one of three, chosen in Settings, or none — drawn as a fixed layer
under everything with a scrim over it in the theme's own ground colour. The scrim is what the
images are chosen against rather than the other way round: they are busy, high-chroma illustrations
of sudoku grids, and nothing would be legible over them at full strength. The tiles and cards then
sit on the scrim as frosted glass, which is what stops a list of six rows disappearing into a
picture of sixty grids. Choosing "None" turns the frosting off as well as the picture, because
translucency over a flat ground is not a material — it is a slightly wrong colour.

The board screen is the exception and is very nearly opaque. A puzzle is the one thing in this app
that has to be *read* rather than looked at.

The choice is stamped on the root element by a small inline script in `index.html` before first
paint, exactly as the theme is, so the home screen never appears on a blank ground and then jumps.
Keep that script in step with `background.ts`. The images themselves are re-encoded from the ~2 MB
PNGs in `Resources/images` by `scripts/make-backgrounds.py`: resampled to a phone-sized long edge
and stored as WebP, about a thirtieth of the size and indistinguishable through the scrim.

#### Statistics

Behind the menu: puzzles solved, solves in all, time at the board, the typical solve, the fastest,
the share that needed no hints, and tallies by difficulty and by shape. Every number is computed in
the browser from one request. A solve is a row keyed by player and puzzle carrying the time, the
hints and the puzzle's rating, which between them answer every question on that screen — so there
is no statistics endpoint and there should not be one, because an aggregate computed on the server
is a second definition of "solved" to keep in step with the first.

The typical solve is the **median** rather than the mean, and that is not fussiness: a puzzle left
open on a tab for an hour is a real row with a real hour on it, and one of those moves a mean
across a hundred solves by half a minute. The times are *best* times, because that is what a result
row stores — so "time at the board" is honestly less than the time actually spent, which is the
number worth showing, since the alternative would credit somebody for restarting.

#### Progress and history, and throwing a game away

The screen behind the top tile is in two parts, and **they come from different places on purpose**.

**In progress** is this browser. A board, its marks, its undo stack and its clock are working state:
they are big, they change on every tap, and they are only ever wanted on the machine they were
entered on. **History** is the server — one `PlayerResult` row per puzzle, saying how long the best
run took and how much help it needed. So it survives clearing site data, it is the same list on a
phone and a laptop, and it is what `pi.sh pull-db-user` brings down.

That split is why the two halves behave differently. An unfinished row opens the board exactly as it
was left, because the board is right here. A finished row fetches the puzzle again by its id and
hands back a fresh grid, because what was kept is the fact of the solve and not the filled-in board.

**A finished row opens finished.** The board comes up with the answer in it and nothing editable,
the clock showing what that solve took and the line above it saying so — a history row is an evening
that already happened, and what anybody wants from one is to see how it came out rather than an empty
grid. `Play again` on that screen clears it and starts the puzzle properly. The answer is asked of
the solver rather than stored: it is derivable from the clues, and it is the same request `Check`
makes, so it works for a puzzle the corpus no longer has. Looking is deliberately not playing —
while a board is being reviewed, nothing is saved as a game in progress, no solve is filed and no
save is thrown away, because a complete and correct grid is exactly what those three are watching
for.

**And a finished puzzle stays openable even when the library loses it.** A result names its puzzle by
content hash across a file boundary, so deleting one in the builder — or pushing a corpus that no
longer has it — used to leave a record with no grid behind it, and the listing dropped those rows
rather than showing a hash. Both halves of that were wrong. Finishing a puzzle now copies its shape,
its clues and its label into the user store as a `SolvedPuzzle`; a solve whose puzzle has gone is
listed, says *no longer in the library*, and opens from that copy, laid out in the browser rather
than fetched. Check and Hint still answer for it, because they work from a geometry and a value
string rather than from a stored row. What cannot come back is its rating, which is a measurement of
an engine against a corpus row rather than a fact about the evening. Solves recorded before the
copies existed are caught up at start, which can only reach the ones whose puzzles are still there.

**A finished board is not kept.** The moment a puzzle is solved its game in progress is deleted, in
the same write that files the solve: the result row is what is worth having, at a hundred bytes
rather than a 369-cell grid with marks. A puzzle finished while *Nobody* is chosen is recorded
nowhere and kept nowhere, which is what "play without keeping score" means.

History was read from `localStorage` first, and that was wrong in a way worth recording: it looked
right on whichever machine the puzzle happened to be solved on, and was empty everywhere else —
including on a machine that had just been handed the whole user store.

The in-progress list carries a discard beside each row; without it a puzzle opened by accident sits
at the top of the home screen for good. It asks first, because there is no undo — the board, the
marks, the undo stack and the clock go together. Fifty games are kept per player, the one touched
longest ago going first.

Checking deliberately compares against a stored solution rather than trusting `SolutionState`.
That state only reports *consistency*: a board can be `Open`, contain no duplicate, and still be
on a path to a contradiction.

#### Finishing one is worth something

The last cell going in sets off a few seconds of fireworks over the board, in the puzzle's own
symbol colours read off the theme. It is driven by the *check*, not by the board being full — a full
board can be wrong, and a display over sixteen wrong cells would be the app cheering for a mistake —
so it arrives at the same moment the "Solved" line does. It takes itself away rather than offering
something to dismiss, it lets every tap through to the board underneath, and it does not run at all
for anyone who has asked for less movement.

The clock is the other way round: it stops on the board being full, not on the verdict, because the
round trip that fetches the solution is not the player's time. If the verdict is that something is
wrong it starts again, since putting it right is still part of the solve.

#### What it sounds like

Every button clicks, quietly, and a switch — Marks, the lock, a setting — makes a two-note cousin
of the click that rises as it goes on and falls as it goes off. A value going in and coming out and
a mark going in and coming out are four different sounds, whichever way they were entered;
Check answers with a chime or with two falling notes; and the fireworks bang as each shell bursts,
from the side of the screen it bursts on. Nothing is recorded: every sound is synthesised with the
Web Audio API when it is played, so there are no files to fetch or cache. One switch in Settings
turns all of it off, and it is on until somebody does. The buttons click through one listener on
the document rather than a sound in each handler, so a new button clicks without being told to —
see `ui/apps/ui-app/src/sound.ts`.

A sound is only worth having if it arrives with the press, and most of the delay turned out not to
be in the audio at all. A button under a mouse sounds as it goes down rather than when it comes back
up a tenth of a second later (under a finger it still waits for the tap, since a finger going down
is also the start of a scroll); the audio device is opened by the first press of a sitting rather
than by the first sound, which used to wait nearly sixty milliseconds for it; and the
puzzle's answer is fetched as it opens and kept, so Check's verdict — and the fireworks at the end —
no longer wait on a round trip to the server.

**Who is playing, and what they have done.** An installation starts with its players, and
more can be added. The menu shows the name on its face and leads to the screen that
changes it; "Nobody" is a real answer and means play without keeping score. Finishing a puzzle
records against that player that it was solved, how long it took by their own clock, and how much
help it had: how many **distinct** hints, how many **distinct** boards were checked, and whether the
marks were filled in. A difficulty already finished carries a tick on the
screen that offers it — ticked rather than hidden, because finishing one is not a reason to be
stopped from playing it again, and "which of these have I had?" is the question somebody coming
back to a week of puzzles is actually asking.

Both halves are on the server, and they are kept to different rules. What somebody has *entered* —
board, marks, undo stack, clock, help so far — is a game in progress, written a moment after every
change so that it follows them from phone to laptop, and read by nobody but them. What they have
*achieved* is a result, and it is visible to them and their **friends**: a friendship is asked for
from the Friends screen behind the menu, by part of a name or a whole address, and shared once the
other person says yes. Either can end it.

One more board can go to the server: one somebody chose to keep. **Save point** puts the board
aside — every value and every mark — once per puzzle, replacing whatever was kept before;
**Restore** asks first and then goes back to it. Going back is an ordinary move, so **Undo** right
after brings back the board it replaced. Only the board moves: the clock keeps running and the hints
stay counted. The point is the player's own — nobody else can read it — and it is thrown away when
the puzzle is solved.

Distinct hints, not presses: asking twice without touching the board returns the identical step, and
counting the presses would measure the finger rather than the help. Only the client can tell those
apart, so it keeps the set and sends its size. Checks are counted the same way, by the board that was
checked; the check the app makes by itself when the last cell goes in is not one. One row per player
per puzzle holds the **first** solve — a later attempt still counts as an attempt and changes nothing
else, because a second run at a grid somebody already knows says nothing about them.

Results are keyed by player and puzzle, so "how did the two of us do on this one" is the
**Leaderboard** on the board's status line — offered once a solve is recorded, or when looking back
at one — ranking you and your friends by first-solve time, then hints, then checks.

The **central leaderboard** is a tile on the home screen and answers the questions a per-puzzle board
cannot. **Standings** ranks you and your friends by points over all time, this month or this week,
and over all puzzles or one family: each first solve earns three stars, less one for checking and
one for hints (filling in the marks costs nothing), times its difficulty (Beginner 3, Intermediate
6, Advanced 12, Expert 24 on a 9x9), times its shape — once per grid, so a 5-cross counts five, and a
6x6 grid ⅔, a 12x12 4⁄3 and a 16x16 2. The clock does not enter into it — times on different puzzles say nothing about each
other — but it decides **head to head**, which counts only the puzzles both of you have solved.
**Solves** lists every puzzle anybody in the circle has finished, with each person's time and stars
on it, newest first; *To beat* narrows it to the ones a friend has done and you have not, and a tap
opens one to play — or, when you have solved it too, to see how it came out. The ideas that come
after this are in [docs/social-plan.md](social-plan.md).

**A board of several grids can be solved together.** On a shape with an even number of grids, the
difficulty screen offers **Invite friend**: pick a friend, then a difficulty, and the board opens
with half the grids yours, chosen at random — the other half set back in grey, and the blocks where
the two halves overlap shaded as ones you share. The friend joins from a notice on their home
screen. Each of you writes only in your own grids and the shared blocks, and sees the other's moves
as they are made, lit in their colour; **Undo** takes back only your own moves, and never a cell the
other has written in since. The clock is shared and runs while either of you has the board open,
hints and checks count for the game, and there is no Save point or Restore — **Clear** empties only
the cells that are yours alone. When the last cell goes in, the server files the whole solve for
both of you — the same time, help and points — marked as solved together, which every list of
solves then says.

Every game together is on the home screen, so it is never more than a tap away. Leaving one (from
Progress & History) takes only you out: your friend carries on, and the game stays on your home
screen to rejoin without being asked again. It is gone only once both of you have left it.

**Leaving a puzzle is not abandoning it.** Going back to the list used to end the game — the board,
the marks, the undo stack and the clock went with the component that held them, and reopening the
puzzle handed back an empty grid. A game is now written to the server a moment after every change and
at once whenever the clock stops, which between them cover every way a puzzle is left: a tap changes
the board, and going back, switching tab or closing the window all stop the clock. Games in progress
are the top tile of the home screen, because a half-finished puzzle is the likeliest reason to have
come back at all. Games kept in a browser's `localStorage` before they moved are handed to the player
the first time the app starts on that browser. `Restart` is how a
board is cleared on purpose; it asks first, once anything has been entered.

A game is filed under the player and the puzzle's public id, and the clues are checked against it
on the way back in, by the server on every save and by the player on every open: restoring the wrong
board onto a puzzle would be worse than the lost progress the whole thing exists to prevent. Writes
go one at a time through a queue, so a slow save is never overtaken by the next one and an older
board can never land on top of a newer one.

**The clock** counts time spent on the puzzle, not time since it was opened. It stops on both of
the ways a puzzle can be left — navigating away inside the app, and leaving the window — and the
header dims it while it is stopped, so a paused clock is a visible state rather than a mystery.
Both signals are needed: `visibilitychange` alone misses another window being on top on a desktop,
where the tab is still "visible", and focus alone misses a backgrounded page on a phone. It counts
from timestamps rather than by counting ticks, so a throttled background timer cannot make the
total drift.

**Marks.** The same key has to be able to mean "the answer is 5" or "5 is possible here", so
there are two ways to say which:

| Input | Effect |
| --- | --- |
| tap a pad key, or type a digit | value, or a mark when Marks mode is on |
| `Marks` button, or `M` | flip sticky Marks mode; the pad restyles so the mode is visible |
| `Shift`+digit | toggle one mark, whatever the mode — the fast path on a keyboard |
| `Space` | fill the selected cell's marks from the engine's candidates |
| `Shift`+`Space` | the same for every empty cell, as one undoable step |
| `Backspace` | clear the value, or the marks if there is no value |

Marks is a mode of the player rather than of the on-screen pad — `M` toggles it and the whole pad
restyles — so the pad and the keyboard go through one handler and a typed digit means whatever a
tapped key would. They used to disagree: the keyboard called `place` directly and ignored the mode.

A pad key acts as it goes down, the way a key on a keyboard does, and is heard at the same moment.
It once had a third way in — hold a key for a single mark — which meant every key had to wait for
the finger to lift before it knew what it had been asked; nobody used it, and the wait was the
delay between a tap and its sound, so it went.

`Shift`+digit reads the physical key from `event.code`, because `event.key` for `Shift`+`5` is `%`.
That limits it to digits: on a 16×16 puzzle the symbols above 9 are capitals, which need Shift to
type at all, so letter marks go through Marks mode.

Placing a value drops that cell's marks, mirroring `Cell.Value`'s setter in the core. Whether it
also strips that symbol from the marks *around* it is **Auto clear marks**, in Settings, and it is
on until somebody turns it off. The old position was that it should never happen — the core does it
for its own candidates, but a player's marks are their reasoning rather than a derived fact, and
rewriting them unasked is presumptuous. Then it was off by default; it is on now because a mark left
standing beside a placed value is bookkeeping nobody wanted to do by hand, and the undo below makes
the convenience cost nothing when it is wrong. A browser that has stored `off` keeps it.

Two things make it safe to have. **The peers are houses, not lines of the figure**: `peerIds` takes
the block, and the rows and columns of the grids the cell actually belongs to, so on a cross puzzle
two grids that happen to occupy the same shared rows do not rub out each other's candidates — and a
cell in an overlap gets the peers of both grids, which is exactly what the shape means. And **it is
one entry on the undo stack**: the value and every mark it cleared go into a single new board, so a
symbol entered in the wrong cell costs one press of Undo to take back, marks included. Anything
less would make the convenience a trap.

The `Space` fill is the one place the player leans on the solver, and the thing a Sudoku app
without an engine cannot offer: candidates are recomputed from the board as it stands, so they
account for everything entered so far.

**Within reach.** Settings has a list of every technique the solver knows, and ticking the ones
you can use puts a mark on the board of any puzzle whose measured solve needed nothing outside
them. It answers the question a difficulty label cannot: *beginner* and *expert* are this engine's
words about a puzzle, and "you can finish this without learning anything new" is a fact about the
player. The two come apart more often than you would think, because a level is the harder of the
techniques a solve needed and the effort it took — so a long grind of hidden singles is filed as
intermediate and is still nothing but hidden singles.

**Nothing is solved to find out.** `Rating.StrategyCounts` is what the rating pass recorded of the
solve it ran, and it comes down with a puzzle asked for by id, so the mark is a set comparison over
data already on the screen rather than a second human solve costing up to half a minute. The
comparison is by technique *name*, because that is how the store keys those counts — the usual rule
here is that a slug is the stable id and a name is not, and this is the one place the data being
compared against settles it the other way.

Four things have to hold, and each is a way the mark could otherwise lie: somebody has ticked
something, or an empty list would match every puzzle vacuously; the rating is the current
catalogue's, since an older one's technique names may have been renamed, dropped or re-banded;
the solve *finished*, because on one that did not the counts are what the solver managed before
giving up, which is the one thing they cannot be read as; and there are counts at all. It is shown
only when true — a field that read "not within reach" on everything else would be a column rather
than a signal — and the tooltip names the techniques, so the claim can be checked rather than
merely believed.

It says nothing about whether *you* will find that route. A puzzle is marked because one solve
through it used only these, and there are usually others.

**Zooming a 16x16, and only the 16x16.** 256 cells across a five-inch screen need
magnification, and the browser is glad to provide it — of the *page*. That takes the pad and the
row of actions with it: they scale and slide, the keys go off the bottom, and the one thing you
zoomed in to do becomes the thing you cannot do. The board therefore takes the gesture itself, in
a frame with `touch-action: none` on it, which is what stops the browser claiming it first and is
the reason this cannot be done in CSS alone. Everything outside that frame stays exactly where it
was put.

**One finger selects, two fingers move.** Tapping a cell has to keep working at any zoom and is
the most common thing anybody does here, so a one-finger touch passes straight through to the grid
underneath. Pinching and dragging are two-fingered, the gesture every map has taught, and cannot
be mistaken for a tap — panning with one would mean deciding mid-gesture whether a touch was a tap
or a drag, and getting that wrong puts a digit in a cell nobody chose. The point of the board
under the midpoint between the fingers stays under it, which is what makes a pinch feel like
moving paper. The offset is held so the board always covers the frame, a **Fit** button appears
over the corner while there is something to come back from, and a new puzzle opens whole.

**Colour mode.** A board of 16 symbols or fewer can be drawn as colours instead of glyphs: a clue
fills its cell, an entered value is a smaller rounded chip of the same colour, and a mark is
a small square in the slot that symbol always occupies. Nothing about the puzzle changes — the
alphabet is still what the geometry declares, and a key still writes the symbol it always wrote.

Sixteen is where distinguishable hues run out rather than an arbitrary cap; past it two symbols
would have to share a colour, and a board you cannot read is worse than a board of digits. Every
geometry in the catalogue is 16 or under, so the guard is against a future one.

**The palette is measured rather than chosen.** A walk round the hue wheel is the obvious way to
produce sixteen colours and a poor way to produce nine that anybody can tell apart: it put teal
next to cyan next to blue, and the three of them differed by less than a 9×9 board asks anyone to
notice. So the first nine — the ones every 9×9 uses — are separated on lightness as well as hue,
and one of them is a brown, which is a dark orange and not a hue the wheel would have offered. The
colours are picked by search in OKLCh against a plain objective: maximise the *smallest* distance
between any two of the nine, in OKLab, with the same distance measured again through simulated
deuteranopia and protanopia, subject to every colour keeping contrast against the cell it sits on.
The remaining seven fill the gaps for a bigger alphabet.

| Palette | Closest pair, normal | Deuteranope | Protanope |
| --- | --: | --: | --: |
| Hue wheel, light | 0.084 | 0.020 | 0.031 |
| Measured, light | **0.202** | **0.105** | **0.105** |
| Hue wheel, dark | 0.071 | 0.004 | 0.037 |
| Measured, dark | **0.192** | **0.097** | **0.096** |

ΔE in OKLab over the nine colours a 9×9 uses; ~0.02 is a just-noticeable difference. The dark
palette's 0.004 is the case that made this worth doing: two of its nine were, to a deuteranope,
the same colour.

The pad is the legend. Colour mode takes the one thing off the board that said what a symbol was,
so each pad key keeps its own character beside the swatch it writes — without that, the number keys
(and the letters above 9) would have nothing on screen connecting them to what they do. The builder
has no pad and gets the same legend as a strip under the board, where clicking a chip also writes
the symbol.

The colours are `--symbol-1` … `--symbol-16` in each app's stylesheet, defined for both themes: the
light palette is too deep to tell apart on a dark board and the other way round.

**Left to do:**

1. **A real answer for a 369-cell cross on a phone.** It renders and scales, but at that size the
   digits are small. Pan/zoom, or one sub-grid at a time with the overlaps marked.
2. **Precomputed hint paths.** Hints currently run the technique catalogue until one fires, which
   is quick on a 9×9. On a cross it would be better to ship the path with the puzzle.
3. **Auto-cleaning marks** when a value makes them impossible, as an option.

### Shared, `ui/packages/shared`

The API client, the wire types, the layout maths and the SVG renderer. The renderer is
geometry-agnostic by construction: it places one rect per cell at the position the topology gives
it and thickens an edge wherever the neighbouring position is empty or holds a cell from a
different block. That one rule draws the internal block lines *and* the ragged outline of a cross,
for any geometry, without the renderer knowing what shape it is looking at.

The wire types are hand-written to mirror `SudokuLib.Api.Contracts`. If you change a C# record,
change `ui/packages/shared/src/types.ts` with it — there is no generator.
