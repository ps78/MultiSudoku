# Social plan: playing against, and with, other people

**Status:** the foundations and the first feature of each kind are done and merged. Friends,
first-solve records, checks, server-side games and the per-puzzle leaderboard (PR #69); the central
leaderboard, scored by shape (PR #75); what finishing a board is worth, shown on the board itself
(PR #76); playing a multi-grid board together, the first cooperative feature (PR #77), with marks
filled by either player (PR #84); scanned puzzles shared through the circle (the scan plan's M2);
and live duels with duel points, the first live competitive feature.
Everything under [Later](#later) is an idea with a design sketch, not a commitment — none of it is
started.

**Who this is for.** At first, two people in one household playing against each other. Possibly,
later, a published app with strangers in it — which is why every decision below is checked against
"would this still be right with a hundred players who do not know each other".

---

## Table of contents

- [Principles](#principles)
- [Done](#done)
- [Playing together](#playing-together)
- [Duels](#duels)
- [The central leaderboard](#the-central-leaderboard)
- [Later](#later)
  - [Competitive](#competitive)
  - [Cooperative](#cooperative)
  - [Around both](#around-both)
- [Open questions](#open-questions)

---

## Principles

These came out of the first round of design and every later idea should keep to them.

1. **The first solve is the record.** A second run at a grid somebody already knows is quicker for
   reasons that say nothing about them, so `PlayerResult` holds the first attempt and a later one
   only counts. Anything that ranks people reads first solves.
2. **Help is recorded, not forbidden.** Distinct hints, distinct checks and whether the marks were
   filled in travel with every solve. A ranking may weigh them; nothing hides them.
3. **Time is only compared on the same puzzle.** A 9x9 expert and a 5-cross beginner take very
   different times, and two people rarely play the same set, so a time is only ever set against
   another time on the identical grid — the per-puzzle board and head to head. Anything that ranks
   across puzzles uses difficulty and help, never the clock.
4. **Solves are for friends; games in progress are for nobody else.** A result is visible to its
   player and their accepted friends. A half-finished board — the saved game, the restore point —
   is first-person on read as well as write, friendship included. A cooperative feature that shares
   a board must do it because the player chose to, for that board.
5. **One definition per number.** Derived figures (statistics, points, standings) are computed in one
   place in the player app from rows the server already keeps, rather than half on the server and
   half on the client. The server's job is to hand over the right rows and to refuse the wrong ones.

---

## Done

| What | Where |
| --- | --- |
| **Friends.** Search by part of a name or a whole address; ask; the other sees a tile on their home screen and accepts or declines. One `Friendship` row per pair; asking back is accepting; any "no" deletes the row. | `FriendLibrary`, `Friendship`, `Friends.tsx`, the request tile in `Home.tsx` |
| **Solves visible to friends only**, all of them: results, the roster, `?unsolvedBy=`, the leaderboard. | `NotInYourCircle` and `CircleOfAsync` in `Program.cs` |
| **First solve is the record**, `LastSolvedAt` replaces `BestAt`. | `PlayerLibrary.RecordSolveAsync` |
| **Distinct checks** counted beside distinct hints; neither the automatic check on finishing nor a check of an empty board counts. | `checkKey` in `saves.ts`, `check` in `App.tsx` |
| **Games in progress on the server**, one per player per puzzle, written through a single-flight queue; a browser's old local games adopted once. | `SavedGame`, `saves.ts` |
| **Per-puzzle leaderboard** on the board's status line once a solve is recorded or reviewed. | `GetLeaderboardAsync`, `Leaderboard.tsx` |
| **The central leaderboard**: standings by stars × difficulty × shape, head to head, and every solve in the circle — see below. | `standings.ts`, `CentralLeaderboard.tsx`, `GetCircleResultsAsync` |
| **The stake on the board**: the stars and points finishing now would earn, beside the difficulty — the standings' own `pointsOf`, so it never promises what they would not add up to. Once there is a solve on record it shows that solve's. | `Stake.tsx`, the `stake` block in `App.tsx` |
| **Splitting a multi-grid puzzle** between two friends — see below. Invitations and every game together are listed on the home screen and in *Progress & History*; either player may fill the marks. | `CoopLibrary`, `CoopHub`, `CoopGame`, `coop.ts`, `PlayTogether` in `Choosing.tsx` |
| **Live duels**: a friend challenged from any challenge screen, both boards opened on a count of three, the other's progress shown and flashing as it moves, first correct board wins a duel point; no check, hint or restore point; leaving is forfeiting — see below. | `DuelLibrary`, `DuelHub`, `Duel`, `duel.ts`, `DuelBoard.tsx`, `PlayWith` in `Choosing.tsx` |
| **Scanned puzzles in the circle.** A puzzle kept from paper is listed for the scanner and their friends, credited to whoever scanned it first, so a newspaper puzzle two friends both scanned is one puzzle with one leaderboard. | `ScanLibrary`, the Scanned list in `scan/Scan.tsx`; see [ar-plan.md](ar-plan.md#keeping-what-was-scanned) |

---

## Playing together

The cooperative idea this app is best placed for: a board of several grids divides naturally, and the
shared blocks are where two people have to meet.

**Decisions taken:** offered only on a shape with an even number of grids, from the difficulty
screen ("Invite friend"); the grids are split at random, half each, when the game is made; a cell may
be written by a player when any grid it is in is theirs, so the overlaps between the halves are shared
and the rest belongs to one of them; the board is the server's, and moves reach the other player as
server-sent events; Undo takes back only the player's own moves; Save point and Restore are not
offered, and Restart becomes Clear, which empties only the player's own cells; the clock is shared and
runs while either has the board open; a finished board files the whole solve for both, marked
collaborative; leaving takes one player out and the other carries on, the one who left can rejoin
from their home screen without a new invitation, and the game is deleted only when both have left.

**Principle 4 kept**: a board is only shared because the player chose to, for that board — the
invitation is to one game, made by one player, said yes to by the other, and the game is visible to
those two and nobody else. A friend's ordinary games in progress stay first-person.

**Principle 1 kept**: the first solve is still the record. Somebody who had solved a puzzle alone
before playing it together keeps their solo solve on record; the shared one only counts.

**Principle 3 kept**: head to head leaves out a puzzle either side solved together, because two
people's time is not one person's — and the same solve on both records is not a contest.

**Not done, on purpose:** each player's marks in their own colour, and seeing where the other one's
cursor is. Both are presence the board could show; neither is needed to play, and the second would be
an event per tap.

---

## Duels

The live race from the ideas below, built.

**Decisions taken:** offered on every challenge screen, any shape, friends only; refused — or, at
accepting, called off — when either player has solved, started, played together or already raced
on the puzzle, so a duel is always both players' first sight of it; the board is each player's own
and the server judges the first correct one; the progress bars count filled cells rather than
correct ones, because a bar that knew would be a free Check; no Check, Hint, Save point or Restore,
and nothing kept as a game in progress; a three-second count after accepting, sent as "starts in"
so the two devices' clocks do not have to agree; leaving an accepted duel — back, or closing the
page — is a forfeit; the loser can finish; one duel point per duel won, on the leaderboard beside
your record against each friend.

**Principle 1 kept**: a duel is a first solve by construction, and each player's solve is filed as
one — the winner's and, if they finish, the loser's.

**Principle 3 kept**: the race compares two times on one puzzle, the only comparison the clock is
allowed.

**Not done, on purpose:** seeing which cells the other has filled (a progress bar of counts gives
nothing away; positions would), a rematch button, and duels with strangers — the trust question
below matters more when the result is a point.

---

## The central leaderboard

The per-puzzle boards are hidden: there are many puzzles, and nothing showed what a friend had been
solving lately. One screen, a tile on the home screen under *Progress & History*, with two tabs.

**Decisions taken:** points are stars × difficulty × shape; the default period is all time; streaks
are left for later.

**Standings** — who is ahead across everything.

- Filters: a period (*All time* by default, *This month*, *This week*) and a family (*All*, *Daily*,
  *Weekly*, *Monthly*, *Surprise*, matching the home-screen tiles).
- Each solve earns **stars** for how unaided it was: three, less one for checking and one for
  hints, so ★ is a solve that had both. Filled marks cost nothing — they are bookkeeping, and are
  still recorded and shown. **Points** = stars × the puzzle's difficulty value × its shape's value.
  Difficulty on a 9x9: Beginner 3, Intermediate 6, Advanced 12, Expert 24, unrated 3. A rating the
  current catalogue did not produce still gives its level; a puzzle the engine could not finish
  counts as Expert. Shape: one per grid, so a 5-cross is worth five 9x9s, times the grid's size —
  6x6 ⅔, 9x9 1, 12x12 4⁄3, 16x16 2, and side ÷ 9 for any size not named (a 4x4 is 4⁄9). The
  difficulty values are three times what they were so that the sizes named come out whole.
- **Head to head**, per friend, over the puzzles both have solved: the quicker first solve wins,
  ties to fewer hints and then fewer checks — the per-puzzle board's own order.

**Solves** — everything the circle has finished, one row per puzzle rather than per person, each
person's time and stars on it, the quickest marked, newest activity first. Filters: everyone, one
friend, **To beat** (a friend solved it, you have not), a family, a difficulty. A row you have solved
opens finished, with its leaderboard; one you have not opens to play.

**Built from** one endpoint, `GET /api/players/{id}/circle/results`, first-person, returning the
caller's and their friends' results in one go with names and the collections each puzzle is in.
Stars, points and head to head are computed in the player app (`standings.ts`), the way
*Statistics* computes its figures. A friend's row on the Friends screen leads to the Solves tab with
that friend picked out (`#leaderboard/solves/<id>`), which replaced the separate per-friend page.

**Not done, on purpose:** the family filter only knows a puzzle by the collections the corpus still
has it in, so a solve whose puzzle has left the library counts under *All puzzles* and under no
family.

---

## Later

### Competitive

**Daily duel.** A strip on the Daily screen: for today's date, which levels each of you has finished,
the times and the help. Almost all frontend now that the circle's results come in one request. Decide
whether the other person's time shows before you have finished (a target) or only after (no spoiler).

**Challenge a friend / ghost.** After solving, *Challenge…* sends that puzzle with your time attached;
it arrives as a tile. Upgrade: record a timeline of how many cells were filled at each moment —
counts, never positions, so it gives nothing away — and show it as a ghost progress bar while the
other person plays ("4 cells behind"). Needs a `Challenge` row (from, to, puzzle, state) and a
timeline column on the result or the saved game.

**Seasons and handicaps.** Weekly or monthly points that restart, which the central leaderboard's
period filter already half is. For two players of different strength: score each solve against the
player's *own* average for that shape and level, so whoever beats their own usual time by more wins.

**Streaks.** Days in a row with a daily challenge solved. Deferred from the central leaderboard by
choice, not by difficulty — the data is all there. Decide whether a day counts when the solve
happened on that day or when the puzzle is that day's.

### Cooperative

**Ask a friend for help.** Send the board as it stands — values and marks — to a friend. Mechanically
a sibling of the restore point: a board put on the server because the player chose to, addressed to
someone. The helper answers in one of three increasingly generous ways: a **nudge** (highlight some
cells or a house, nothing else), a **technique** ("there is an X-wing on the 7s"), or a **move** (one
placement or one elimination). The answer arrives as one edit the asker can accept, so Undo takes it
back. Record it as help beside hints — a `FriendHints` count. The helper has now seen the puzzle: if
it is a daily they have not played, their own later solve should be marked as seen or they should be
warned before opening it.

**Relay.** One board, taken in turns — until you are stuck, or a set number of placements. Combined
time, a shared result. Good for two phones in two rooms.

### Around both

**Activity feed and reactions.** "Your friend solved the expert daily in 12:03, no help", with an emoji
reaction. Challenges and help requests would arrive here too. The Solves tab of the central
leaderboard is most of the read side already.

**Notifications.** An in-app badge first, which the friend-request tile and the invitation to play
together already are — the home screen polls for the latter every twenty seconds. Web Push later:
the player app has a service worker; push needs VAPID keys and a subscription table.

**Post-game comparison.** After both have finished: times side by side, the help each had, and the
puzzle's hardest technique linked to its Learn page. A per-player replay is possible later if the
ghost's timeline grows positions — which would then make it spoiler material and first-person.

---

## Open questions

1. **Trust.** The clock is the client's. Fine between two people who live together; for strangers, at
   least a server-side "opened at" to bound a time from below. Do not build a public leaderboard that
   presents these times as verified.
2. **Publishing.** Friend requests need a rate limit and a way to block somebody before strangers can
   send them. The search reveals who plays here by name to anybody signed in; an exact address search
   reveals whether an address is a member. Both are acceptable for an invited group and should be
   revisited before open sign-up.
3. **Older records.** Results recorded before PR #69 hold the best solve, not the first, and carry no
   checks. They cannot be corrected after the fact; a ranking that cares can show them as "before
   first solves were kept".
4. **Scale.** The circle's results are read whole and filtered in the app. Fine for a household and
   for a few dozen friends with a few thousand solves; past that the endpoint wants paging and a
   period filter done in SQL — which needs the result dates stored as integers like the newer columns.
