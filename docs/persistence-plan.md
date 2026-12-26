# Persistence plan: from files to a database

**Branch:** `feature/puzzle-database`
**Status:** **phases 1 to 5 are built**, and of the optional phase 6 the player's half is too —
saved games, restore points, solves, friends, games played together and scanned puzzles all live in
a second store. Nothing reads a puzzle off disk any more, nothing writes one there either, the
backend runs in a container on the Pi behind authentication, and both stores are backed up offsite
by a nightly job. What is left is the engine half of phase 6 (variant constraints) and moving the
technique examples into the store, neither of which anything is waiting for.

Puzzles today live in files under `Resources/`, and everything cumbersome about that traces back
to one thing: **the file system is being used as a schema.** A folder is a collection, a file name
is an identity *and* a difficulty label, and an array index is a puzzle id. There is nowhere to put
anything else, so anything else either goes into the name or does not get recorded.

This plan replaces that with a real schema, and takes the opportunity to widen the model from
"a value string on a known geometry" to "a puzzle of some type, with its own constraints".

---

## Table of contents

- [Decisions](#decisions)
- [What is actually wrong today](#what-is-actually-wrong-today)
- [The model in one picture](#the-model-in-one-picture)
- [The four layers of a generic puzzle](#the-four-layers-of-a-generic-puzzle)
- [Schema](#schema)
- [How the variant families map onto it](#how-the-variant-families-map-onto-it)
- [What stays a file](#what-stays-a-file)
- [Phases](#phases)
- [API and UI consequences](#api-and-ui-consequences)
- [Deployment: Raspberry Pi 5, Docker](#deployment-raspberry-pi-5-docker)
- [Risks and open questions](#risks-and-open-questions)

---

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Engine | **SQLite** | One file on a mounted volume. No second container competing for the Pi's RAM, backup is `cp`, and it behaves identically on Windows dev and on the Pi. The workload is read-heavy with a single writer, which is the case SQLite is best at. |
| Access | **EF Core + migrations** | Versioned migrations applied at container start are the point — a schema you never hand-patch on a headless Pi. Costs a large new dependency in a repo that has only ClosedXML today; accepted deliberately. |
| Geometry | **Row with `Kind` + parameters** | The database owns the registry and puzzles reference it by foreign key; the existing `ProxyBuilder` factories still do the materialising. An `explicit` kind carrying a full cell/partition payload can be added later without a schema change. |
| Scope of this document | Plan and data model | Reviewed and built; the phases below record what changed on the way. |
| Two stores | **Corpus and user store, split by lifecycle** | Decided after phase 5. `./pi.sh push-db` *replaces* the corpus on the Pi, so everything made where puzzles are played — players, solves, saved games, scans — lives in `UserDbContext`, a second file that is never pushed. |

---

## What is actually wrong today

Concretely, so the plan can be checked against it:

1. **Difficulty lives in a file name.** `5CrossSudoku_004_expert+.txt`. It is a snapshot of the
   strategy catalogue at generation time, and 13 of the 18 stored labels are now wrong — eight
   puzzles labelled `machine` are solvable with the current technique set. Nothing reads the label
   at runtime, so the corpus quietly carries wrong metadata.
2. **Puzzle ids are array indices.** `/api/library/easy/0` means "the first line of the OpenSudoku
   easy file, as parsed today". Re-order or re-import the corpus and every link changes meaning.
3. **A collection is a folder**, so a puzzle can be in exactly one, and adding a collection means
   adding a branch to `PuzzleLibrary`. Both source kinds are hard-coded in that class.
4. **Only two shapes of thing can be stored.** A flat value string on a known geometry. There is
   nowhere to put a killer cage, a thermometer, a sandwich clue, or a per-puzzle symbol set.
5. **Nothing derived is ever kept.** The solution, the solve path, the technique counts — all
   recomputed every time. A 5-cross human solve costs 300 ms to 34 s.
6. **Query means "read every file".** "A hard 9x9 I have not seen" is not answerable; listing
   already needed a dedicated fix once.
7. **The corpus and the deployment are entangled.** `ResourceLocator` walks up the tree looking for
   `Resources/`, which is a repository-shaped assumption that a container does not satisfy without
   help, and the biggest corpus is 238 MB that has no business near an image.

---

## The model in one picture

```
  Source ──────────┐                       Collection
  (where a puzzle  │                       (a named set, many-to-many)
   came from)      │                            │
                   ▼                            ▼
  Geometry ──< PuzzleType ──────────────────< Puzzle >── CollectionPuzzle
  (cells,        (geometry +                  (givens,
   partitions,    global rules,                solution,           ├──< PuzzleConstraint
   layout)        supported?)                  provenance)         │    (cages, thermos,
                                                                   │     lines, outside clues)
                                                                   └──< Rating
                                                                        (per engine version,
                                                                         staleness detectable)
```

Read it as: **a geometry is a shape, a puzzle type is a shape plus rules, a puzzle is a type plus
its own clues and its own constraints, and a rating is what one version of the engine made of it.**

---

## The four layers of a generic puzzle

The engine already generalises further than the storage does. `Partition` is "a set of cells that
must contain every symbol exactly once", and that single abstraction covers far more than rows,
columns and blocks. The layering below is chosen so that as much as possible falls into the layers
that already work.

### Layer 1 — Geometry: which cells exist and which partitions they form

Shared by many puzzles, so it is its own row. This layer alone already expresses:

- standard N×N at any block size (implemented)
- overlapping multi-grids — cross, samurai, butterfly (implemented for the 5-cross)
- **jigsaw / irregular blocks** — the block partitions simply are not rectangles
- **X-Sudoku** — the two diagonals are two more partitions
- **Windoku / Hyper** — four extra region partitions
- **Disjoint groups** — the nine "same position in each block" sets are nine more partitions

Four variant families that look like new rules are, in this engine, just different partition sets.
None of them needs solver work; they need a geometry row and a `ProxyBuilder` factory.

### Layer 2 — Global rules: constraints that hold for every puzzle of a type

Anti-knight, anti-king, non-consecutive. Same cells, same partitions, different rules — so they
belong on `PuzzleType`, not on `Geometry`, which is why those are two tables rather than one.

`PuzzleType` is 1:1 with `Geometry` for everything that exists today. That is accepted: the join is
cheap, and the alternative is a column that has to be split out the first time a killer 9×9 and a
classic 9×9 both need to point at the same shape.

### Layer 3 — Per-puzzle constraints: the layout that differs puzzle by puzzle

This is the layer the current storage has no room for at all, and it is the reason the model needs
widening rather than just relocating. A killer cage, a thermometer, an arrow, a kropki dot and a
sandwich clue are all **different for every puzzle of the same type**.

Every one of them is expressible as:

```
kind        what rule this is           'killer-cage', 'thermo', 'kropki-black', 'sandwich'
cells       an ordered list of cell ids order matters for thermo/arrow/palindrome, not for a cage
anchor      an outside-the-grid origin  for sandwich / skyscraper / little-killer clues
parameters  a small JSON payload        {"sum": 23}, {"ratio": 2}, {"count": 3}
```

One table with those four columns covers every variant family surveyed in
[the mapping table](#how-the-variant-families-map-onto-it). That generality is the core claim of
this design; if a family turns up that does not fit, the model is wrong and should be revisited
before it is built on.

### Layer 4 — Clues: the givens

**Keep the flat value string.** One character per cell in `Cell.Id` order, `0` for empty. It is what
the core reads and writes, what the wire format already carries, and what the bundled files use.
`Symbol` is a `char` and a `SymbolSet` holds up to 64 of them, so it stretches to 16×16 and beyond
without change.

Clues that are *not* a symbol in a cell — a sandwich total, a skyscraper count, an even/odd shading
— are constraints, and go in Layer 3. So there is no separate clue table, which is a real
simplification rather than a deferral.

---

## Schema

SQLite. Table and column names are PascalCase so the EF Core model needs no naming configuration.
`TEXT (JSON)` columns hold small, read-mostly documents that are never queried by their interior —
SQLite's `json_extract` is available if that changes.

```sql
-- ---------------------------------------------------------------- shape

CREATE TABLE Geometry (
    Id            TEXT    NOT NULL PRIMARY KEY,   -- 'standard-9x9', 'cross5-9x9', 'jigsaw-9x9-01'
    Name          TEXT    NOT NULL,               -- 'Standard 9x9 (3x3 blocks)'
    Kind          TEXT    NOT NULL,               -- 'standard' | 'cross5' | 'jigsaw' | 'explicit'
    Parameters    TEXT    NOT NULL,               -- {"blockRows":3,"blockCols":3}; full spec for 'explicit'
    Size          INTEGER NOT NULL,               -- symbols per partition
    CellCount     INTEGER NOT NULL,
    GridCount     INTEGER NOT NULL,
    ExtentRows    INTEGER NOT NULL,               -- what a renderer must provide
    ExtentCols    INTEGER NOT NULL,
    Symbols       TEXT    NULL,                   -- default alphabet; NULL = derived from Size
    StructureHash TEXT    NOT NULL,               -- of the materialised proxy; detects code drift
    CreatedAt     TEXT    NOT NULL
);

-- ---------------------------------------------------------------- family

CREATE TABLE PuzzleType (
    Id              TEXT    NOT NULL PRIMARY KEY, -- 'classic-9x9', 'killer-9x9', 'cross5-9x9'
    Name            TEXT    NOT NULL,
    GeometryId      TEXT    NOT NULL REFERENCES Geometry(Id),
    Rules           TEXT    NOT NULL DEFAULT '[]',-- global rules: ["anti-knight"]
    ConstraintKinds TEXT    NOT NULL DEFAULT '[]',-- per-puzzle kinds expected: ["killer-cage"]
    Solvable        INTEGER NOT NULL DEFAULT 1,   -- 0 = storable and renderable, engine cannot solve it yet
    SortOrder       INTEGER NOT NULL DEFAULT 0
);
```

`Solvable` is what lets a Killer puzzle be imported, listed and drawn before the solver understands
cages — the API reports it, and the UI greys out analysis rather than the import being blocked on
engine work.

```sql
-- ---------------------------------------------------------------- provenance

CREATE TABLE Source (
    Id         INTEGER NOT NULL PRIMARY KEY,
    Name       TEXT    NOT NULL UNIQUE,           -- 'opensudoku', 'magictour-top1465', 'generated'
    Url        TEXT    NULL,
    Licence    TEXT    NULL,                      -- third-party corpora carry terms; record them
    ImportedAt TEXT    NULL
);

-- ---------------------------------------------------------------- the puzzle

CREATE TABLE Puzzle (
    Id               INTEGER NOT NULL PRIMARY KEY,
    PublicId         TEXT    NOT NULL UNIQUE,     -- short url-safe id, what links use
    ContentHash      TEXT    NOT NULL UNIQUE,     -- of (type, givens, constraints); dedup + idempotent import
    PuzzleTypeId     TEXT    NOT NULL REFERENCES PuzzleType(Id),
    Name             TEXT    NULL,
    Givens           TEXT    NOT NULL,            -- flat value string, cell-id order, '0' = empty
    Solution         TEXT    NULL,                -- same width; NULL when not yet computed
    Symbols          TEXT    NULL,                -- alphabet override, e.g. letters
    GivenCount       INTEGER NOT NULL,            -- denormalised; cheap and constantly wanted
    SourceId         INTEGER NULL REFERENCES Source(Id),
    SourceRef        TEXT    NULL,                -- 'easy.opensudoku:37', original id
    SourceDifficulty TEXT    NULL,                -- the label the source claimed; untrusted
    CreatedAt        TEXT    NOT NULL,
    UpdatedAt        TEXT    NOT NULL
);

CREATE INDEX IX_Puzzle_Type ON Puzzle(PuzzleTypeId);

-- ---------------------------------------------------------------- variant constraints

CREATE TABLE PuzzleConstraint (
    PuzzleId   INTEGER NOT NULL REFERENCES Puzzle(Id) ON DELETE CASCADE,
    Ordinal    INTEGER NOT NULL,                  -- stable order within the puzzle
    Kind       TEXT    NOT NULL,                  -- 'killer-cage', 'thermo', 'sandwich', ...
    Cells      TEXT    NOT NULL DEFAULT '[]',     -- ordered cell ids: [12,13,22]
    Anchor     TEXT    NULL,                      -- outside clues: {"partition":"Row 3","from":"left"}
    Parameters TEXT    NULL,                      -- {"sum":23} | {"ratio":2} | {"count":3}
    PRIMARY KEY (PuzzleId, Ordinal)
);

-- ---------------------------------------------------------------- what the engine made of it

CREATE TABLE Rating (
    Id             INTEGER NOT NULL PRIMARY KEY,
    PuzzleId       INTEGER NOT NULL REFERENCES Puzzle(Id) ON DELETE CASCADE,
    EngineVersion  TEXT    NOT NULL,              -- assembly version
    CatalogueHash  TEXT    NOT NULL,              -- TechniqueMapper.CatalogueHash when rated
    Solved         INTEGER NOT NULL,
    MaxLevel       TEXT    NOT NULL,              -- 'Easy' … 'Expert', 'Undefined'
    BacktrackCount INTEGER NOT NULL,
    StepCount      INTEGER NOT NULL,
    StrategyCounts TEXT    NOT NULL,              -- {"Naked Single":41,"X-Wing":2}
    ElapsedMs      REAL    NOT NULL,
    RatedAt        TEXT    NOT NULL,
    UNIQUE (PuzzleId, CatalogueHash)
);

CREATE INDEX IX_Rating_Lookup ON Rating(CatalogueHash, MaxLevel, BacktrackCount, PuzzleId);

-- ---------------------------------------------------------------- grouping

CREATE TABLE Collection (
    Id          TEXT    NOT NULL PRIMARY KEY,     -- 'cross5', 'opensudoku-hard', 'generated-2026-09'
    Name        TEXT    NOT NULL,
    Description TEXT    NULL,
    SortOrder   INTEGER NOT NULL DEFAULT 0,
    CreatedAt   TEXT    NOT NULL
);

CREATE TABLE CollectionPuzzle (
    CollectionId TEXT    NOT NULL REFERENCES Collection(Id) ON DELETE CASCADE,
    PuzzleId     INTEGER NOT NULL REFERENCES Puzzle(Id)     ON DELETE CASCADE,
    Ordinal      INTEGER NULL,                    -- preserves the order the corpus had
    PRIMARY KEY (CollectionId, PuzzleId)
);

CREATE INDEX IX_CollectionPuzzle_Puzzle ON CollectionPuzzle(PuzzleId);
```

### The three properties worth calling out

**Difficulty stops being a name and starts being evidence.** `Rating` is per catalogue hash, so the
current rating is the row whose hash matches `TechniqueMapper.CatalogueHash` — and a stale rating is
a query, not a discovery. The `expert+` / `machine` labels become *derived* strings
(`MaxLevel` plus `BacktrackCount > 0`, or `machine` when `Solved = 0`), computed on read. The 13
wrong labels in `5CrossMultiSudokus/` are fixed by re-rating on import and never recur. This is the
same staleness-by-hash pattern `Resources/techniques/examples.json` already uses; it is being
applied to the thing that actually needed it.

**Identity stops being positional.** `ContentHash` over (type, givens, constraints) makes import
idempotent and deduplicates across corpora — the same grid in OpenSudoku and in the players-forum
set becomes one row with two `Source` references worth of provenance. `PublicId` is what URLs use,
so re-importing a corpus never changes a link.

**Ratings are not denormalised onto `Puzzle`.** Listing by difficulty is a join to `Rating` filtered
on the current catalogue hash, covered by `IX_Rating_Lookup`. That is deliberate: a
`Puzzle.CurrentMaxLevel` column would reintroduce exactly the staleness problem this design is
removing, just somewhere less visible. If listing gets slow at corpus scale, the answer is a
materialised view refreshed by the rating job, not a column that drifts.

---

## How the variant families map onto it

The point of the table is falsifiability: everything below has to fit without a schema change.

| Variant | Geometry | Global rules | Per-puzzle constraints | Engine work? |
| --- | --- | --- | --- | :-: |
| Classic N×N | `standard-NxN` | — | — | done |
| Multi-grid / cross / samurai | multi-grid | — | — | done |
| Jigsaw / irregular | `explicit` block partitions | — | — | geometry only |
| X-Sudoku (diagonals) | standard + 2 partitions | — | — | geometry only |
| Windoku / Hyper | standard + 4 partitions | — | — | geometry only |
| Disjoint groups | standard + N partitions | — | — | geometry only |
| Anti-knight / anti-king | standard | `anti-knight` | — | solver |
| Non-consecutive | standard | `non-consecutive` | — | solver |
| Killer | standard | — | `killer-cage(cells, {sum})` | solver |
| Thermometer | standard | — | `thermo(ordered cells)` | solver |
| Arrow | standard | — | `arrow(ordered cells, {circle})` | solver |
| Kropki / XV | standard | — | `kropki-black(2 cells)`, `xv(2 cells)` | solver |
| Whispers / Renban / Palindrome / Between | standard | — | `line(ordered cells)` per kind | solver |
| Futoshiki (greater-than) | standard, often blockless | — | `inequality(2 ordered cells)` | solver |
| Sandwich | standard | — | `sandwich(anchor, {sum})` | solver |
| Skyscraper | standard | — | `skyscraper(anchor, {count})` | solver |
| Little killer | standard | — | `little-killer(anchor, {sum})` | solver |
| Even / Odd | standard | — | `parity(1 cell, {parity})` | solver |

Six families need nothing but a geometry row and a builder factory, because `Partition` already
carries them. The rest need solver work — but they can all be **stored, listed and rendered** the
day the schema exists, with `PuzzleType.Solvable = 0` telling the API to withhold analysis.

---

## What stays a file

Not everything should move, and `ResourceLocator` is not going away.

| Thing | Where it ends up | Why |
| --- | --- | --- |
| `Resources/opensudoku`, `magictour_top1465`, `playersforum_hardest_2010` | stays; becomes **import input** | Third-party corpora in their original format. Read once by the importer, never on a request. |
| `Resources/5CrossMultiSudokus/*.txt` | imported, then frozen | Import re-rates them and stores the rating properly. The files stay as the historical record; the generator stops writing new ones there. |
| `Resources/5CrossMultiSudokus/*.xlsx` | stays a file | A printable artefact, not data. Generated on demand from a puzzle row. |
| `Resources/techniques/examples.json` | stays for now | Same staleness-by-hash pattern, and it works. Moving it is a later, optional phase. |
| The database file | **not in the repo, not in the image** | Lives on the volume. Built by running the importer. |

The "corpus may be absent" property survives intact: today `PuzzleLibrary` reports a collection as
unavailable rather than throwing, and its tests skip. Afterwards, an un-imported source is simply a
source with no puzzle rows — the same normal state, expressed as data instead of as an exception
path.

---

## Phases

Each phase is independently reviewable and leaves the build and both test suites green.

**Phase 0 — Branch and this document.** Done.

**Phase 1 — The store, unwired. Done.** `src/Data/SudokuLib.Data` holds the eight entities, the
`DbContext`, the `InitialSchema` migration, and `IPuzzleRepository` with a SQLite implementation.
Nothing in `Api` or `Cli` references it. 73 tests in `tests/Data.Tests` run against a real SQLite
file brought up by the real migration — not an in-memory provider and not `EnsureCreated`, so a
model and a schema that drift apart fail here rather than on the Pi.

Two things were added that the design above did not name:

- **`ConstraintKinds`**, a registry saying, for each known constraint kind, whether it targets cells
  or an anchor and whether the order of its cells is part of what it means. Without that, the
  content hash cannot canonicalise: a cage listed in a different order is the same cage, a
  thermometer read backwards is not. An unknown kind is treated as ordered, which can only ever
  split two identical puzzles rather than merge two different ones.
- **`ValueStrings.Normalise`**, which maps every way of writing an empty cell to `0` but turns a
  space into a blank instead of deleting it. Reading the bundled files strips all whitespace today,
  which silently shortens a puzzle that used spaces for its blanks; consolidating the two is a
  phase 3 job.

**Phase 2 — Import. Done.** `CorpusImporter` and four subclasses, `CatalogueSeed`, `GeometryFactory`
and `PuzzleAnalyser`, behind four CLI verbs: `import`, `rate`, `db` and `puzzles`.

The model held. All three committed corpora import with **nothing rejected** — 18 cross puzzles, 400
OpenSudoku, 1465 top1465 — and a second run adds nothing, which is content-addressed identity doing
its job. The clue-length check against each geometry's `CellCount` is what would have caught a
mismatch, and it fired on nothing.

Re-rating the 18 cross puzzles reproduces the documented result exactly: **5 of the 18 file-name
labels survive, and 8 of the puzzles labelled `machine` are solvable with the current catalogue.**
That number was written down from the old file-based measurement, and the database pipeline arrives
at it independently.

Three things the design above did not name:

- **Rating is not part of importing.** Importing 1465 puzzles takes a second; rating 18 cross puzzles
  took 250. They have to be able to happen at different times and on different machines, so `import`
  stores what it reads and tells you how many puzzles need measuring, and `rate` works through the
  queue `NeedingRatingAsync` already provided. That is phase 4's worker, arriving early because
  phase 2 needed it anyway.
- **Importers stream and store in batches.** One transaction per puzzle is fine for eighteen and not
  for three million, and `SudokuFactory` reads a corpus with `File.ReadAllLines` — 389 MB in one
  allocation — and throws away the ratings the players-forum file carries. So the importers read
  their files themselves.
- **A corpus repeating a grid inside one batch has to keep both memberships.** The first version
  dropped the second candidate entirely, which would have quietly lost a collection membership for
  any grid appearing twice in one read. Caught by a test, not by the corpora.

**Phase 3 — The read path. Done.** `PuzzleLibrary` is a repository over the database, and
`/api/library/{collection}/{index}` is gone in favour of `/api/collections` and `/api/puzzles`, with
collection reduced to one filter among several. `PuzzleService` and the solver pool are untouched:
the database supplies value strings and the engine still does the work.

The endpoints answer what files could not — filter by collection, type, geometry and difficulty,
page, and `GET /api/puzzles/random` for one matching puzzle. The player got a *Surprise me* button
out of that, which is the smallest possible demonstration that asking a directory for a random file
was never going to happen.

Four things worth recording:

- **A difficulty filter is always about the current catalogue.** Counting a rating measured by an
  older technique set would be the file-name problem wearing a query string. Asking for `expert`
  gets `expert` and `expert+`, because the `+` is about backtracking rather than level; `machine`
  asks for the puzzles the human solver could not finish.
- **A stale rating is shown as stale, not hidden.** `RatingDto.Current` says which catalogue measured
  it, the CLI puts brackets round an old one, and `sourceDifficulty` stays beside it as what the
  corpus claimed. Three different things that a file name had to be all at once.
- **`GeometryCatalog` gained `RegisterKnown`** rather than being rebuilt around the database. It
  still owns the built-in list — that is what the rest of the solution is tested against — and adds
  any row of a kind it can already materialise, so a new shape of a known kind is a row rather than a
  deploy. A row cannot redefine a built-in id under a running process.
- **The host imports the bundled corpora when the store is empty.** Not the design — importing is
  `multisudoku import`, and a deployment has no `Resources` to import from — but without it a fresh
  clone running `run_player_local.ps1` would show an empty app. `Store:ImportWhenEmpty` turns it off.

`ExampleMiner` lost its special case for the top1465 corpus, which it used to read straight off disk
because the file-based library could not offer it. Every corpus is a collection now, so there is one
path.

**Phase 4 — The write path. Done.** `PuzzleWriter` stores a generated puzzle as a row, and both
generators use it: `generate` now saves what it makes as well as printing it, and `generate-cross`
writes a row instead of a `.txt` and an `.xlsx`. The rating worker landed early, in phase 2, as
`multisudoku rate`.

The old naming scheme is gone entirely, and it is worth being precise about what it was doing.
`5CrossSudoku_003_expert+.txt` carried three things in one string: an identity, a position in the
directory, and a measurement. The number came from `NextCrossNumber`, which read the directory to
find the highest one already there — so it depended on what happened to be on disk. The difficulty
was measured once and never again. Each is now a column that cannot go stale in that way: identity
is the content hash, membership is a row in a collection, and the difficulty is a `Rating` keyed by
the catalogue that produced it.

Three things worth recording:

- **The generator's own rating is what gets stored.** It has to solve a puzzle to decide whether it
  matched the target difficulty, so re-solving it in `multisudoku rate` would be work done twice for
  the same answer. `PuzzleAnalyser.ToRating` is shared by both paths, because two ways of turning a
  solve into a `Rating` could disagree — and a difficulty that depends on which command produced it
  is the exact problem this design removes.
- **A generator that lands on a grid it already made stores one row and says so.** Content is
  identity, so this is deduplication rather than a failed insert.
- **The workbook is made on demand.** `generate-cross` used to write one beside every puzzle;
  `multisudoku export <id>` writes one from a row when a printable copy is actually wanted. That was
  already the plan's position on what stays a file — a printable artefact is not data.

Which type a generated puzzle belongs to is asked of the database rather than mapped from a block
size in code. A shape nobody has seeded has no type to store against, and the generator says so
instead of inventing one.

**Phase 5 — Deployment. Done.** [deploy/](../deploy/) holds the Dockerfile and the compose file, and
[`pi.sh`](../pi.sh) at the root ships the committed tree to the Pi, builds it there, and moves the
database in both directions. See [deploy/README.md](../deploy/README.md) for how to run it.

Two things went differently from what is written below:

- **The image is built on the target, not cross-published here.** The plan preferred publishing
  `-r linux-arm64` from Windows to avoid qemu. Building on the Pi turns out to be simpler and no
  slower in practice — that machine has an NVMe disk and 16 GB of memory — and it keeps one ordinary
  multi-stage Dockerfile working for both the laptop and the Pi rather than two paths.
- **The committed corpora go into the image after all.** The plan excluded `Resources` on account of
  the 238 MB players-forum set, but that set is excluded on its own; everything else together is
  about half a megabyte. Shipping it is what lets a fresh container seed itself instead of coming up
  empty, and `examples.json` has to be there anyway for the technique pages.

The rest landed as described: migrations and the seed run on start and are idempotent, the database
is a named volume and never image content, the health check uses the endpoint that already existed,
and rating stays a separate resumable job because it takes hours.

One thing arrived that the plan did not foresee: **the store on the Pi is the 3.1M players-forum
corpus, and it gets there as a file.** Importing 238 MB of text and rating it would be days of
solving on four cores, so it is imported and rated on the development machine — where the rating
pass uses every core — and pushed up with `./pi.sh push-db`. That is also why the deployment is
worth no more ceremony than it has: the expensive artefact is a single file, and moving it is a
`gzip` down a pipe.

**Phase 6 — Optional, later. Partly done.**

- **Player progress and saved games: done**, and not in the schema above — in a second file. The
  corpus is replaced wholesale by `push-db`, so a record of solves kept beside it would have been
  destroyed by the next push of a re-rated corpus. `UserDbContext` holds `Player` and its sessions,
  `PlayerResult` with the `SolvedPuzzle` copy of each grid, `SavedGame`, `RestorePoint`,
  `Friendship`, `CoopGame`, and `ScannedPuzzle` with `PlayerScan`. A result names its puzzle by
  content hash, never by row id, because the two files are not joined by any foreign key. See
  AGENTS.md's *Players* section.
- **Variant constraints in the engine: not started.** The geometry-only families still need only a
  geometry row and a builder factory; composed multi-grid shapes arrived as rows (`Kind = composed`)
  without a schema change, which is the model holding.
- **Technique examples into the database: not started**, and not wanted yet — `examples.json` and the
  practice boards are committed files with a catalogue hash, and that works.

---

## API and UI consequences

Worth flagging early, because `AGENTS.md` requires `src/Api/Contracts/` and
`ui/packages/shared/src/types.ts` to change together and there is no generator between them.

- **Puzzle URLs change shape.** `/api/library/{collection}/{index}` becomes `/api/puzzles/{publicId}`,
  with collection as a filter rather than a path segment. `client.ts`, the builder's `Library.tsx`
  and the player's `Picker.tsx` follow.
- **`CollectionDto.Available`** loses its meaning — a collection either has puzzles or does not.
  Replace with a count.
- **`PuzzleSummaryDto.Difficulty`** stops being `string?` scraped from a file name and becomes a
  small object: level, whether backtracking was needed, and whether the rating is current. The UI
  can then show a stale rating honestly instead of showing a wrong one confidently.
- **New listing parameters** — `type`, `difficulty`, `page`, `pageSize`, `random` — are additive.
- `GeometryCatalog` keeps its job of materialising proxies; it gains its id list from the database
  rather than from a constructor, and keeps the same cache.

---

## Deployment: Raspberry Pi 5, Docker

- **Base image** `mcr.microsoft.com/dotnet/aspnet:10.0`, which has a `linux-arm64` variant.
- **Build**: on the Pi, from one multi-stage Dockerfile (see phase 5 for why not cross-published).
  The one exception is the player's WebAssembly engine, whose ahead-of-time build `pi.sh deploy`
  makes on the development machine and ships in the archive.
- **The database files** live on a named volume, pointed at by `MULTISUDOKU_DB` (the corpus) and
  `MULTISUDOKU_USER_DB` (the user store), in the same spirit as `MULTISUDOKU_RESOURCES`. Neither is
  ever baked into the image.
- **Put `/data` on the NVMe or SSD, not the SD card.** The rating job writes, and SD cards wear out.
  Set `journal_mode=WAL` and `synchronous=NORMAL`, which is the right trade for this workload.
  *(On AndromedaPI this turned out to be moot: the whole root filesystem is on NVMe.)*
- **Migrations run at startup** (`Database.Migrate()`). Safe here specifically because the Pi runs a
  single instance; note it as an assumption rather than a habit.
- **Health check** uses the `/api/health` endpoint that already exists.
- **The image no longer needs `Resources/`** — that is 238 MB of corpus and a repository-shaped path
  assumption both gone from the deployment. Import happens on the dev machine or as a one-off
  container run against the volume.
- **The two UIs are served by the host itself** (`FrontEnds.cs`), built by the Dockerfile's node
  stage, each on its own hostname through a Cloudflare tunnel — the answer to the choice this
  section left open. See [auth-plan.md](auth-plan.md#getting-there-from-outside).

---

## Risks and open questions

1. **EF Core is a big dependency for this repo.** It buys migrations, which is the one thing worth
   buying for a headless deployment. If the migration story turns out to be the only part used, a
   later retreat to Dapper is cheap because the schema is hand-designed rather than model-generated.
2. **`PuzzleType` is 1:1 with `Geometry` today.** Named as a deliberate bet on variants arriving. If
   after Phase 3 no second type shares a geometry, collapsing the two tables is a small migration.
3. **The `explicit` geometry kind is designed but not built.** Phase 1 ships `Kind` and
   `Parameters`; jigsaw is the first thing that will exercise the explicit path, and it may reveal
   that the payload wants its own tables after all.
4. ~~**`ContentHash` must be canonical.**~~ **Retired in phase 1.** `PuzzleContentHash` normalises
   the value string, the order of the constraints, the cells within an unordered constraint, and the
   keys of every JSON payload. `Canonical(...)` is public so the string that gets hashed can be
   looked at, and `TestTheCanonicalFormIsTheOneTheHashCommitsTo` pins it exactly — a change to the
   canonical form changes the id of every stored puzzle, so it should have to be made deliberately
   rather than fall out of a refactor.
5. ~~**Re-rating cost.**~~ **Answered.** Rating is a separate, resumable job (`multisudoku rate`, and
   `RatingRunner` from the builder) that writes each rating as it is made and runs on every core.
   The 3.1-million-puzzle corpus is rated on the development machine and pushed to the Pi as a file.
6. ~~**Does the player eventually need accounts?**~~ **Answered and built** in
   [auth-plan.md](auth-plan.md): players sign in with an address and a one-time code, every
   endpoint belongs to a public, player or admin surface, the admin half is behind Cloudflare Access
   and verified again in the host, and the deployment is reached through a tunnel with no port
   forwarded.
7. **The engine choice was re-examined at 3.1M puzzles live and did not change.** The case for
   Postgres is concurrent writers, network access from more than one instance, and its analytic and
   point-in-time-recovery tooling; the deployment is one Pi, one container, one writing process,
   read-heavy. Corpus size does not decide it. Worth writing down because it is the obvious question
   to ask again every time the store grows: the model is provider-agnostic — value converters to
   JSON columns, no raw SQL — so a move would be cheap in the Data layer and expensive everywhere
   else (56 test sites build a real SQLite file, and `PageOfCollectionAsync` is tuned to SQLite's
   query planner). Revisit when a second process starts writing. `deploy/README.md` holds the
   reasoning.
8. ~~**There is no backup.**~~ **Answered and scheduled.** `deploy/backup/backup.sh` runs under cron
   on the Pi at 04:30: the user store every night and the corpus on Sundays, gzipped, over FTP with
   explicit TLS to a hosting account dedicated to this project, with the API stopped for the copy
   and nothing pruned on the remote until the upload is verified. Retention keeps the last seven
   days and the newest of each of the last three months. `./pi.sh backup-status` says whether it is
   still working and `./pi.sh restore-db` puts a copy back. As predicted, the store being one file
   per lifecycle is what made it a shell script. See [deploy/README.md](../deploy/README.md#backups).
