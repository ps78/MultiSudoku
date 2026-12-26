# The HTTP API

What `src/Api.Host` serves, and to whom.

`SudokuLib.Api.Host` is a minimal API; responses are camel-cased JSON, and errors come back as
problem documents with a meaningful status (404 for an unknown geometry, 400 for a malformed
puzzle).

| Method | Route | Purpose |
| --- | --- | --- |
| `GET` | `/api/health` | liveness |
| `GET` | `/api/geometries` | every geometry, as summaries |
| `GET` | `/api/geometries/usage` | how many puzzles are laid out on each shape — the one thing that says what may be done to it |
| `GET` | `/api/geometries/{id}` | one geometry in full: grids, cells, positions, blocks |
| `POST` | `/api/geometries` | store a shape composed of one or more grids, and offer it from now on |
| `PATCH` | `/api/geometries/{id}` | rename a shape — `{ name, abbreviation }`, and nothing else. The one edit **every** shape takes, the built-in ones included: a figure is what the solution is tested against, and what it is called is not |
| `PUT` | `/api/geometries/{id}` | rearrange a shape — any shape, built-in included. Refused once puzzles are stored against it, because a puzzle is a value string in cell-id order |
| `DELETE` | `/api/geometries/{id}` | forget a shape; refused while puzzles use it. A deleted built-in comes back on the next start, since that is how a fresh store gets its shapes |
| `POST` | `/api/puzzles` | describe a puzzle — candidates and solution state |
| `POST` | `/api/puzzles/solve` | brute-force solve; `?maxSolutions=` |
| `POST` | `/api/puzzles/build` | start adding clues until there is exactly one solution, preferring named cells; returns `202` and a job |
| `GET` | `/api/builds/{id}` | poll that job |
| `DELETE` | `/api/builds/{id}` | stop it; the job ends as `Cancelled` within about one brute-force solve |
| `POST` | `/api/puzzles/hint` | the next deduction from the player's own pencil marks — `{ values, clues, marks }` — or `204` if none applies. The board and marks are checked against the solution of `clues` first: a wrong value, or a cell whose marks have lost its answer, is reported instead of a deduction |
| `POST` | `/api/analysis` | start a human solve; returns `202` and a job |
| `GET` | `/api/analysis/{id}` | poll that job |
| `GET` | `/api/collections` | the collections in the store, with their counts |
| `POST` | `/api/collections` | make a collection |
| `PATCH` | `/api/collections/{id}` | rename one; `409` for a collection an importer owns |
| `DELETE` | `/api/collections/{id}` | delete one, keeping its puzzles; `409` as above |
| `POST` | `/api/collections/{id}/puzzles` | save a puzzle into it |
| `POST` | `/api/collections/{id}/members` | move puzzles into it out of another collection: `{ from, puzzleIds }` or `{ from, matching }`, plus `copy` to leave them where they were. Editing the filing, not the puzzles |
| `POST` | `/api/collections/{id}/labels` | name every puzzle in it that has no name yet, as a run of dates: `{ scheme, start }`, scheme one of `daily`, `weekly`, `monthly`. The whole collection, and only the unnamed. **A date is spent on one puzzle of each difficulty**, so a hundred puzzles over four levels is twenty-five dates |
| `DELETE` | `/api/collections/{id}/labels` | clear the names of what a filter matches — `?geometry=` `?difficulty=` `?minTotalScore=` `?maxTotalScore=` `?sort=`, the same words the listing takes |
| `GET` | `/api/puzzles` | a page of stored puzzles; `?collection=` `?type=` `?geometry=` `?difficulty=` `?minTotalScore=` `?maxTotalScore=` `?sort=` `?desc=` `?page=` `?pageSize=`. `sort` is one of `label` (the default), `id`, `created`, `givens`, `difficulty`, `totalScore`, `maxScore`, `deductions`, `cellsLeft` |
| `GET` | `/api/puzzles/random` | one puzzle matching the same filters, or `204` if none does. Plus four the listing does not take: `?unsolvedBy=` leaves out everything that player has finished, and `?exclude=` a comma-separated list of public ids on top of that; `?learning=` and `?known=` are comma-separated technique slugs, and together they ask for a teaching puzzle — one whose measured solve used at least one technique being learnt and nothing outside the two lists. A draw with nothing left answers `204` like any other empty match |
| `GET` | `/api/puzzles/{id}` | one puzzle by its public id |
| `PATCH` | `/api/puzzles/{id}` | name it, or clear the name with a blank one. Allowed on an imported puzzle too |
| `DELETE` | `/api/puzzles/{id}` | delete it, with its ratings and every membership; `409` for one an importer owns |
| `POST` | `/api/puzzles/{id}/rating` | measure a stored puzzle and keep the answer; returns a job |
| `GET` | `/api/rating/run` | what the bulk rating pass is doing |
| `POST` | `/api/rating/run` | start it; `?collection=` to scope it, `?options=true` to count the ways forward |
| `DELETE` | `/api/rating/run` | stop it after the puzzle in hand |
| `GET` | `/api/generation/run` | what the puzzle generator is doing, and what its attempts turned out to be |
| `POST` | `/api/generation/run` | start making puzzles: a shape, how many of **each** wanted difficulty (`difficulties`, empty for whatever turns up), optionally a collection and how many cores |
| `DELETE` | `/api/generation/run` | stop it. The token reaches the solve and the generator's own search, so this lands in well under a second; five seconds later the run reports itself over regardless |
| `GET` | `/api/players` | the caller and their friends, with how many puzzles each has solved — everybody, on a household machine started with `Auth:PlayerBypass` |
| `POST` | `/api/players` | add a player |
| `GET` | `/api/players/{id}` | one player: yourself or a friend |
| `GET` | `/api/players/{id}/results` | what they have solved, most recently finished first — yours or a friend's; `?collection=` narrows it |
| `GET` | `/api/players/{id}/circle/results` | everything you and your friends have solved, in one list, each row with its player's name and its puzzle's collections. Yours only — it is what the central leaderboard is built from |
| `POST` | `/api/players/{id}/results` | record a finished puzzle: `puzzleId`, `elapsedMs`, `hintsUsed`, `checks`, `marksFilled`. The row keeps the **first** solve; a later one only counts |
| `GET` | `/api/players/{id}/games` | your games in progress, newest started first, without their boards |
| `GET` `PUT` `DELETE` | `/api/players/{id}/games/{puzzleId}` | one game in progress, whole: the board, the marks, the undo stack, the clock and the help so far. Yours only |
| `GET` | `/api/players/{id}/friends` | your friends, and requests either way nobody has answered |
| `GET` | `/api/players/{id}/friends/search?q=` | people by part of a name or a whole address, with where each stands with you |
| `PUT` | `/api/players/{id}/friends/{otherId}` | ask somebody — or, when they asked first, say yes |
| `DELETE` | `/api/players/{id}/friends/{otherId}` | decline, withdraw, or end a friendship |
| `GET` `POST` | `/api/players/{id}/coop` | your games together, invitations included; or ask a friend to solve a puzzle of an even number of grids with you (`puzzleId`, `friendId`) |
| `GET` `PUT` `DELETE` | `/api/players/{id}/coop/{gameId}` | one game together, whole; join it — say yes, or come back to one you left; or leave it, which the other player carries on without, and which ends it only once both have left. Only the two people in it see it at all |
| `POST` | `/api/players/{id}/coop/{gameId}/moves` | write in your own half: the cells, as each should now stand. Cells only the other player may change are refused |
| `POST` | `/api/players/{id}/coop/{gameId}/undo` | take back your own last move — never the other player's |
| `POST` | `/api/players/{id}/coop/{gameId}/help` | count a hint, a check or a fill of the marks towards the game |
| `GET` | `/api/players/{id}/coop/{gameId}/events` | server-sent events: the whole game, then every change as it happens. Being connected keeps the shared clock running |
| `GET` | `/api/puzzles/{id}/leaderboard` | how one puzzle went for you and your friends, quickest first solve first |
| `GET` | `/api/strategies` | the technique catalogue |
| `GET` | `/api/techniques` | the same catalogue with its prose, and how many examples and practice boards each has |
| `GET` | `/api/techniques/{slug}` | one technique with its worked examples |
| `GET` | `/api/techniques/{slug}/practice` | its practice boards: positions where it applies as the next move, with their candidates and nothing about the answer |
| `POST` | `/api/techniques/{slug}/practice/{id}/check` | judge one move, `{ cellId, symbol, kind }` with kind `eliminate` or `place`: `Spotted` with the pattern that makes it, `NotThis`, or `Wrong` when it contradicts the solution |
| `GET` | `/api/techniques/{slug}/practice/{id}/hint` | the digits and cells of one pattern on the board, without its houses, links or conclusion |
| `GET` | `/api/techniques/{slug}/practice/{id}/answer` | every place the technique applies on the board |

**Why analysis is a job.** A human solve of a 9×9 takes ~25 ms, but a 5-cross takes between 300 ms
and 34 seconds, and the slowest cases are the ones that *fail* — every technique is exhausted
before the solver gives up. That is far too long to hold a request open, so the endpoint starts
background work and hands back an id to poll. Everything else on the list is fast enough to serve
inline.

Puzzles travel as the same flat value string the engine and the stored files already use: one
character per cell in cell-id order, `0` for empty. A cell's id, its index in that string and its
`Cell.Id` in the core are all the same number, which is what lets a solve step name a cell with a
single integer.

**A puzzle is addressed by its own id**, derived from its content, so a link keeps meaning the same
puzzle after a corpus is re-imported. It used to be a collection plus an index into whatever order
the files happened to parse in.

**A listing distinguishes two kinds of difficulty.** `rating` is what this engine measured, and its
`current` flag says whether the technique catalogue *and* the metrics definition that produced it
are the ones running; `rating.metrics` carries the numbers behind the level, and is absent for a
rating measured before they existed;
`sourceDifficulty` is whatever the corpus claimed. Asking `?difficulty=expert` matches the rating
only, and only a current one — `expert` and `expert+` both count, since the `+` is about
backtracking rather than level, and `machine` asks for the puzzles the human solver could not
finish.

**A rating is also filterable by what the solve cost.** `?minTotalScore=` and `?maxTotalScore=`
bound `rating.metrics.totalScore`, every deduction of the measured solve added up, and either end
may be left out. They are matched against a current rating like the difficulty is, so an unrated
puzzle is not in the answer whatever the bounds say, and a range whose floor is above its ceiling
is a `400` rather than an empty page. They also reach **only the puzzles a solve got through**: a
cost is a question about a solve, and what is stored against one that stopped is the cost of the
deductions it managed — so without that rule the store's hardest puzzles answer an ordinary band
(see [What is measured](engine.md#what-is-measured)). Asking for a score and `?difficulty=machine` together
is a `400` for the same reason, rather than a quietly empty page. The bounds are useful where the five level names are too
coarse — two expert puzzles can be twenty deductions apart — but they are not comparable across
sizes: the total grows with the grid, so a bound that means "hard" for a 9×9 means "trivial" for a
5-cross. Both UIs offer it beside the difficulty and shape filters, and the CLI takes it as
`multisudoku library <collection> --min-total-score <n> --max-total-score <n>`, whose listing shows
the number in a `TOTAL` column.

**A listing can also be ordered.** `?sort=` takes `id` (the default, stored order), `givens`,
`totalScore`, `maxScore`, `deductions` or `cellsLeft`, and `?desc=true` turns it round; every
ordering is tie-broken by stored order, so paging cannot shuffle rows between requests. Two rules
come with it, and both are the same rule the filters follow:

- **A key that reads a rating reaches only the puzzles that have a current one**, and `total` comes
  back narrowed to say so. Ordering by a measurement cannot place the unmeasured, and putting three
  million of them at one end is not an answer.
- **A key that reads a *cost* reaches only the solves that finished.** `cellsLeft` is the exception
  and the reason the ordering exists: it is the one measure that orders the puzzles no solve got
  through, so it is also the only key `?difficulty=machine` can be combined with. Asking for
  `machine` and a cost ordering together is a `400`.

Both UIs' score filters and the builder's order control refuse the same combinations before asking,
so the message arrives without a round trip. The player is unchanged: its filter row is three
controls wide on a phone already, and the orderings worth having there are the ones the difficulty
filter already covers.

The ordering is paged from the rating rows rather than from the puzzles — there is at most one
rating per puzzle per catalogue, so that side is hundreds of rows where the other is millions. Over
the 3.1-million-row players-forum collection, `?sort=totalScore&desc=true` answers in **95 ms**.
The two keys that need no rating cannot use that shortcut and there is no index on the clue count,
so `?sort=givens` over the same collection sorts every row: **1.0–1.6 s**. That is the price of an
unusual question over three million rows, and it is paid only when the question is asked.
