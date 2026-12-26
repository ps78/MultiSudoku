import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

/**
 * The player, driven the way a person drives it: from the home screen into a puzzle and back out.
 *
 * This exists because of a bug it would have caught: Marks mode was honoured by the on-screen pad
 * and ignored by the keyboard, so a *typed* digit set a value where a *tapped* key wrote a mark.
 * Nothing was wrong with either the pad or the keyboard hook on its own — the two were wired to
 * different handlers — so only a test at this level sees it.
 *
 * Every test reaches the board the way the app is actually used: the Daily Challenge tile, the day
 * it opens on, and a difficulty. That route goes through the label index, which is what makes these
 * tests hold the new screens up as well as the old board.
 *
 * The api client binds `globalThis.fetch` when the module is first loaded, so the stub has to be in
 * place before the import. Hence the dynamic import in `mount`.
 */

/**
 * Today, the way a label spells it.
 *
 * Computed rather than written down: the daily screen opens on today when today has a puzzle, so a
 * fixed date here would be a test that passed on the day it was written and never again.
 */
const TODAY = (() => {
  const now = new Date();

  return [
    now.getFullYear(),
    `${now.getMonth() + 1}`.padStart(2, '0'),
    `${now.getDate()}`.padStart(2, '0'),
  ].join('-');
})();

/** The collection the daily challenge is found by. Matched on its name, not on this id. */
const COLLECTION = { id: 'daily', name: 'Daily Challenges 9x9 Sudoku', count: 1, editable: false };

/**
 * Two bags for Surprise Me, found by the prefix on their names.
 *
 * The second is named the way the store actually names one this app has never heard of — no size
 * word the three constants this replaced were looking for — because that is the case they could
 * not see.
 */
const SURPRISE_COLLECTION = { id: 'bag', name: 'Surprise 9x9 Sudoku', count: 5, editable: false };
const ODD_BAG = { id: 'odd-bag', name: 'Surprise Sudoku x6', count: 7, editable: true };

/**
 * Two weekly challenges, found by the prefix on their names rather than by these ids.
 *
 * Deliberately named the way the store actually names them — the plural, and a shape word the app
 * has never heard of — because that is the case the three constants this replaced could not see.
 */
const WEEKLY_COLLECTIONS = [
  { id: 'wc-clover', name: 'Weekly Challenges Clover 9x9', count: 40, editable: true },
  { id: 'wc-xcross', name: 'Weekly Challenges XCross 9x9', count: 40, editable: true },
];

/** Two monthly challenges, found by their own prefix and dated in the store's own spelling. */
const MONTHLY_COLLECTIONS = [
  { id: 'mc-clover', name: 'Monthly Challenges Clover', count: 12, editable: true },
  { id: 'mc-cross', name: 'Monthly Challenges 5-Cross', count: 12, editable: true },
];

/**
 * This month, spelled the way `LabelEditor` spells one: `2026 March`, invariant and spelled out.
 *
 * Computed rather than written down, for the same reason TODAY is: a fixed month would be a test
 * that passed when it was written and never again, since the screen only offers periods that have
 * started.
 */
const THIS_MONTH = (() => {
  const now = new Date();
  const names = [
    'January', 'February', 'March', 'April', 'May', 'June',
    'July', 'August', 'September', 'October', 'November', 'December',
  ];

  return `${now.getFullYear()} ${names[now.getMonth()]}`;
})();

/** What the label index answers with. A row with no `label` is a collection nobody has dated. */
let labels: unknown = null;

/** What the store answers the collection listing with. Reset before every test. */
let collections: unknown[] = [COLLECTION];

/** Every url the app has asked for, so a test can say what it sent as well as what it showed. */
let requested: string[] = [];

/** The same, with the method — for the tests that care whether something was read or written. */
let calls: { method: string; url: string }[] = [];

const GEOMETRY = {
  summary: {
    id: 'standard-4x4', name: '4x4', kind: 'standard', size: 4,
    blockSize: { row: 2, col: 2 }, gridCount: 1, cellCount: 16,
    extent: { row: 4, col: 4 },
  },
  symbols: ['1', '2', '3', '4'],
  grids: [{ id: 0, name: 'g', origin: { row: 0, col: 0 }, blockSize: { row: 2, col: 2 }, size: 4 }],
  cells: Array.from({ length: 16 }, (_, i) => ({
    id: i,
    name: `${Math.floor(i / 4) + 1}-${(i % 4) + 1}`,
    position: { row: Math.floor(i / 4), col: i % 4 },
    gridIds: [0],
    blockId: Math.floor(Math.floor(i / 4) / 2) * 2 + Math.floor((i % 4) / 2),
  })),
};

/**
 * Shapes the list of geometries offers besides the board's own — only ever listed, never drawn, so
 * that the leaderboard has a 9x9 to price a solve against and a figure of several grids.
 */
const OTHER_SHAPES = [
  {
    id: 'standard-9x9', name: '9x9', kind: 'standard', size: 9,
    blockSize: { row: 3, col: 3 }, gridCount: 1, cellCount: 81, extent: { row: 9, col: 9 },
  },
  {
    id: 'cross5-9x9', name: '5-cross 9x9', kind: 'cross5', size: 9,
    blockSize: { row: 3, col: 3 }, gridCount: 5, cellCount: 369, extent: { row: 21, col: 21 },
  },
];

/** One clue in cell 0, so every other cell is editable. */
const PUZZLE = {
  // a stored puzzle carries its own id, which is what a recorded solve names
  id: 'abc123',
  geometryId: 'standard-4x4',
  name: 'test puzzle',
  values: '1000000000000000',
  state: 'Open',
  givens: [0],
  cells: [],
};

/**
 * What the engine says the candidates are, which is what Fill marks writes onto the board.
 *
 * Only two cells carry any, and deliberately: the whole point of the fill is that one press writes
 * every cell it was given, so a fixture with two makes "both arrived" an assertion rather than a
 * shrug. Cell 0 is the clue and has none, as a filled cell never does.
 */
const DESCRIBED = {
  geometryId: 'standard-4x4',
  name: 'test puzzle',
  values: PUZZLE.values,
  state: 'Open',
  givens: [0],
  cells: [
    { id: 1, given: false, candidates: ['2', '3'] },
    { id: 5, given: false, candidates: ['3', '4'] },
  ],
};

/**
 * What the server hands back for the opened puzzle. Reset before every test; a test that is about
 * what a puzzle is worth sets a rating on it first.
 */
let opened: unknown = PUZZLE;

/** The roster the app reads on mount, and what the chosen player has solved. */
const PLAYERS = [{ id: 'player', name: 'Player', solved: 0, createdAt: '2026-09-01T00:00:00+00:00' }];

let results: unknown = [];

/** A real 4x4 solution whose first cell is the puzzle's one clue. */
const SOLUTION = '1234341221434321';

interface RecordedSolve {
  puzzleId: string;
  elapsedMs: number;
  hintsUsed: number;
  marksFilled?: boolean;
  checks?: number;
}

/** Every solve the app has posted, so a test can say what it filed and how often. */
let recorded: RecordedSolve[] = [];

interface SavedBoard {
  values: string;
  marks: string[];
}

/** The restore point the stubbed host holds for the open puzzle, or null for none. */
let restorePoint: (SavedBoard & { puzzleId: string; savedAt: string }) | null = null;

/** Whether the solver is refusing, as a host that cannot be reached for a moment does. */
let solverDown = false;

/** Every board the app has put aside, so a test can say what it sent. */
let savedBoards: SavedBoard[] = [];

interface StoredGame extends SavedBoard {
  name: string;
  history: SavedBoard[];
  elapsedMs: number;
  hintKeys: string[];
  checkKeys: string[];
  marksFilled: boolean;
}

/**
 * The games in progress the stubbed host holds, by puzzle id — one player's, since the stub only
 * ever has one at a time. A PUT replaces one, a DELETE removes it, and recording a solve throws its
 * game away, the way the real host does in the same write.
 */
let games: Record<string, StoredGame & { startedAt: string; savedAt: string }> = {};

/** What the stubbed host says about friends: nobody, and nobody asking, unless a test says so. */
let friendsOf: { friends: unknown[]; incoming: unknown[]; outgoing: unknown[] } = {
  friends: [], incoming: [], outgoing: [],
};

/** Who the friend search finds. */
let searchable: { id: string; name: string; relation: string }[] = [];

/** Every friend request the app sent, and every one it took back. */
let befriended: string[] = [];
let unfriended: string[] = [];

/** What a friend has solved, by their id. */
let friendResults: Record<string, unknown[]> = {};

/** The leaderboard the stubbed host answers with, for whichever puzzle is asked about. */
let leaderboard: unknown[] = [];

/** Everything the reader and their friends have solved, which the central leaderboard is built from. */
let circleResults: unknown[] = [];

/** The games together the stubbed host lists for the reader. */
let coopGames: unknown[] = [];

/** The figure the stubbed host lays a puzzle out on, and the answer its solver gives. */
let drawn: unknown = GEOMETRY;
let answer = SOLUTION;

/** What describing a board answers with — the candidates Fill marks writes. */
let described: unknown = DESCRIBED;

/**
 * Two 4x4 grids sharing one 2x2 block — grid 0 at the top left, grid 1 two cells down and across —
 * the smallest board two people can split. Cells are numbered in reading order over the figure.
 */
const TWIN = (() => {
  const cells: unknown[] = [];

  for (let row = 0; row < 6; row++) {
    for (let col = 0; col < 6; col++) {
      const gridIds = [...(row < 4 && col < 4 ? [0] : []), ...(row >= 2 && col >= 2 ? [1] : [])];
      if (gridIds.length === 0) continue;

      cells.push({
        id: cells.length,
        name: `${row}-${col}`,
        position: { row, col },
        gridIds,
        blockId: Math.floor(row / 2) * 3 + Math.floor(col / 2),
      });
    }
  }

  return {
    summary: {
      id: 'composed-twin', name: 'Twin', abbreviation: 'twin', kind: 'composed', size: 4,
      blockSize: { row: 2, col: 2 }, gridCount: 2, cellCount: cells.length, extent: { row: 6, col: 6 },
    },
    symbols: ['1', '2', '3', '4'],
    grids: [
      { id: 0, name: 'a', origin: { row: 0, col: 0 }, blockSize: { row: 2, col: 2 }, size: 4 },
      { id: 1, name: 'b', origin: { row: 2, col: 2 }, blockSize: { row: 2, col: 2 }, size: 4 },
    ],
    cells,
  };
})();

/**
 * The twin's answer, row by row over the figure: grid 0 is 1234/3412/2143/4321 and grid 1, which
 * shares grid 0's bottom-right block, is 4312/2134/3421/1243.
 */
const TWIN_SOLUTION = '1234' + '3412' + '214312' + '432134' + '3421' + '1243';

/** The three cells the twin's puzzle leaves out: one in each half, and one in the block they share. */
const MINE = 0;
const THEIRS = 27;
const SHARED = 16;

const TWIN_CLUES = [...TWIN_SOLUTION].map((symbol, id) => ([MINE, THEIRS, SHARED].includes(id) ? '0' : symbol)).join('');

/** The game together, as the stubbed host holds it — the reader is the guest, with grid 0. */
let shared: {
  id: string;
  values: string;
  marks: string[];
  status: {
    version: number;
    guestUndo: number;
    hintKeys: string[];
    accepted: boolean;
    results?: unknown[];
    [key: string]: unknown;
  };
  [key: string]: unknown;
} | null = null;

/** The open stream of the game together, for a test to push the other player's moves down. */
let coopStream: ReadableStreamDefaultController<Uint8Array> | null = null;

/** What the reader sent the game together, in order. */
let coopSent: { kind: string; body: unknown }[] = [];

/** Puts a game together on the stubbed host, the reader asked by a friend to play the twin. */
function shareTwin() {
  drawn = TWIN;
  answer = TWIN_SOLUTION;
  described = {
    geometryId: 'composed-twin',
    name: 'Twins',
    values: TWIN_CLUES,
    state: 'Open',
    givens: [],
    cells: [
      { id: MINE, given: false, candidates: ['1', '2'] },
      { id: SHARED, given: false, candidates: ['2', '4'] },
      { id: THEIRS, given: false, candidates: ['3', '4'] },
    ],
  };
  opened = { ...PUZZLE, id: 'twin1', geometryId: 'composed-twin', values: TWIN_CLUES, givens: [] };

  shared = {
    id: 'g1',
    puzzleId: 'twin1',
    geometryId: 'composed-twin',
    name: 'Twins',
    shape: 'Twin 4x4',
    clues: TWIN_CLUES,
    host: { id: 'friend', name: 'Friend', grids: [1] },
    guest: { id: 'player', name: 'Player', grids: [0] },
    values: TWIN_CLUES,
    marks: Array.from({ length: TWIN_CLUES.length }, () => ''),
    status: {
      version: 1, elapsedMs: 0, running: true, present: ['friend'], hintKeys: [], checkKeys: [],
      marksFilled: false, hostUndo: 0, guestUndo: 0, accepted: false, left: [] as string[],
    },
    createdAt: '2026-10-08T10:00:00Z',
    updatedAt: '2026-10-08T10:00:00Z',
  };

  coopGames = [shared];
}

// ---- duels -------------------------------------------------------------------------------------

/** A duel as the stubbed host holds it. */
type StubDuel = Record<string, unknown> & {
  id: string;
  state: string;
  version: number;
  challenger: { id: string; name: string; filled: number };
  opponent: { id: string; name: string; filled: number };
};

/** The duels the stubbed host lists for the reader. */
let duels: StubDuel[] = [];

/** What the host says to a challenge instead of making one, when set: a 409 with this reason. */
let duelRefusal: string | null = null;

/** The open stream of the duel, for a test to push the other player's progress down. */
let duelStream: ReadableStreamDefaultController<Uint8Array> | null = null;

/** What the reader sent the duels, in order. */
let duelSent: { kind: string; body: unknown }[] = [];

/** A duel on the 4x4, between the reader and a friend, as the host would describe it. */
function makeDuel(challenger: 'player' | 'friend', overrides: Record<string, unknown> = {}): StubDuel {
  const player = { id: 'player', name: 'Player', filled: 0 };
  const friend = { id: 'friend', name: 'Friend', filled: 0 };

  return {
    id: 'd1',
    puzzleId: 'abc123',
    geometryId: 'standard-4x4',
    name: 'test puzzle',
    shape: '4x4',
    clues: PUZZLE.values,
    challenger: challenger === 'player' ? player : friend,
    opponent: challenger === 'player' ? friend : player,
    blanks: 15,
    state: 'invited',
    version: 1,
    createdAt: '2026-10-10T10:00:00Z',
    ...overrides,
  };
}

/** The duel moved on by a change, its version with it, the way every change on the host does. */
function duelChange(changes: Record<string, unknown>): StubDuel {
  const duel = duels[0]!;
  Object.assign(duel, changes, { version: duel.version + 1 });
  return duel;
}

/** Sends the duel as it now stands down the open stream. */
function duelEvent(duel: StubDuel) {
  duelStream?.enqueue(new TextEncoder().encode(`data: ${JSON.stringify(duel)}\n\n`));
}

/** Sends an event down the open stream, the way the host hands on the other player's moves. */
function streamEvent(event: unknown) {
  coopStream?.enqueue(new TextEncoder().encode(`data: ${JSON.stringify(event)}\n\n`));
}

/**
 * Applies cells to the stubbed game and reports the change, with both records once the board holds
 * its answer — which is how the real host finishes a game together.
 */
function sharedChange(by: string, cells: { id: number; value: string; marks: string }[]) {
  const game = shared!;
  const values = [...game.values];
  for (const cell of cells) values[cell.id] = cell.value;
  game.values = values.join('');

  const solvedNow = game.values === TWIN_SOLUTION;
  const record = (playerId: string) => ({
    playerId, puzzleId: 'twin1', elapsedMs: 95_000, hintsUsed: 0, checks: 0, marksFilled: false,
    collaborative: true, firstSolvedAt: '2026-10-08T10:00:00Z', lastSolvedAt: '2026-10-08T10:00:00Z', solves: 1,
  });

  game.status = {
    ...game.status,
    version: game.status.version + 1,
    guestUndo: by === 'player' ? game.status.guestUndo + 1 : game.status.guestUndo,
    ...(solvedNow ? { results: [record('friend'), record('player')], running: false } : {}),
  };

  return { kind: 'change', by, cells, status: game.status };
}

/** The other player's move, made on the stubbed host and sent down the reader's stream. */
function partnerMoves(cells: { id: number; value: string; marks: string }[]) {
  act(() => streamEvent(sharedChange('friend', cells)));
}

const NAKED_SINGLE = {
  index: 0,
  strategy: 'Naked Single',
  level: 'Beginner',
  priority: 5,
  type: 'Cell',
  changes: [{ cellId: 5, cellName: '2-2', symbols: ['4'] }],
};

/** A hint that is a deduction, as the hint endpoint wraps one. */
function deduction(step: typeof NAKED_SINGLE) {
  return { step, wrongValues: [], missingCandidates: [] };
}

/** What the hint endpoint answers with. The same step twice is the same hint twice. */
let hint: unknown = deduction(NAKED_SINGLE);

/** Every body the app posted to the hint endpoint, so a test can say what it sent. */
let hintRequests: unknown[] = [];

/**
 * The catalogue the techniques screen is built from — two levels, so the per-level control has
 * something to be per.
 */
const TECHNIQUES = [
  {
    slug: 'naked-single', name: 'Naked Single', level: 'Beginner', priority: 5,
    type: 'Cell', requiresUniqueSolution: false,
    summary: 'One candidate left in a cell.', description: '', exampleCount: 1,
  },
  {
    slug: 'hidden-single', name: 'Hidden Single', level: 'Beginner', priority: 14,
    type: 'Cell', requiresUniqueSolution: false,
    summary: 'One cell left for a symbol in a house.', description: '', exampleCount: 1,
  },
  {
    slug: 'x-wing', name: 'X-Wing', level: 'Advanced', priority: 140,
    type: 'PencilMark', requiresUniqueSolution: false,
    summary: 'Two rows confining a candidate to the same two columns.',
    description: '', exampleCount: 1,
  },
];

/** A rating as it comes back on a puzzle asked for by id: current, finished, with its counts. */
function ratedWith(counts: Record<string, number>, extra: Record<string, unknown> = {}) {
  return {
    level: 'Beginner',
    maxLevel: 'Beginner',
    label: 'beginner',
    solved: true,
    backtrackCount: 0,
    stepCount: 20,
    current: true,
    strategyCounts: counts,
    ...extra,
  };
}

/**
 * How the stubbed host says somebody becomes a player, and who it currently thinks is asking.
 *
 * `choose` by default, because that is the shape every test below this line was written against: a
 * name off a list, and nobody until somebody says. The sign-in tests set `code` instead, which is
 * what a published host answers and what puts the two screens in front of the app.
 */
let signInMode: 'code' | 'choose' = 'choose';
let signedIn: unknown = null;

/**
 * What the stubbed host says it is running as.
 *
 * `Production` by default, which is what the deployment pins and therefore what "the Pi answered"
 * looks like: no badge. The tests below set it to the other thing.
 */
let environment: string | undefined = 'Production';

/** Every address a code was asked for, so a test can say who was written to. */
let codesRequested: string[] = [];

/** The digits the stubbed host will accept. Anything else is refused the way a real one refuses. */
const CODE = '123456';

function stubApi() {
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input);
    requested.push(url);
    calls.push({ method: init?.method ?? 'GET', url });

    // Before everything else: these decide whether the app renders at all, and two of them answer
    // with a status rather than a body.
    if (url.endsWith('/health')) {
      return json({ status: 'ok', signIn: signInMode, environment });
    }

    if (url.includes('/puzzles/solve') && solverDown) return problem(503, 'The solver is away.');

    if (url.endsWith('/auth/me')) {
      return signedIn ? json(signedIn) : problem(401, 'Not signed in');
    }

    if (url.endsWith('/auth/request') && init?.method === 'POST') {
      codesRequested.push((JSON.parse(String(init.body)) as { email: string }).email);

      // 204 whoever the address belongs to, which is the whole point of the endpoint.
      return new Response(null, { status: 204 });
    }

    if (url.endsWith('/auth/verify') && init?.method === 'POST') {
      const offered = JSON.parse(String(init.body)) as { email: string; code: string };

      if (offered.code !== CODE) return problem(400, 'That code is not right, or it has expired.');

      signedIn = PLAYERS[0];

      return json({
        token: 'a-session-token',
        expiresAt: '2027-09-13T10:00:00+00:00',
        player: PLAYERS[0],
      });
    }

    if (url.endsWith('/auth/logout') && init?.method === 'POST') {
      signedIn = null;
      return new Response(null, { status: 204 });
    }

    if (url.includes('/results') && init?.method === 'POST') {
      recorded.push(JSON.parse(String(init.body)) as RecordedSolve);

      const solve = recorded[recorded.length - 1]!;

      // the same write that files the solve throws the game in progress away
      delete games[solve.puzzleId];

      return new Response(JSON.stringify({
        playerId: 'player',
        puzzleId: 'abc123',
        elapsedMs: solve.elapsedMs,
        hintsUsed: solve.hintsUsed,
        marksFilled: solve.marksFilled ?? false,
        checks: solve.checks ?? 0,
        firstSolvedAt: '2026-09-13T10:00:00+00:00',
        lastSolvedAt: '2026-09-13T10:00:00+00:00',
        solves: 1,
      }), { status: 200, headers: { 'Content-Type': 'application/json' } });
    }

    // A game in progress, one per puzzle: PUT replaces it, DELETE removes it, and a GET answers 204
    // while there is none — the shape the real host has.
    const game = /\/players\/[^/]+\/games\/([^/?]+)$/.exec(url);
    if (game) {
      const id = decodeURIComponent(game[1]!);

      if (init?.method === 'PUT') {
        const sent = JSON.parse(String(init.body)) as StoredGame;
        const now = new Date().toISOString();
        games[id] = { ...sent, startedAt: games[id]?.startedAt ?? now, savedAt: now };

        return new Response(null, { status: 204 });
      }

      if (init?.method === 'DELETE') {
        delete games[id];
        return new Response(null, { status: 204 });
      }

      const held = games[id];

      return held
        ? json({
            puzzleId: id, geometryId: 'standard-4x4', clues: PUZZLE.values, ...held,
          })
        : new Response(null, { status: 204 });
    }

    if (/\/players\/[^/]+\/games$/.test(url)) {
      const rating = (opened as { rating?: unknown }).rating;

      return json(Object.entries(games).map(([id, held]) => ({
        puzzleId: id,
        geometryId: 'standard-4x4',
        name: held.name,
        clues: PUZZLE.values,
        filled: [...held.values].filter((c) => c !== '0').length,
        total: held.values.length,
        elapsedMs: held.elapsedMs,
        startedAt: held.startedAt,
        savedAt: held.savedAt,
        ...(rating ? { rating } : {}),
      })));
    }

    // ---- games together: the list, and one game — joining it, its stream, and what is sent to it
    if (/\/players\/[^/]+\/coop$/.test(url) && (init?.method ?? 'GET') === 'GET') return json(coopGames);

    if (/\/players\/[^/]+\/coop$/.test(url) && init?.method === 'POST') {
      coopSent.push({ kind: 'invite', body: JSON.parse(String(init.body)) });
      return json(shared);
    }

    const together = /\/players\/[^/]+\/coop\/[^/]+(?:\/(events|moves|undo|help))?$/.exec(url);
    if (together && shared) {
      const game = shared;
      const part = together[1];
      const method = init?.method ?? 'GET';

      // joining: saying yes, or coming back to a game the reader left
      if (!part && method === 'PUT') {
        coopSent.push({ kind: 'join', body: null });
        game.status = {
          ...game.status,
          accepted: true,
          left: (game.status.left as string[]).filter((id) => id !== 'player'),
          version: game.status.version + 1,
        };
        return json(game);
      }

      // leaving: the reader is out, and the game goes on for the other
      if (!part && method === 'DELETE') {
        coopSent.push({ kind: 'leave', body: null });
        game.status = {
          ...game.status,
          left: [...(game.status.left as string[]), 'player'],
          version: game.status.version + 1,
        };
        return new Response(null, { status: 204 });
      }

      if (!part) return json(game);

      if (part === 'events') {
        const signal = init?.signal;

        return new Response(new ReadableStream<Uint8Array>({
          start(controller) {
            coopStream = controller;
            controller.enqueue(new TextEncoder().encode(
              `data: ${JSON.stringify({ kind: 'snapshot', status: game.status, game })}\n\n`));

            signal?.addEventListener('abort', () => {
              try {
                controller.error(new DOMException('Aborted', 'AbortError'));
              } catch {
                // already closed
              }
            });
          },
        }), { status: 200, headers: { 'Content-Type': 'text/event-stream' } });
      }

      const sent = init?.body ? JSON.parse(String(init.body)) as Record<string, unknown> : {};
      coopSent.push({ kind: part, body: sent });

      if (part === 'moves') {
        return json(sharedChange('player', sent.cells as { id: number; value: string; marks: string }[]));
      }

      if (part === 'undo') {
        game.status = {
          ...game.status, version: game.status.version + 1, guestUndo: Math.max(0, game.status.guestUndo - 1),
        };
        return json({ kind: 'change', by: 'player', cells: [], status: game.status });
      }

      game.status = {
        ...game.status,
        version: game.status.version + 1,
        hintKeys: sent.hintKey ? [...game.status.hintKeys, String(sent.hintKey)] : game.status.hintKeys,
      };
      return json({ kind: 'status', status: game.status });
    }

    // ---- duels: the list, a challenge, and one duel — accepting, leaving, its stream, the board
    if (/\/players\/[^/]+\/duels$/.test(url) && (init?.method ?? 'GET') === 'GET') return json(duels);

    if (/\/players\/[^/]+\/duels$/.test(url) && init?.method === 'POST') {
      duelSent.push({ kind: 'challenge', body: JSON.parse(String(init.body)) });
      if (duelRefusal) return problem(409, duelRefusal);

      duels = [makeDuel('player')];
      return json(duels[0]);
    }

    const racing = /\/players\/[^/]+\/duels\/[^/]+(?:\/(events|board))?$/.exec(url);
    if (racing && duels[0]) {
      const part = racing[1];
      const method = init?.method ?? 'GET';

      // accepting: the count is already over by the time the board is drawn, so a test can play
      if (!part && method === 'PUT') {
        duelSent.push({ kind: 'accept', body: null });
        return json(duelChange({ state: 'playing', startsInMs: 0 }));
      }

      if (!part && method === 'DELETE') {
        duelSent.push({ kind: 'leave', body: null });
        const duel = duels[0];
        const started = duel.state !== 'invited';

        return json(duelChange({
          state: 'over',
          outcome: started ? 'forfeit' : duel.challenger.id === 'player' ? 'withdrawn' : 'declined',
          leftBy: 'player',
          ...(started ? { winnerId: 'friend' } : {}),
        }));
      }

      if (!part) return json(duels[0]);

      if (part === 'events') {
        const signal = init?.signal;

        return new Response(new ReadableStream<Uint8Array>({
          start(controller) {
            duelStream = controller;
            controller.enqueue(new TextEncoder().encode(`data: ${JSON.stringify(duels[0])}\n\n`));

            signal?.addEventListener('abort', () => {
              try {
                controller.error(new DOMException('Aborted', 'AbortError'));
              } catch {
                // already closed
              }
            });
          },
        }), { status: 200, headers: { 'Content-Type': 'text/event-stream' } });
      }

      const sent = JSON.parse(String(init?.body)) as { values: string };
      duelSent.push({ kind: 'board', body: sent });

      const duel = duels[0];
      const me = duel.challenger.id === 'player' ? duel.challenger : duel.opponent;
      me.filled = [...sent.values].filter((c, i) => c !== '0' && PUZZLE.values[i] === '0').length;
      const won = !duel.outcome && sent.values === answer;

      return json(duelChange(won ? { state: 'over', outcome: 'solved', winnerId: 'player', winnerMs: 61_000 } : {}));
    }

    // ---- friends: before the generic /players branches, which would answer with the roster
    if (url.includes('/friends/search')) return json(searchable);

    const friendship = /\/players\/[^/]+\/friends\/([^/?]+)$/.exec(url);
    if (friendship) {
      const other = decodeURIComponent(friendship[1]!);

      if (init?.method === 'DELETE') {
        unfriended.push(other);
        return new Response(null, { status: 204 });
      }

      befriended.push(other);
      const name = searchable.find((p) => p.id === other)?.name ?? other;

      return json({ id: other, name, relation: 'outgoing' });
    }

    if (url.endsWith('/friends')) return json(friendsOf);

    if (url.includes('/leaderboard')) return json({ puzzleId: 'abc123', results: leaderboard });

    // the circle's solves, before the per-player branch below, which would not match it anyway
    if (url.includes('/circle/results')) return json(circleResults);

    // a friend's solves, by whose they are
    const theirs = /\/players\/([^/]+)\/results/.exec(url);
    if (theirs && friendResults[decodeURIComponent(theirs[1]!)]) {
      return json(friendResults[decodeURIComponent(theirs[1]!)]);
    }

    // One per puzzle, so a PUT replaces it and a GET answers 204 while there is none — the shape
    // the real host has. Before the generic branches, which would answer it with an empty object.
    if (url.includes('/restore-points/')) {
      if (init?.method === 'PUT') {
        const sent = JSON.parse(String(init.body)) as SavedBoard;
        savedBoards.push(sent);
        restorePoint = { puzzleId: 'abc123', ...sent, savedAt: new Date().toISOString() };

        return json(restorePoint);
      }

      return restorePoint ? json(restorePoint) : new Response(null, { status: 204 });
    }

    if (url.includes('/puzzles/hint')) hintRequests.push(JSON.parse(String(init?.body)));

    const body =
      url.includes('/geometries/') ? drawn
      // the statistics screen and the leaderboard ask for the list; the board asks for one by id
      : url.endsWith('/geometries') ? [GEOMETRY.summary, ...OTHER_SHAPES]
      // the label index, before the plain collections listing which would otherwise swallow it
      : url.includes('/collections/') && url.endsWith('/labels')
        ? labels ?? [{ label: TODAY, count: 1, difficulties: ['beginner'] }]
      : url.endsWith('/collections') ? collections
      // who is playing, and what they have already solved in the collection being browsed
      : url.includes('/results') ? results
      : url.endsWith('/players') ? PLAYERS
      // before the by-id branch, which would otherwise answer these with the puzzle
      : url.includes('/puzzles/solve') ? {
          solutionCount: 1, values: answer, state: 'Solved', iterations: 1, elapsedMs: 1,
        }
      : url.includes('/puzzles/hint') ? hint
      // describing a board — what Fill marks asks for. Before the listing branch, which wants a
      // query string, and before the by-id one, which wants a trailing slash
      : url.endsWith('/puzzles') && init?.method === 'POST' ? described
      : url.endsWith('/techniques') ? TECHNIQUES
      : url.endsWith('/strategies') ? [{
          slug: 'naked-single', name: 'Naked Single', level: 'Beginner',
          priority: 5, type: 'Cell', requiresUniqueSolution: false,
        }]
      : url.includes('/puzzles?') ? {
          puzzles: [{
            id: 'abc123',
            name: 'easy #1',
            puzzleTypeId: 'classic-4x4',
            geometryId: 'standard-4x4',
            givenCount: 1,
          }],
          total: 1,
          page: 1,
          pageSize: 60,
        }
      : url.includes('/puzzles/') ? opened
      : {};

    return new Response(JSON.stringify(body), {
      status: 200,
      headers: { 'Content-Type': 'application/json' },
    });
  }));
}

/** Renders the player at the home screen, which is where it opens. */
async function home() {
  const { App } = await import('./App');
  render(<App />);

  await screen.findByText('Daily Challenge');
}

/** Taps something by the text on it, whatever element that text is actually in. */
async function tap(text: string) {
  const target = await screen.findByText(text);
  await act(async () => { target.click(); });
}

/**
 * Renders the player and opens the one puzzle, leaving it on the game screen.
 *
 * The real route in: the Daily Challenge tile, then the difficulty the stubbed day offers. The day
 * needs no tap of its own — the screen opens on today, and today is what the stub is filled with.
 */
async function mount() {
  await home();
  await tap('Daily Challenge');
  await tap('Beginner');

  await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());
}

/** Leaves the puzzle, the way the header's back button does. */
async function back() {
  const button = document.querySelector('.game .bar button[aria-label="Back"]');
  await act(async () => { (button as HTMLButtonElement).click(); });
  await waitFor(() => expect(document.querySelector('.board svg')).toBeNull());
}

/** Goes to the games in progress and opens one by its name. */
async function reopen(name: string) {
  window.location.hash = 'progress';
  await tap(name);
  await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());
}

/** Clicks a cell on the board, the way a tap does. */
function selectCell(cellId: number) {
  const group = document.querySelectorAll('.board svg > g')[cellId];
  act(() => {
    group?.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
  });
}

/** What that cell shows: its value, and the marks under it. */
function cellContents(cellId: number) {
  const group = document.querySelectorAll('.board svg > g')[cellId];
  const texts = [...(group?.querySelectorAll('text') ?? [])];
  const sizeOf = (t: Element) => Number(t.getAttribute('font-size') ?? 0);
  const big = texts.filter((t) => sizeOf(t) > 4);

  return {
    value: big.map((t) => t.textContent).join('') || null,
    marks: texts.filter((t) => sizeOf(t) <= 4).map((t) => t.textContent),
  };
}

/** A cell's own rects — its background and its value — without the flashes playing over it. */
function valueRects(cell: Element | undefined): Element[] {
  return [...(cell?.querySelectorAll('rect') ?? [])].filter((rect) => !rect.classList.contains('flash'));
}

function typeDigit(symbol: string) {
  act(() => {
    window.dispatchEvent(new KeyboardEvent('keydown', {
      key: symbol, code: `Digit${symbol}`, bubbles: true, cancelable: true,
    }));
  });
}

function tapPad(symbol: string) {
  const key = [...document.querySelectorAll('.pad button')].find((b) => b.textContent === symbol);
  act(() => {
    key?.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
    key?.dispatchEvent(new PointerEvent('pointerup', { bubbles: true }));
  });
}

/** Fills every empty cell with the right answer, the way somebody finishing a puzzle does. */
async function solveIt() {
  for (let cell = 1; cell < SOLUTION.length; cell++) {
    selectCell(cell);
    typeDigit(SOLUTION[cell]!);
  }

  // the board being full is what sets the rest off: it is checked, and then recorded
  await waitFor(() => expect(document.querySelector('.statusline')?.textContent).toBeTruthy());
}

function pressHint() {
  const button = [...document.querySelectorAll('.actions button')].find((b) => b.textContent === 'Hint');
  act(() => { (button as HTMLButtonElement).click(); });
}

function toggleMarksMode() {
  const button = [...document.querySelectorAll('.actions button')].find((b) => b.textContent === 'Marks');
  act(() => { (button as HTMLButtonElement).click(); });
}

function pressUndo() {
  const button = [...document.querySelectorAll('.actions button')].find((b) => b.textContent === 'Undo');
  act(() => { (button as HTMLButtonElement).click(); });
}

/** Writes a mark in a cell, the way somebody in Marks mode does. */
function markCell(cellId: number, symbol: string) {
  toggleMarksMode();
  selectCell(cellId);
  typeDigit(symbol);
  toggleMarksMode();
}

/** Says who is at the keyboard, which is how this browser remembers it. */
function playingAs(playerId: string) {
  localStorage.setItem('multisudoku:player', playerId);
}

/**
 * Waits until the list of games has been read since the last one was written — what the app does
 * once a game left behind has actually reached the server.
 */
async function gamesSettled() {
  // findLastIndex is ES2023, a year past what this project compiles against
  const last = (matches: (call: { method: string; url: string }) => boolean) =>
    calls.reduce((found, call, index) => (matches(call) ? index : found), -1);

  await waitFor(() => {
    const lastWrite = last((call) => /\/games\//.test(call.url) && call.method !== 'GET');
    const lastList = last((call) => /\/games$/.test(call.url) && call.method === 'GET');

    expect(lastList).toBeGreaterThan(lastWrite);
  });
}

/** Presses one of the actions under the board, by its label. */
async function pressAction(label: string) {
  const button = [...document.querySelectorAll('.actions button')].find((b) => b.textContent === label);
  await act(async () => { (button as HTMLButtonElement).click(); });
}

/** The two shapes of response the stub hands back, so the branches above read as one line each. */
function json(body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status: 200,
    headers: { 'Content-Type': 'application/json' },
  });
}

function problem(status: number, detail: string): Response {
  return new Response(JSON.stringify({ title: 'Refused', status, detail }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  });
}

beforeEach(() => {
  opened = PUZZLE;
  collections = [COLLECTION];
  labels = null;
  requested = [];
  calls = [];
  games = {};
  friendsOf = { friends: [], incoming: [], outgoing: [] };
  searchable = [];
  befriended = [];
  unfriended = [];
  friendResults = {};
  leaderboard = [];
  circleResults = [];
  coopGames = [];
  drawn = GEOMETRY;
  answer = SOLUTION;
  described = DESCRIBED;
  shared = null;
  coopStream = null;
  coopSent = [];
  duels = [];
  duelRefusal = null;
  duelStream = null;
  duelSent = [];
  results = [];
  recorded = [];
  restorePoint = null;
  solverDown = false;
  savedBoards = [];
  hint = deduction(NAKED_SINGLE);
  hintRequests = [];
  signInMode = 'choose';
  signedIn = null;
  environment = 'Production';
  codesRequested = [];
  stubApi();
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.resetModules();
  window.location.hash = '';

  // colour mode and the theme are remembered on purpose, and jsdom keeps one localStorage for the
  // whole file — a test that turns colours on would otherwise start every test after it in colour
  // mode, where the assertions about glyphs are looking for text that is no longer drawn
  localStorage.clear();
});

describe('the player, entering a symbol', () => {
  it('places a value when Marks is off, whichever route the symbol came in by', async () => {
    await mount();

    selectCell(1);
    tapPad('2');
    expect(cellContents(1)).toEqual({ value: '2', marks: [] });

    selectCell(5);
    typeDigit('3');
    expect(cellContents(5)).toEqual({ value: '3', marks: [] });
  });

  it('writes a mark when Marks is on, whichever route the symbol came in by', async () => {
    await mount();
    toggleMarksMode();

    selectCell(1);
    tapPad('2');
    expect(cellContents(1)).toEqual({ value: null, marks: ['2'] });

    // the regression: this route used to ignore Marks mode and set a value
    selectCell(5);
    typeDigit('3');
    expect(cellContents(5)).toEqual({ value: null, marks: ['3'] });
  });

  it('turns Marks on from the M key, the same switch the button is', async () => {
    await mount();

    act(() => {
      window.dispatchEvent(new KeyboardEvent('keydown', {
        key: 'm', code: 'KeyM', bubbles: true, cancelable: true,
      }));
    });

    const button = [...document.querySelectorAll('.actions button')].find((b) => b.textContent === 'Marks');
    expect(button?.getAttribute('aria-pressed')).toBe('true');
    expect(document.querySelector('.pad.marking')).not.toBeNull();

    selectCell(5);
    typeDigit('3');
    expect(cellContents(5)).toEqual({ value: null, marks: ['3'] });
  });

  it('agrees between the pad and the keyboard in both modes', async () => {
    await mount();

    // a fresh pair of cells per mode: a cell that already holds a value refuses a mark, so
    // reusing cells would let the two routes agree for the wrong reason
    const cells = { false: [1, 2], true: [5, 6] } as const;

    for (const marking of [false, true] as const) {
      if (marking) toggleMarksMode();

      const [padCell, keyCell] = cells[`${marking}`];

      selectCell(padCell);
      tapPad('4');
      const tapped = cellContents(padCell);

      selectCell(keyCell);
      typeDigit('4');
      const typed = cellContents(keyCell);

      expect(typed).toEqual(tapped);
      // and it is actually doing something in this mode, not agreeing by both doing nothing
      expect(marking ? typed.marks : [typed.value]).toEqual(['4']);

      if (marking) toggleMarksMode();
    }
  });

  it('takes a pad key as it goes down, without waiting for it to come back up', async () => {
    await mount();
    const key = [...document.querySelectorAll('.pad button')].find((b) => b.textContent === '2')!;

    selectCell(1);
    act(() => { key.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, button: 0 })); });

    expect(cellContents(1)).toEqual({ value: '2', marks: [] });
  });

  it('takes a key held down as one press, never as a mark', async () => {
    await mount();
    const key = [...document.querySelectorAll('.pad button')].find((b) => b.textContent === '2')!;

    // longer than the hold that used to write a mark instead
    selectCell(1);
    act(() => { key.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, button: 0 })); });
    await act(() => new Promise((resolve) => setTimeout(resolve, 500)));
    act(() => { key.dispatchEvent(new PointerEvent('pointerup', { bubbles: true, button: 0 })); });

    expect(cellContents(1)).toEqual({ value: '2', marks: [] });
  });

  it('does not take a right click on a pad key as a press', async () => {
    await mount();
    const key = [...document.querySelectorAll('.pad button')].find((b) => b.textContent === '2')!;

    selectCell(1);
    act(() => { key.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, button: 2 })); });

    expect(cellContents(1).value).toBeNull();
  });

  it('leaves a given alone', async () => {
    await mount();

    selectCell(0);
    typeDigit('3');

    expect(cellContents(0).value).toBe('1');
  });

  it('draws colours instead of glyphs once colour mode is on, and the keys still work', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    expect(cellContents(1).value).toBe('2');

    const colours = [...document.querySelectorAll('.bar button')].find(
      (b) => b.getAttribute('aria-pressed') !== null,
    );
    act(() => { (colours as HTMLButtonElement).click(); });

    // the glyph is gone and a patch of the symbol's colour is in its place. Cell 1 has one rect for
    // the cell itself, so a second one is the value — leaving out the flash a value going in sets
    // off, which is a rect too, and in colour mode drawn over the patch.
    expect(cellContents(1).value).toBeNull();
    const group = document.querySelectorAll('.board svg > g')[1];
    const patch = valueRects(group).at(-1);
    expect(patch?.getAttribute('fill')).toMatch(/^var\(--symbol-2, /);

    // the alphabet did not change, so the key that wrote a 2 still writes one
    selectCell(5);
    typeDigit('3');
    const other = document.querySelectorAll('.board svg > g')[5];
    const written = valueRects(other).at(-1);
    expect(written?.getAttribute('fill')).toMatch(/^var\(--symbol-3, /);

    // and the pad says which key that was, which is the only legend colour mode leaves
    const padKey = [...document.querySelectorAll('.pad .padkey.coloured')].find(
      (b) => b.textContent === '3',
    );
    expect(padKey?.querySelector('.padswatch')).not.toBeNull();
  });

  it('undoes a mark and a value alike', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    expect(cellContents(1).value).toBe('2');

    const undo = [...document.querySelectorAll('.actions button')].find((b) => b.textContent === 'Undo');
    act(() => { (undo as HTMLButtonElement).click(); });

    expect(cellContents(1).value).toBeNull();
  });
});

describe('the player, clearing marks as values go in', () => {
  /**
   * The setting is on unless somebody turns it off, so the tests of what it does need nothing in
   * storage — which is itself the test of the default. Turning it off goes through storage rather
   * than through the settings screen, because what is being tested here is what the board does
   * with the answer; one test below goes the long way round to prove the switch is wired to the
   * same key.
   */
  function autoClearOff() {
    localStorage.setItem('multisudoku:auto-clear-notes', 'off');
  }

  it('leaves every mark alone once the setting is off', async () => {
    autoClearOff();
    await mount();

    markCell(5, '3');
    selectCell(1);
    typeDigit('3');

    // the old behaviour exactly: a player's marks are their reasoning, not a derived fact
    expect(cellContents(5).marks).toEqual(['3']);
  });

  it('rubs the symbol out of the block, the row and the column on a browser never told', async () => {
    await mount();

    markCell(5, '3');   // same block and same column as cell 1
    markCell(2, '3');   // same row
    markCell(10, '3');  // neither: a different block, row and column

    selectCell(1);
    typeDigit('3');

    expect(cellContents(5).marks).toEqual([]);
    expect(cellContents(2).marks).toEqual([]);
    expect(cellContents(10).marks).toEqual(['3']);
  });

  it('leaves the other symbols in a cell it clears', async () => {
    await mount();

    markCell(5, '3');
    markCell(5, '4');

    selectCell(1);
    typeDigit('3');

    expect(cellContents(5).marks).toEqual(['4']);
  });

  it('gives the marks back on one press of Undo, together with the value', async () => {
    // The whole safety of the feature. A value in the wrong cell must cost one press to take
    // back, marks and all — otherwise the convenience is a trap.
    await mount();

    markCell(5, '3');
    markCell(2, '3');

    selectCell(1);
    typeDigit('3');
    expect(cellContents(1).value).toBe('3');

    pressUndo();

    expect(cellContents(1).value).toBeNull();
    expect(cellContents(5).marks).toEqual(['3']);
    expect(cellContents(2).marks).toEqual(['3']);
  });

  it('is turned off from the settings screen, and stays off', async () => {
    await home();
    window.location.hash = 'settings';

    await tap('Auto clear marks');

    expect(localStorage.getItem('multisudoku:auto-clear-notes')).toBe('off');

    // and the board obeys it without a reload, which is why the app owns the answer rather than
    // each screen reading storage for itself
    window.location.hash = '';
    await tap('Daily Challenge');
    await tap('Beginner');
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    markCell(5, '3');
    selectCell(1);
    typeDigit('3');

    expect(cellContents(5).marks).toEqual(['3']);
  });
});

describe('the player, looking for this week', () => {
  it('lists every collection named for the weekly challenge, by the rest of its name', async () => {
    collections = [COLLECTION, ...WEEKLY_COLLECTIONS];
    await home();

    await tap('Weekly Challenge');

    // "XCross" is the case the three hard-coded shapes could not see: it is not the word "cross",
    // so the old match found nothing and the row said there was no collection for it
    await screen.findByText('Clover 9x9');
    await screen.findByText('XCross 9x9');
  });

  it('asks for the week when the puzzles carry dates', async () => {
    collections = [COLLECTION, ...WEEKLY_COLLECTIONS];
    await home();

    await tap('Weekly Challenge');
    await tap('XCross 9x9');

    // a dated collection is a series, so the puzzle is the one that week names rather than a draw
    await screen.findByText(/^Week of /);
    await tap('Beginner');

    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());
    expect(requested.some((url) => url.includes('/puzzles/random'))).toBe(false);
  });

  it('goes straight to the difficulty when nothing here is dated, and draws one', async () => {
    // A collection nobody has named yet is a pool rather than a series. It used to say "nothing
    // has been set yet" about a collection holding forty puzzles, which describes the store
    // rather than the convention it has not followed.
    collections = [COLLECTION, ...WEEKLY_COLLECTIONS];
    labels = [{ count: 40, difficulties: ['beginner'] }];
    playingAs('player');
    await home();

    await tap('Weekly Challenge');
    expect(screen.queryByText(/nothing has been set/i)).toBeNull();

    await tap('Clover 9x9');
    expect(screen.queryByText(/^Week of /)).toBeNull();

    await tap('Beginner');
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    const drawn = requested.find((url) => url.includes('/puzzles/random'))!;
    expect(drawn).toContain('collection=wc-clover');
    expect(drawn).toContain('unsolvedBy=player');
  });

  it('says so when no collection is named for it at all', async () => {
    collections = [COLLECTION];
    await home();

    await tap('Weekly Challenge');

    await screen.findByText(/No collections here are named for the weekly challenge/);
  });
});

describe('the player, looking for this month', () => {
  it('is offered on the home screen beside the other two', async () => {
    await home();

    await screen.findByText('Monthly Challenge');
  });

  it('lists its own collections and not the weekly ones', async () => {
    collections = [COLLECTION, ...WEEKLY_COLLECTIONS, ...MONTHLY_COLLECTIONS];
    await home();

    await tap('Monthly Challenge');

    await screen.findByText('Clover');
    await screen.findByText('5-Cross');

    // the weekly shapes are a different family and stay on their own screen
    expect(screen.queryByText('Clover 9x9')).toBeNull();
  });

  it('steps through months and opens the one the month names', async () => {
    collections = [COLLECTION, ...MONTHLY_COLLECTIONS];
    labels = [{ label: THIS_MONTH, count: 1, difficulties: ['beginner'] }];
    await home();

    await tap('Monthly Challenge');

    // the strip says "March 2026" rather than "2026 March": a month is read, not sorted.
    // Scoped to the face, because the list behind it holds the same text in an <option>.
    const { formatMonthLabel } = await import('./challenges');
    await screen.findByText(formatMonthLabel(THIS_MONTH), { selector: '.dayname' });
    await screen.findByText('This month');

    await tap('Clover');
    await tap('Beginner');

    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    // a month names one puzzle, so it is looked up rather than drawn — the same promise a week
    // makes, and what stops everyone getting a different March
    // not the first /puzzles? call — that one is the single row each shape's glyph is drawn from
    const wanted = `label=${encodeURIComponent(THIS_MONTH)}`;

    expect(requested.some((url) => url.includes('/puzzles?') && url.includes(wanted))).toBe(true);
    expect(requested.some((url) => url.includes('/puzzles/random'))).toBe(false);
  });

  it('says so when no collection is named for it', async () => {
    collections = [COLLECTION, ...WEEKLY_COLLECTIONS];
    await home();

    await tap('Monthly Challenge');

    await screen.findByText(/No collections here are named for the monthly challenge/);
  });
});

describe('the player, asking to be surprised', () => {
  /** Opens Surprise Me and picks the one shape and level the stubbed store offers. */
  async function drawOne() {
    window.location.hash = 'surprise';
    await tap('9x9 Sudoku');
    await tap('Beginner');

    return requested.find((url) => url.includes('/puzzles/random'))!;
  }

  it('asks for one this player has not finished and is not in the middle of', async () => {
    playingAs('player');
    collections = [COLLECTION, SURPRISE_COLLECTION];

    // a game left half-played, which the draw must not hand back
    await mount();
    selectCell(5);
    typeDigit('2');
    await back();
    await gamesSettled();

    const drawn = await drawOne();

    expect(drawn).toContain('collection=bag');
    expect(drawn).toContain('unsolvedBy=player');
    expect(drawn).toContain('exclude=abc123');
  });

  it('lists every collection named for a surprise, by the rest of its name', async () => {
    collections = [COLLECTION, SURPRISE_COLLECTION, ODD_BAG];
    await home();

    window.location.hash = 'surprise';

    await screen.findByText('9x9 Sudoku');
    await screen.findByText('Sudoku x6');
  });

  it('draws each bag from the shape its puzzles are actually on', async () => {
    collections = [COLLECTION, SURPRISE_COLLECTION];
    await home();

    window.location.hash = 'surprise';

    // read off the geometry rather than written down beside a size: the stubbed store is a single
    // 4x4 grid, whatever the collection happens to be called — and the figure is all that says so,
    // the line that used to spell it out having gone
    const figure = await screen.findByRole('img', { name: '1 grids' });
    expect(figure.closest('.tile')?.textContent).toContain('9x9 Sudoku');
    expect(document.querySelector('.tile-status')).toBeNull();
  });

  it('sends neither when nobody is playing and nothing is on the go', async () => {
    collections = [COLLECTION, SURPRISE_COLLECTION];
    await home();

    const drawn = await drawOne();

    // an empty exclusion is nothing to say, not an empty parameter
    expect(drawn).not.toContain('unsolvedBy');
    expect(drawn).not.toContain('exclude');
  });
});

describe('the player, zooming a board', () => {
  /** Spins the wheel over the board, which is the pointerless way into the same gesture. */
  function wheel(deltaY: number) {
    const frame = document.querySelector('.boardzoom')!;

    act(() => {
      frame.dispatchEvent(new WheelEvent('wheel', { bubbles: true, deltaY, clientX: 10, clientY: 10 }));
    });
  }

  function transform() {
    return (document.querySelector('.boardzoom-inner') as HTMLElement).style.transform;
  }

  // the resting transform as this DOM serialises it (jsdom 31 writes translate(0px, 0px) as translate(0px))
  function resting() {
    const probe = document.createElement('div');
    probe.style.transform = 'translate(0px, 0px) scale(1)';
    return probe.style.transform;
  }

  it('puts the board in a frame of its own, and the pad outside it', async () => {
    await mount();

    // the whole point: what zooms is the board, so the keys must not be inside the thing that
    // moves — the browser's own pinch scaled the pad off the bottom of the screen
    const frame = document.querySelector('.boardzoom')!;

    expect(frame.querySelector('svg')).not.toBeNull();
    expect(frame.querySelector('.pad')).toBeNull();
    expect(frame.querySelector('.actions')).toBeNull();
  });

  it('zooms in, offers the way back, and takes it', async () => {
    await mount();

    expect(document.querySelector('.boardzoom .fit')).toBeNull();

    wheel(-100);
    expect(transform()).toContain('scale(1.15)');

    // the way out only exists while there is something to come back from
    const fit = document.querySelector('.boardzoom .fit') as HTMLButtonElement;
    expect(fit).not.toBeNull();

    await act(async () => { fit.click(); });

    expect(transform()).toBe(resting());
    expect(document.querySelector('.boardzoom .fit')).toBeNull();
  });

  it('never zooms out past the whole board', async () => {
    await mount();

    wheel(100);
    wheel(100);

    expect(transform()).toContain('scale(1)');
  });

  it('still selects a cell while zoomed, which is what one finger is for', async () => {
    await mount();

    wheel(-100);
    selectCell(5);
    typeDigit('3');

    // a one-finger touch goes through the frame to the grid: panning with one would mean deciding
    // mid-gesture whether it was a tap, and getting that wrong puts a digit in a cell nobody chose
    expect(cellContents(5).value).toBe('3');
  });

  it('opens the next puzzle whole', async () => {
    await mount();
    wheel(-100);
    expect(transform()).not.toBe(resting());

    await back();
    await tap('Beginner');
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    expect(transform()).toBe(resting());
  });
});

describe('the player, leaving a puzzle', () => {
  // A game is kept on the server, against a player: there is nobody to keep one for otherwise.
  beforeEach(() => playingAs('player'));

  it('brings the board back when the puzzle is opened again', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    toggleMarksMode();
    selectCell(5);
    typeDigit('3');
    toggleMarksMode();

    await back();

    // the whole point: what was entered is still there, marks and all, rather than an empty grid
    await reopen('test puzzle');
    expect(cellContents(1)).toEqual({ value: '2', marks: [] });
    expect(cellContents(5)).toEqual({ value: null, marks: ['3'] });
  });

  it('offers the game in progress on the home screen and on the list behind it', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    await back();

    // Leaving lands back on the daily screen, because that is where the puzzle was opened from.
    // Home is one step further out, and that is where the tile is.
    window.location.hash = '';

    const tile = await screen.findByText('Progress & History', { selector: '.tile-name' });
    const button = tile.closest('button')!;
    expect(button.textContent).toMatch(/test puzzle/);

    await act(async () => { button.click(); });

    // and the list says how far in it is, so a row is worth reading before it is tapped
    const row = await screen.findByText('test puzzle');
    expect(row.closest('.card')?.textContent).toMatch(/2\/16 cells/);
  });

  it('discards a game in progress, and stops offering it', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    await back();

    window.location.hash = 'progress';
    await screen.findByText('test puzzle');

    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const discard = document.querySelector('.card button[aria-label^="Discard"]');
    await act(async () => { (discard as HTMLButtonElement).click(); });

    await waitFor(() => expect(screen.queryByText('test puzzle')).toBeNull());
    expect(games).toEqual({});

    // and the home screen agrees, rather than counting a game that is no longer there. The tile
    // itself stays pressable: half of what is behind it is the server's record of what has been
    // finished, which this browser having no saved board says nothing about.
    window.location.hash = '';
    const tile = await screen.findByText('Progress & History', { selector: '.tile-name' });
    const button = tile.closest('button')!;
    expect(button.disabled).toBe(false);
    await waitFor(() => expect(button.querySelector('.tile-status')).toBeNull());
    expect(button.querySelector('.tile-count')).toBeNull();
  });

  it('starts over on request, and forgets what was there', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');

    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const restart = [...document.querySelectorAll('.actions button')].find(
      (b) => b.textContent === 'Restart',
    );
    act(() => { (restart as HTMLButtonElement).click(); });

    expect(cellContents(1).value).toBeNull();

    // and leaving now leaves nothing behind: a puzzle nobody has entered anything into is not a
    // game in progress, so the tile that leads to them has nothing to lead to
    await back();
    window.location.hash = '';

    await waitFor(() => expect(games).toEqual({}));
    const tile = await screen.findByText('Progress & History', { selector: '.tile-name' });
    await waitFor(() => expect(tile.closest('button')!.querySelector('.tile-status')).toBeNull());

    // and opening it again by the route it came in by gives back an empty board
    await tap('Daily Challenge');
    await tap('Beginner');
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());
    expect(cellContents(1).value).toBeNull();
  });

  it('keeps a clock that stops while the puzzle is not in front', async () => {
    // jsdom does not give its window focus, which the clock reads as "you are looking at something
    // else" — exactly as a browser would when another window is on top
    vi.spyOn(document, 'hasFocus').mockReturnValue(true);
    await mount();

    const clock = () => document.querySelector('.clock');
    expect(clock()?.textContent).toMatch(/^\d+:\d\d$/);
    expect(clock()?.className).not.toContain('paused');

    vi.spyOn(document, 'hasFocus').mockReturnValue(false);
    act(() => { window.dispatchEvent(new Event('blur')); });

    expect(clock()?.className).toContain('paused');

    act(() => {
      vi.spyOn(document, 'hasFocus').mockReturnValue(true);
      window.dispatchEvent(new Event('focus'));
    });

    expect(clock()?.className).not.toContain('paused');
  });
});

/**
 * What the open puzzle is worth, on the line above the board.
 *
 * Three things can be true of a puzzle and they must not be run together: a measurement from the
 * catalogue this build runs, a measurement from an older one, and a difficulty the corpus merely
 * claimed. The picker already draws that distinction, and a puzzle does not become a different
 * puzzle by being opened.
 */
describe('the player, showing what a puzzle is worth', () => {
  /** The pill at the right-hand end of the status line. */
  function ratingPill() {
    return document.querySelector('.statusline .tag.rating');
  }

  it('shows a measurement and the scores it was measured at', async () => {
    opened = {
      ...PUZZLE,
      rating: {
        level: 'Expert', maxLevel: 'Expert', label: 'expert', solved: true,
        backtrackCount: 0, stepCount: 40, current: true,
        metrics: { maxScore: 90, totalScore: 3205, deductionCount: 30, effort: 106.8,
                   techniqueCount: 9, longestEliminationRun: 4, firstMoveScore: 4,
                   firstPlacementScore: 4 },
      },
    };

    await mount();

    // the total and the effort, in that order: what the whole solve cost and what an average move
    // of it cost, the second of which is the one that compares across shapes
    expect(ratingPill()?.textContent).toBe('expert3205106.8/move');
    // a door to the solution path, since the puzzle has an id to open it by
    expect(ratingPill()?.className).toBe('tag rating path-door');
    expect(ratingPill()?.getAttribute('title')).toContain('Total score 3205');
    expect(ratingPill()?.getAttribute('title')).toContain('Effort 106.8');
  });

  it('says only the word for a rating measured before the scores existed', async () => {
    opened = {
      ...PUZZLE,
      rating: {
        level: 'Advanced', maxLevel: 'Advanced', label: 'advanced', solved: true,
        backtrackCount: 0, stepCount: 30, current: true,
      },
    };

    await mount();

    expect(ratingPill()?.textContent).toBe('advanced');
  });

  it('shows a difficulty the source claimed as a claim, with no score against it', async () => {
    opened = { ...PUZZLE, sourceDifficulty: '11.90' };

    await mount();

    expect(ratingPill()?.textContent).toBe('11.90');
    expect(ratingPill()?.className).toContain('claimed');
    expect(ratingPill()?.getAttribute('title')).toContain('Claimed by the source');
  });

  it('brackets a measurement from an older catalogue rather than passing it off as current', async () => {
    opened = {
      ...PUZZLE,
      rating: {
        level: 'Advanced', maxLevel: 'Advanced', label: 'advanced', solved: true,
        backtrackCount: 0, stepCount: 30, current: false,
      },
    };

    await mount();

    expect(ratingPill()?.textContent).toBe('(advanced)');
    expect(ratingPill()?.className).toContain('stale');
  });

  it('says no difficulty for a puzzle nothing has measured or claimed, only where its path is', async () => {
    await mount();

    // the solver can still work the path out, so the door is there without a difficulty on it
    expect(ratingPill()?.textContent).toBe('Solution path');
    expect(document.querySelector('.statusline .score')).toBeNull();
  });

  it('still says it about a game carried on from the list, which is rebuilt here rather than fetched', async () => {
    playingAs('player');
    opened = {
      ...PUZZLE,
      rating: {
        level: 'Expert', maxLevel: 'Expert', label: 'expert', solved: true,
        backtrackCount: 0, stepCount: 40, current: true,
        metrics: { maxScore: 90, totalScore: 3205, deductionCount: 30, effort: 106.8,
                   techniqueCount: 9, longestEliminationRun: 4, firstMoveScore: 4,
                   firstPlacementScore: 4 },
      },
    };

    await mount();

    // enough to count as a game in progress, so that leaving writes a save
    selectCell(1);
    tapPad('2');
    await back();

    // A game in progress is put back together from the list rather than asked for again, so a
    // rating the list does not carry is a rating that disappears the moment you come back.
    await reopen('test puzzle');

    expect(ratingPill()?.textContent).toBe('expert3205106.8/move');
  });
});

describe('the player, saying what they can solve with', () => {
  /** Ticks a set of techniques the way the settings screen does. */
  function knows(...names: string[]) {
    localStorage.setItem('multisudoku:known-techniques', JSON.stringify(names));
  }

  /** Whether the board is flagging this puzzle as one the player can finish. */
  function marked() {
    return document.querySelector('.statusline .tag.reach') !== null;
  }

  /** Presses the tick-all/none control beside one level's heading. Every level has one. */
  function tapLevel(level: string) {
    const heading = [...document.querySelectorAll('.learn h2')]
      .find((h2) => h2.textContent?.startsWith(level));

    act(() => { heading?.querySelector('button')?.click(); });
  }

  it('marks a puzzle whose solve used nothing outside the list', async () => {
    knows('Naked Single', 'Hidden Single', 'X-Wing');
    opened = { ...PUZZLE, rating: ratedWith({ 'Naked Single': 12, 'Hidden Single': 4 }) };

    await mount();

    expect(marked()).toBe(true);

    // nothing was solved to find that out: the counts came with the puzzle
    expect(requested.some((url) => url.includes('/analysis'))).toBe(false);
  });

  it('does not mark one that needed something unticked', async () => {
    knows('Naked Single', 'Hidden Single');
    opened = { ...PUZZLE, rating: ratedWith({ 'Naked Single': 12, 'X-Wing': 1 }) };

    await mount();

    expect(marked()).toBe(false);
  });

  it('marks nothing at all until somebody has ticked something', async () => {
    // an empty list matches every puzzle vacuously, which would mark the lot on a browser whose
    // owner has said nothing
    opened = { ...PUZZLE, rating: ratedWith({ 'Naked Single': 12 }) };

    await mount();

    expect(marked()).toBe(false);
  });

  it('will not vouch for a measurement from an older catalogue', async () => {
    // its technique names came from a catalogue this build may have renamed or re-banded, and the
    // mark is a promise rather than a label
    knows('Naked Single');
    opened = { ...PUZZLE, rating: ratedWith({ 'Naked Single': 12 }, { current: false }) };

    await mount();

    expect(marked()).toBe(false);
  });

  it('will not vouch for a solve that never finished', async () => {
    // on one that stopped, the counts are what the solver managed before giving up — which is the
    // one thing they cannot be read as "enough"
    knows('Naked Single');
    opened = { ...PUZZLE, rating: ratedWith({ 'Naked Single': 12 }, { solved: false }) };

    await mount();

    expect(marked()).toBe(false);
  });

  it('says nothing about a puzzle nothing has measured', async () => {
    knows('Naked Single');
    opened = PUZZLE;

    await mount();

    expect(marked()).toBe(false);
  });

  it('is ticked on a screen of its own, and the board obeys it without a reload', async () => {
    opened = { ...PUZZLE, rating: ratedWith({ 'Naked Single': 12, 'Hidden Single': 4 }) };

    await home();
    window.location.hash = 'settings';
    await tap('Techniques you know');

    // the whole level in one press, which is most people's answer to the question — and only
    // that level, which is why the control lives in the heading rather than at the top
    await screen.findByText('Naked Single');
    tapLevel('Beginner');

    expect(JSON.parse(localStorage.getItem('multisudoku:known-techniques')!).sort()).toEqual([
      'Hidden Single',
      'Naked Single',
    ]);

    // and not the Advanced one, which was not asked about
    expect(JSON.parse(localStorage.getItem('multisudoku:known-techniques')!)).not.toContain('X-Wing');

    window.location.hash = '';
    await tap('Daily Challenge');
    await tap('Beginner');
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    expect(marked()).toBe(true);
  });

  it('unticks a level it has already ticked', async () => {
    knows('Naked Single', 'Hidden Single');

    await home();
    window.location.hash = 'settings/techniques';

    await screen.findByText('Naked Single');
    tapLevel('Beginner');

    expect(JSON.parse(localStorage.getItem('multisudoku:known-techniques')!)).toEqual([]);
  });
});

/**
 * The offer to do the bookkeeping.
 *
 * Writing out, for every empty cell, the symbols its row, column and block have not used is
 * mechanical, and the engine already does it. Offering it is not cheating — but it is not nothing
 * either, so it is offered only where there is nothing to overwrite, and it is recorded.
 */
describe('the player, filling the marks in', () => {
  const fillButton = () => document.querySelector('.statusline .fillmarks') as HTMLButtonElement | null;

  it('is offered on a grid with no marks on it', async () => {
    await mount();

    expect(fillButton()).not.toBeNull();
  });

  it('writes every cell the engine gave candidates for, in one press', async () => {
    await mount();

    await act(async () => { fillButton()!.click(); });

    await waitFor(() => expect(cellContents(1).marks).toEqual(['2', '3']));
    expect(cellContents(5).marks).toEqual(['3', '4']);

    // the clue keeps none: a cell with an answer has nothing left to speculate about
    expect(cellContents(0).marks).toEqual([]);
  });

  it('goes as soon as there is a mark to overwrite, and comes back when there is not', async () => {
    await mount();

    markCell(2, '4');
    expect(fillButton()).toBeNull();

    // rubbing it out leaves a grid with no marks again, which is the only thing the offer is about
    markCell(2, '4');
    expect(fillButton()).not.toBeNull();
  });

  it('takes itself away once it has been used, having left marks behind', async () => {
    await mount();

    await act(async () => { fillButton()!.click(); });

    await waitFor(() => expect(fillButton()).toBeNull());
  });

  it('is taken back by one press of Undo', async () => {
    await mount();

    await act(async () => { fillButton()!.click(); });
    await waitFor(() => expect(cellContents(1).marks).toEqual(['2', '3']));

    pressUndo();

    expect(cellContents(1).marks).toEqual([]);
    expect(cellContents(5).marks).toEqual([]);
  });

  it('files the solve as having had the marks filled in', async () => {
    playingAs('player');
    await mount();

    await act(async () => { fillButton()!.click(); });
    await waitFor(() => expect(cellContents(1).marks).toEqual(['2', '3']));

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.marksFilled).toBe(true);
  });

  it('files a solve that did not use it as one that did not', async () => {
    playingAs('player');
    await mount();

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.marksFilled).toBe(false);
  });

  it('remembers it was used across leaving the puzzle and coming back', async () => {
    playingAs('player');
    await mount();

    await act(async () => { fillButton()!.click(); });
    await waitFor(() => expect(cellContents(1).marks).toEqual(['2', '3']));

    // Undone, so the board that comes back carries no marks at all — which is exactly the case a
    // flag stored on the board rather than beside it would get wrong.
    pressUndo();
    await back();
    await reopen('test puzzle');

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.marksFilled).toBe(true);
  });

  it('says so on the line that reports the solve', async () => {
    playingAs('player');
    await mount();

    await act(async () => { fillButton()!.click(); });
    await waitFor(() => expect(cellContents(1).marks).toEqual(['2', '3']));

    await solveIt();

    await waitFor(() =>
      expect(document.querySelector('.statusline')?.textContent)
        .toContain('marks filled in'));
  });
});

describe('the player, finishing a puzzle', () => {
  /** Says who is playing before the app loads, the way a returning player already has. */
  it('files a finished board as history on the server and stops keeping it as a game', async () => {
    playingAs('player');

    // What the server says this player has done, which is what the history half is built from —
    // deliberately a puzzle this browser has never had open, because that is the case the old
    // localStorage list could not show at all.
    results = [{
      playerId: 'player',
      puzzleId: 'abc123',
      elapsedMs: 61_000,
      hintsUsed: 0,
      firstSolvedAt: '2026-09-13T10:00:00+00:00',
      lastSolvedAt: '2026-09-13T10:00:00+00:00',
      solves: 1,
      puzzleLabel: TODAY,
      geometryId: 'test-4x4',
    }];

    await mount();
    await solveIt();
    await back();

    // Imported here rather than at the top of the file: these reach the api client, which binds
    // globalThis.fetch as it loads, and the stub has to be in place first. Same reason as `App`.
    const { formatDateLabel } = await import('./challenges');

    window.location.hash = 'progress';

    // Scoped to a row, because the day strip on the screen behind this one writes the same date and
    // would answer first, before the route change has even been rendered.
    const rows = await screen.findAllByText(formatDateLabel(TODAY), { selector: '.card-name' });
    expect(rows.length).toBeGreaterThan(0);

    // The finished board is under History, not among the games to carry on with — and it is the
    // server's row that put it there, carrying the time that row holds rather than this board's.
    const row = rows[0]!.closest('.card')!;
    expect(row.textContent).toContain('1:01');

    const headings = [...document.querySelectorAll('.section-head')].map((h) => h.textContent);
    expect(headings).toEqual(['In progress', 'History']);
    expect(document.body.textContent).toContain('Nothing on the go');

    // and nothing about it is kept as a game: a solved board is not a game in progress, and the
    // server threw it away with the same write that filed the solve
    expect(games).toEqual({});
    expect(localStorage.getItem('multisudoku:progress')).toBeNull();
  });

  it('records the solve against whoever is playing', async () => {
    playingAs('player');
    await mount();

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.puzzleId).toBe('abc123');
    expect(recorded[0]!.hintsUsed).toBe(0);

    // and says so, rather than leaving a finished board looking the same as an unfinished one
    await waitFor(() =>
      expect(document.body.textContent).toContain('recorded for Player'),
    );
  });

  it('keeps score for nobody when nobody has said who they are', async () => {
    await mount();

    await solveIt();

    // the solve is still a solve — it just goes unwritten, which is what "do not keep score" means
    expect(recorded).toHaveLength(0);
    await waitFor(() => expect(document.body.textContent).toContain('Solved'));
  });

  it('counts one hint however many times the same one is asked for', async () => {
    playingAs('player');
    await mount();

    // the board has not moved between them, so the solver says the same thing three times
    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('Naked Single'));
    pressHint();
    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('Naked Single'));

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    // being told the same thing twice is being told it once
    expect(recorded[0]!.hintsUsed).toBe(1);
  });

  it('counts two hints when they say different things', async () => {
    playingAs('player');
    await mount();

    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('Naked Single'));

    hint = deduction({
      index: 0,
      strategy: 'Hidden Single',
      level: 'Beginner',
      priority: 14,
      type: 'Cell',
      changes: [{ cellId: 9, cellName: '3-2', symbols: ['1'] }],
    });

    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('Hidden Single'));

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.hintsUsed).toBe(2);
  });

  it('asks for a hint with the marks on the board and the clues to check them against', async () => {
    await mount();

    markCell(5, '2');
    markCell(5, '4');
    pressHint();
    await waitFor(() => expect(hintRequests).toHaveLength(1));

    // without the marks the server re-derives every candidate, and offers eliminations the player
    // made long ago
    const sent = hintRequests[0] as { values: string; clues: string; marks: string[] };
    expect(sent.clues).toBe(PUZZLE.values);
    expect(sent.values).toBe(PUZZLE.values);
    expect(sent.marks).toHaveLength(16);
    expect([...sent.marks[5]!].sort().join('')).toBe('24');
    expect(sent.marks.filter((m, id) => id !== 5 && m !== '')).toEqual([]);
  });

  it('says when a mark has lost the answer, and counts being told as help', async () => {
    playingAs('player');
    await mount();

    hint = { step: null, wrongValues: [], missingCandidates: [6] };
    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('marks have lost its answer'));

    // the cell and nothing about which symbol, which would be the answer
    expect(document.querySelector('.statusline')?.className).toContain('error');
    expect(document.body.textContent).not.toContain('why?');

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.hintsUsed).toBe(1);
  });

  it('says when a value is wrong', async () => {
    await mount();

    hint = { step: null, wrongValues: [3, 7], missingCandidates: [] };
    pressHint();

    await waitFor(() => expect(document.body.textContent).toContain('2 highlighted values are wrong.'));
  });

  it('does not file the same finished board twice', async () => {
    playingAs('player');
    await mount();

    await solveIt();
    await waitFor(() => expect(recorded).toHaveLength(1));

    // the effect watches the board, and a board that is correct stays correct — without a guard it
    // would file a solve on every render
    await new Promise((resolve) => setTimeout(resolve, 100));
    expect(recorded).toHaveLength(1);
  });

  it('remembers the help across leaving the puzzle and coming back', async () => {
    playingAs('player');
    await mount();

    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('Naked Single'));

    await back();
    await reopen('test puzzle');

    // the same hint again, which it is: the set came back with the saved game, so this is not new
    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('Naked Single'));

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.hintsUsed).toBe(1);
  });

  it('starts the help count again when the puzzle is restarted', async () => {
    playingAs('player');
    await mount();

    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('Naked Single'));

    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const restart = [...document.querySelectorAll('.actions button')].find(
      (b) => b.textContent === 'Restart',
    );
    await act(async () => { (restart as HTMLButtonElement).click(); });

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    // the help an abandoned attempt needed is not help this one had
    expect(recorded[0]!.hintsUsed).toBe(0);
  });

  /**
   * Whether the clock moved while an hour passed, by the wall clock it reads.
   *
   * An hour, so that a running clock cannot be mistaken for a stopped one; and long enough in real
   * time for its half-second tick to have come round. Date.now is put back afterwards — the spy
   * would otherwise outlive the test.
   */
  async function clockMovesOverAnHour(): Promise<boolean> {
    const reading = document.querySelector('.clock')?.textContent;
    const now = Date.now();
    const later = vi.spyOn(Date, 'now').mockReturnValue(now + 3_600_000);

    try {
      await act(() => new Promise((resolve) => setTimeout(resolve, 600)));
      return document.querySelector('.clock')?.textContent !== reading;
    } finally {
      later.mockRestore();
    }
  }

  it('stops the clock the moment the last cell goes in', async () => {
    // jsdom's window does not have focus, which the clock reads as somebody looking elsewhere
    const focus = vi.spyOn(document, 'hasFocus').mockReturnValue(true);

    try {
      await mount();
      await solveIt();
      await waitFor(() => expect(document.body.textContent).toContain('Solved'));

      expect(await clockMovesOverAnHour()).toBe(false);

      // and it reads as the result it is, not as a pause
      expect(document.querySelector('.clock')?.className).not.toContain('paused');
    } finally {
      focus.mockRestore();
    }
  });

  it('starts the clock again when the full board turns out to be wrong', async () => {
    const focus = vi.spyOn(document, 'hasFocus').mockReturnValue(true);

    try {
      await mount();

      // every cell right but the last, which is what a board that only looks finished is like
      for (let cell = 1; cell < SOLUTION.length; cell++) {
        selectCell(cell);
        typeDigit(cell === SOLUTION.length - 1 ? '2' : SOLUTION[cell]!);
      }
      await waitFor(() =>
        expect(document.querySelector('.statusline')?.textContent).toContain('1 cell is wrong'));

      // putting it right is still part of the solve
      expect(await clockMovesOverAnHour()).toBe(true);
    } finally {
      focus.mockRestore();
    }
  });
});

describe('the player, looking back at what they have finished', () => {
  /**
   * What the server says this player has done. Every row here is a solve of a puzzle this browser
   * has never had open, which is the case the history half exists for.
   */
  function solved(rows: Record<string, unknown>[]) {
    localStorage.setItem('multisudoku:player', 'player');

    results = rows.map((row, index) => ({
      playerId: 'player',
      elapsedMs: 61_000 + index,
      hintsUsed: 0,
      firstSolvedAt: '2026-09-13T10:00:00+00:00',
      lastSolvedAt: `2026-09-13T1${index}:00:00+00:00`,
      solves: 1,
      geometryId: 'standard-4x4',
      inStore: true,
      ...row,
    }));
  }

  /** The history screen, once the server's answer is on it. */
  async function history() {
    await home();
    window.location.hash = 'progress';

    await screen.findByText('History', { selector: '.section-head' });

    // The heading is drawn before the results come back, so finding it says the screen is up and
    // not that the answer is on it: reading the rows straight after it raced the fetch. Loading
    // starts out true and goes false in the same render that draws the rows.
    await waitFor(() => expect(screen.queryByText('Loading…')).toBeNull());
  }

  /** The rows under History, as what each says and what it would open. */
  function rows() {
    return [...document.querySelectorAll('.cards .card')].map((card) => ({
      name: card.querySelector('.card-name')?.textContent ?? '',
      blurb: card.querySelector('.card-blurb')?.textContent ?? '',
      tag: card.querySelector('.tag')?.textContent ?? null,
      openable: card.querySelector('button.card-open') !== null,
    }));
  }

  /** Every puzzle the app has asked the server for by id, in order. */
  function fetchedPuzzles() {
    return vi.mocked(fetch).mock.calls
      .map(([input]) => String(input))
      .filter((url) => /\/puzzles\/[0-9a-z]+$/.test(url))
      .map((url) => url.slice(url.lastIndexOf('/') + 1));
  }

  it('tells two solves of the same day apart, and opens the one that was pressed', async () => {
    // A day of the daily challenge is four puzzles under one date, and re-banding the catalogue can
    // file two of them at the same difficulty. Rows that read the same but open different puzzles
    // are indistinguishable from a list that opens something at random.
    solved([
      { puzzleId: 'aaaa1111bbbb2222', puzzleLabel: '2026-09-13' },
      { puzzleId: 'cccc3333dddd4444', puzzleLabel: '2026-09-13' },
    ]);

    await history();

    const names = rows().map((row) => row.name);
    expect(new Set(names).size).toBe(2);
    expect(names.every((name) => name.includes('Sep'))).toBe(true);

    await tap(names[0]!);
    await waitFor(() => expect(fetchedPuzzles()).toHaveLength(1));

    // whichever row was pressed, and the same one every time it is pressed
    expect(fetchedPuzzles()[0]).toBe(
      names[0]!.includes('aaaa1111') ? 'aaaa1111bbbb2222' : 'cccc3333dddd4444',
    );
  });

  it('leaves the names alone when the difficulty already tells a day apart', async () => {
    solved([
      {
        puzzleId: 'aaaa1111bbbb2222',
        puzzleLabel: '2026-09-13',
        rating: {
          level: 'Beginner', maxLevel: 'Beginner', label: 'beginner', solved: true,
          backtrackCount: 0, stepCount: 20, current: true,
        },
      },
      {
        puzzleId: 'cccc3333dddd4444',
        puzzleLabel: '2026-09-13',
        rating: {
          level: 'Expert', maxLevel: 'Expert', label: 'expert', solved: true,
          backtrackCount: 0, stepCount: 20, current: true,
        },
      },
    ]);

    await history();

    // the same date twice, and nothing added to either: the two rows already read as two things
    expect(rows().map((row) => row.name)).toEqual(rows().map((row) => row.name.split(' · ')[0]));
    // newest solve first, which is what the list is ordered by
    expect(rows().map((row) => row.tag)).toEqual(['Expert', 'Beginner']);
  });

  it('keeps listing a solve whose puzzle has left the library', async () => {
    solved([
      { puzzleId: 'aaaa1111bbbb2222', puzzleLabel: '2026-09-13' },
      {
        puzzleId: 'gone0000gone0000',
        inStore: false,
        geometryId: 'standard-4x4',
        values: '1000000000000000',
      },
    ]);

    await history();

    // The solve is a fact about an evening and the corpus does not get to unmake it.
    const orphan = rows().find((row) => row.name === 'gone0000gone0000');

    expect(orphan).toBeDefined();
    expect(orphan!.blurb).toContain('no longer in the library');
  });

  it('opens a finished row as it came out, and does not count that as playing it', async () => {
    solved([{ puzzleId: 'abc123', puzzleLabel: '2026-09-13' }]);

    await history();
    await tap(rows()[0]!.name);

    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    // the answer, filled in: a history row is an evening that already happened, and what anybody
    // wants from one is to see how it came out
    await waitFor(() => expect(cellContents(5).value).toBe(SOLUTION[5]));
    expect(cellContents(15).value).toBe(SOLUTION[15]);

    // and nothing to play with, because there is nothing left to do to it
    expect(document.querySelector('.pad')).toBeNull();
    expect(document.body.textContent).toContain('Play again');
    expect(document.body.textContent).toContain('Solved in 1:01 with no hints');

    // Looking is not solving. Without the guards this board is full and correct, so it would file a
    // solve — a second one every time somebody opened their own history.
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(recorded).toHaveLength(0);
  });

  it('plays the same puzzle from empty when asked to', async () => {
    solved([{ puzzleId: 'abc123', puzzleLabel: '2026-09-13' }]);

    await history();
    await tap(rows()[0]!.name);
    await waitFor(() => expect(cellContents(5).value).toBe(SOLUTION[5]));

    await tap('Play again');

    // back to a board: the clue and nothing else, and the pad to enter with
    expect(cellContents(0).value).toBe('1');
    expect(cellContents(5).value).toBeNull();
    expect(document.querySelector('.pad')).not.toBeNull();
  });

  it('leaving a finished row behind does not file it as a game in progress', async () => {
    solved([{ puzzleId: 'abc123', puzzleLabel: '2026-09-13' }]);

    await history();
    await tap(rows()[0]!.name);
    await waitFor(() => expect(cellContents(5).value).toBe(SOLUTION[5]));
    await back();
    await new Promise((resolve) => setTimeout(resolve, 50));

    // the clock was showing what that solve took, so a save written here would be an hour of
    // somebody else's evening filed as a game nobody is playing
    expect(calls.some((call) => call.url.includes('/games/') && call.method === 'PUT')).toBe(false);
    expect(games).toEqual({});
  });

  it('opens a deleted puzzle from the copy kept when it was solved', async () => {
    solved([{
      puzzleId: 'gone0000gone0000',
      puzzleLabel: '2026-09-13',
      inStore: false,
      geometryId: 'standard-4x4',
      values: '1000000000000000',
    }]);

    await history();

    const row = rows()[0]!;
    expect(row.openable).toBe(true);
    expect(row.blurb).toContain('no longer in the library');

    await tap(row.name);
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    // laid out here from the clues rather than fetched: there is nothing on the server to fetch
    expect(fetchedPuzzles()).toHaveLength(0);
  });

  it('says so when a solve is older than the copies and its puzzle has gone', async () => {
    solved([{ puzzleId: 'gone0000gone0000', inStore: false }]);

    await history();

    const row = rows()[0]!;
    expect(row.openable).toBe(false);
    expect(row.blurb).toContain('no copy of this one was kept');
  });

  it('shows a difficulty measured by an older catalogue rather than none', async () => {
    solved([{
      puzzleId: 'aaaa1111bbbb2222',
      puzzleLabel: '2026-09-13',
      rating: {
        level: 'Expert', maxLevel: 'Expert', label: 'expert', solved: true,
        backtrackCount: 0, stepCount: 20, current: false,
      },
    }]);

    await history();

    // in brackets, the way the library shows one: a history whose difficulties all vanish the day a
    // technique moves band is a list of rows with nothing to tell them apart
    expect(rows()[0]!.tag).toBe('(Expert)');
  });
});

describe('the player, signing in', () => {
  /** Renders the app against a host that wants an address and a code. */
  async function mountSignedOut() {
    signInMode = 'code';

    const { App } = await import('./App');

    render(<App />);

    await screen.findByText('Sign in');
  }

  /** Types into a field the way a person does, so React sees the change it would see. */
  function type(label: string, value: string) {
    const field = screen.getByLabelText(label);
    fireEvent.change(field, { target: { value } });
  }

  async function submit() {
    const button = document.querySelector('.signin-form button[type="submit"]');
    await act(async () => { (button as HTMLButtonElement).click(); });
  }

  /** Asks for a code and offers these digits back. */
  async function signIn(code: string) {
    type('Email address', 'player@example.com');
    await submit();

    await screen.findByText('Check your mail');

    type('Code', code);
    await submit();
  }

  it('shows no puzzles at all until somebody has signed in', async () => {
    await mountSignedOut();

    // the collections are behind the session, and so is everything they lead to
    expect(screen.queryByText('Daily Challenge')).toBeNull();
    expect(document.querySelector('.board svg')).toBeNull();
  });

  it('sends a code, takes the digits, and opens the app', async () => {
    await mountSignedOut();
    await signIn(CODE);

    // the home screen, which is only reachable once there is a session
    await screen.findByText('Daily Challenge');
    expect(codesRequested).toEqual(['player@example.com']);
  });

  /**
   * The screen cannot say whether the address plays here, because the endpoint behind it will not
   * say either — anything else would be a way to learn who plays here by typing addresses at it.
   * So the wording stays conditional, and this is the test that stops somebody tidying it into
   * something more reassuring and less true.
   */
  it('does not claim the address is one that plays here', async () => {
    await mountSignedOut();

    type('Email address', 'a-stranger@example.com');
    await submit();

    const told = (await screen.findByText(/plays here/)).textContent ?? '';

    expect(told).toContain('If');
    expect(told).not.toContain('We have sent');
  });

  it('refuses a wrong code and lets it be typed again', async () => {
    await mountSignedOut();
    await signIn('000000');

    await screen.findByText(/not right/);

    // still on the code screen, and the field is empty and ready
    expect((screen.getByLabelText('Code') as HTMLInputElement).value).toBe('');
    expect(screen.queryByText('Daily Challenge')).toBeNull();

    type('Code', CODE);
    await submit();

    await screen.findByText('Daily Challenge');
  });

  it('signs out, and asks again', async () => {
    await mountSignedOut();
    await signIn(CODE);
    await screen.findByText('Daily Challenge');

    // Who is playing is behind the menu now, and on a signed-in host it is a fact rather than a
    // control: there is exactly one person it could be, so the only thing offered is the way out.
    window.location.hash = 'account';
    await screen.findByText('Player');
    expect(document.querySelector('.cards')).toBeNull();

    await act(async () => { screen.getByText('Sign out').click(); });

    await screen.findByText('Sign in');
  });

  it('still offers a list of names on a household machine', async () => {
    const { App } = await import('./App');

    render(<App />);

    // signInMode is 'choose' here, which is what run_player_local.ps1 starts the host in
    await screen.findByText('Daily Challenge');

    window.location.hash = 'account';

    // a name off a list, the way a television does it, with "nobody" a real answer rather than an
    // absence: it means play without keeping score
    await screen.findByText('Play as');

    // the roster is fetched, and the heading does not wait for it
    const offered = () =>
      [...document.querySelectorAll('.cards .card-name')].map((n) => n.textContent);
    await waitFor(() => expect(offered()).toEqual(['Player', 'Nobody']));
  });
});

/**
 * Which backend answered.
 *
 * Worth a test at this level rather than a unit one over `describeBackend`, because the thing that
 * can actually break is the wiring: the page is always same-origin whatever it is proxied to, so
 * the only way the badge can be wrong is if the health answer stops reaching it.
 */
describe('the player, saying where it is connected', () => {
  it('says nothing at all when the deployment answered', async () => {
    await home();

    expect(document.querySelector('.hosttag')).toBeNull();
  });

  it('badges a host somebody started by hand, and keeps doing so on the board', async () => {
    environment = 'Development';

    await mount();

    // the board screen has a header of its own, so this is a second place that has to carry it
    expect(document.querySelector('.game .hosttag')?.textContent).toBe('local');

    await back();
    window.location.hash = '';

    const tag = await screen.findByText('local');
    expect(tag.getAttribute('title')).toContain('Not the Pi');
  });

  it('says nothing when the host is too old to have been asked', async () => {
    // A backend built before this was reported answers without the field. Crying wolf against the
    // real Pi because it is running last week's code would teach everyone to ignore the badge.
    environment = undefined;

    await home();

    expect(document.querySelector('.hosttag')).toBeNull();
  });
});

describe('the player, keeping a restore point', () => {
  /** One of the three buttons in the pad's last row, by its label. */
  function padButton(label: string): HTMLButtonElement {
    const button = [...document.querySelectorAll('.pad .padrow button')].find(
      (b) => b.textContent === label,
    );
    if (!button) throw new Error(`no ${label} button`);

    return button as HTMLButtonElement;
  }

  /** Presses one, and lets the request it makes come back. */
  async function press(label: string) {
    await act(async () => { padButton(label).click(); });
  }

  /**
   * A value in cell 1 and a mark in cell 5, put aside — and then a board that has moved on from
   * it: another value in cell 2, and a value over the mark in cell 5.
   */
  async function saveThenCarryOn() {
    selectCell(1);
    typeDigit('2');
    markCell(5, '3');

    await press('Save point');

    selectCell(2);
    typeDigit('3');
    selectCell(5);
    typeDigit('4');
  }

  it('is not offered when nobody is playing, since there is nobody for it to belong to', async () => {
    await mount();

    expect(padButton('Save point').disabled).toBe(true);
    expect(padButton('Restore').disabled).toBe(true);
    expect(requested.some((url) => url.includes('/restore-points/'))).toBe(false);
  });

  it('keeps every value and every mark, and says so', async () => {
    playingAs('player');
    await mount();

    // nothing has been saved yet, and the host has said so
    await waitFor(() => expect(padButton('Restore').disabled).toBe(true));

    selectCell(1);
    typeDigit('2');
    markCell(5, '3');
    await press('Save point');

    expect(savedBoards).toHaveLength(1);
    expect(savedBoards[0]!.values).toBe('1200000000000000');
    expect(savedBoards[0]!.marks).toHaveLength(16);
    expect(savedBoards[0]!.marks[5]).toBe('3');

    expect(padButton('Restore').disabled).toBe(false);
    expect(document.querySelector('.statusline')?.textContent).toContain('Restore point saved');
  });

  it('goes back to the saved board once the player says yes', async () => {
    playingAs('player');
    await mount();
    await saveThenCarryOn();

    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    await press('Restore');

    expect(confirm).toHaveBeenCalledTimes(1);
    expect(cellContents(1).value).toBe('2');
    expect(cellContents(2).value).toBeNull();
    expect(cellContents(5)).toEqual({ value: null, marks: ['3'] });
  });

  it('is undone by Undo, like any other move', async () => {
    playingAs('player');
    await mount();
    await saveThenCarryOn();

    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await press('Restore');
    pressUndo();

    // the board that was replaced, exactly: what was entered after saving is all back
    expect(cellContents(1).value).toBe('2');
    expect(cellContents(2).value).toBe('3');
    expect(cellContents(5)).toEqual({ value: '4', marks: [] });
  });

  it('leaves the board alone when the player says no', async () => {
    playingAs('player');
    await mount();
    await saveThenCarryOn();

    vi.spyOn(window, 'confirm').mockReturnValue(false);
    await press('Restore');

    expect(cellContents(2).value).toBe('3');
    expect(cellContents(5).value).toBe('4');
  });

  it('finds one saved on another device', async () => {
    restorePoint = {
      puzzleId: 'abc123',
      values: '1000000000000002',
      marks: ['', '34', ...Array.from({ length: 14 }, () => '')],
      savedAt: '2026-09-13T10:00:00+00:00',
    };

    playingAs('player');
    await mount();
    await waitFor(() => expect(padButton('Restore').disabled).toBe(false));

    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await press('Restore');

    expect(cellContents(15).value).toBe('2');
    expect(cellContents(1).marks).toEqual(['3', '4']);
  });
});

describe('the player, being checked', () => {
  beforeEach(() => playingAs('player'));

  it('counts each board once, however often it is checked', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    await pressAction('Check');
    await pressAction('Check');

    // a different board is a different question
    selectCell(2);
    typeDigit('3');
    await pressAction('Check');

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.checks).toBe(2);
  });

  it('does not count the check the app makes on its own when the last cell goes in', async () => {
    await mount();

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.checks).toBe(0);
  });

  it('does not count a check of a board with nothing entered, which tells nobody anything', async () => {
    await mount();

    await pressAction('Check');
    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.checks).toBe(0);
  });

  it('remembers the checks across leaving the puzzle and coming back', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    await pressAction('Check');
    await back();

    await reopen('test puzzle');

    // the same board again: it came back with the game, so this is not a new question
    await pressAction('Check');
    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.checks).toBe(1);
  });

  it('says so on the line that reports the solve', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    await pressAction('Check');
    await solveIt();

    await waitFor(() =>
      expect(document.querySelector('.statusline')?.textContent).toContain('1 check'));
  });

  it('asks the server for the answer once, as the puzzle opens, however often it is checked', async () => {
    const solves = () => requested.filter((url) => url.includes('/puzzles/solve')).length;
    await mount();

    // before anybody has pressed anything: the first check, and the finish, would otherwise wait
    // for it to cross the network
    await waitFor(() => expect(solves()).toBe(1));

    selectCell(1);
    typeDigit('2');
    await pressAction('Check');
    selectCell(2);
    typeDigit('3');
    await pressAction('Check');
    await solveIt();
    await waitFor(() => expect(recorded).toHaveLength(1));

    expect(solves()).toBe(1);
  });

  it('asks again once the answer could not be had, rather than failing for good', async () => {
    solverDown = true;
    await mount();

    selectCell(1);
    typeDigit('2');
    await pressAction('Check');
    await waitFor(() => expect(document.querySelector('.statusline.error')).not.toBeNull());

    solverDown = false;
    await pressAction('Check');

    await waitFor(() =>
      expect(document.querySelector('.statusline')?.textContent).toContain('Everything so far is correct'));
  });
});

/**
 * What the player hears. The sounds are listened to rather than made — jsdom has no speaker, and the
 * question is *which* sound each thing makes, since the pairs are the point: a value going in and
 * coming out, a mark going in and coming out, a check that passes and one that does not.
 */
describe('the player, seeing what finishing is worth', () => {
  /**
   * An expert puzzle on the 4x4: 24 a grid on a 9x9, four ninths of that on a grid of four symbols,
   * so three stars are 32 points, two are 21 and one is 11 — far enough apart that a star lost
   * cannot hide in the rounding.
   */
  beforeEach(() => {
    playingAs('player');
    opened = { ...PUZZLE, rating: ratedWith({ 'Naked Single': 20 }, { level: 'Expert' }) };
  });

  /** The pill beside the difficulty: how many stars it shows, its number and what it says on hover. */
  function stake() {
    const pill = document.querySelector('.statusline .stake');

    return pill && {
      stars: pill.querySelectorAll('.star:not(.off)').length,
      points: Number.parseInt(pill.textContent?.replace(/[^\d]/g, '') ?? '', 10),
      settled: pill.classList.contains('settled'),
      title: pill.getAttribute('title') ?? '',
    };
  }

  it('offers all three stars, and the points they come to, before any help', async () => {
    await mount();

    await waitFor(() => expect(stake()).not.toBeNull());
    expect(stake()).toMatchObject({ stars: 3, points: 32, settled: false });
    expect(stake()!.title).toContain('Finish now for 32 points');
  });

  it('takes a star off for checking, and only one however many boards are checked', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    await pressAction('Check');
    await waitFor(() => expect(stake()).toMatchObject({ stars: 2, points: 21 }));

    selectCell(2);
    typeDigit('3');
    await pressAction('Check');

    expect(stake()).toMatchObject({ stars: 2, points: 21 });
    expect(stake()!.title).toContain('lost to checking');
  });

  it('takes another off for a hint, and files the solve at what it said', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    await pressAction('Check');
    pressHint();

    await waitFor(() => expect(stake()).toMatchObject({ stars: 1, points: 11, settled: false }));

    await solveIt();
    await waitFor(() => expect(recorded).toHaveLength(1));

    // the record is what it was worth all along, now said as what is on record
    await waitFor(() => expect(stake()).toMatchObject({ stars: 1, points: 11, settled: true }));
    expect(stake()!.title).toContain('11 points on record');
  });

  it('costs nothing for filling the marks in', async () => {
    await mount();

    await tap('Fill marks');
    await waitFor(() => expect(document.querySelector('.statusline .fillmarks')).toBeNull());

    expect(stake()).toMatchObject({ stars: 3, points: 32 });
  });

  it('is not shown when nobody is playing, since nothing would be recorded', async () => {
    localStorage.removeItem('multisudoku:player');
    await mount();

    // the difficulty beside which it would sit is there; the pill is not
    await waitFor(() => expect(document.querySelector('.statusline .tag.rating')).not.toBeNull());
    expect(stake()).toBeNull();
  });

  it('shows what a solve looked back on earned, and keeps saying so when it is played again', async () => {
    results = [{
      playerId: 'player',
      puzzleId: 'abc123',
      puzzleLabel: '2026-09-13',
      elapsedMs: 61_000,
      hintsUsed: 2,
      firstSolvedAt: '2026-09-13T10:00:00+00:00',
      lastSolvedAt: '2026-09-13T10:00:00+00:00',
      solves: 1,
      geometryId: 'standard-4x4',
      inStore: true,
    }];

    await home();
    window.location.hash = 'progress';
    await waitFor(() => expect(document.querySelector('.cards .card .card-name')).not.toBeNull());
    await tap(document.querySelector('.cards .card .card-name')!.textContent!);
    await waitFor(() => expect(cellContents(5).value).toBe(SOLUTION[5]));

    expect(stake()).toMatchObject({ stars: 2, points: 21, settled: true });

    // Another go cannot move the record, which keeps the first solve — so a board played again is
    // not offering the three stars a first go would.
    await tap('Play again');
    await waitFor(() => expect(document.querySelector('.pad')).not.toBeNull());

    expect(stake()).toMatchObject({ stars: 2, points: 21, settled: true });
  });
});

describe('the player, making sounds', () => {
  /**
   * Listens to the app instead of a speaker, from here on. Imported after the app has been, so it is
   * the module the app plays through rather than a fresh copy of it.
   */
  async function listen(): Promise<string[]> {
    const { setSoundOutput } = await import('./sound');
    const heard: string[] = [];
    setSoundOutput((sound) => heard.push(sound));

    return heard;
  }

  /**
   * A tap on one of the pad's buttons as a browser delivers it: the pointer going down and up, and
   * then the click that follows — which is the one that would tick on top if the key let it.
   */
  function pressPad(label: string) {
    const key = [...document.querySelectorAll('.pad button')].find((b) => b.textContent === label);
    act(() => {
      key?.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
      key?.dispatchEvent(new PointerEvent('pointerup', { bubbles: true }));
      key?.dispatchEvent(new MouseEvent('click', { bubbles: true, detail: 1 }));
    });
  }

  it('sounds a pad key as it goes down', async () => {
    await mount();
    const heard = await listen();
    const key = [...document.querySelectorAll('.pad button')].find((b) => b.textContent === '2')!;

    selectCell(1);
    act(() => { key.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, button: 0 })); });

    expect(heard).toEqual(['place']);
  });

  it('sounds a value going in and coming out differently, and nothing clicks on top', async () => {
    await mount();
    const heard = await listen();

    selectCell(1);
    pressPad('2');
    typeDigit('3');
    pressPad('Erase');

    expect(heard).toEqual(['place', 'place', 'erase']);
  });

  it('sounds a mark going in and coming out differently, however it is written', async () => {
    await mount();
    const heard = await listen();

    toggleMarksMode();
    selectCell(1);
    pressPad('3');
    pressPad('3');
    typeDigit('4');
    toggleMarksMode();

    // Erase on a cell with only marks in it rubs out marks, and sounds like it
    pressPad('Erase');

    expect(heard).toEqual(['switchOn', 'markOn', 'markOff', 'markOn', 'switchOff', 'markOff']);
  });

  it('makes no sound for a move that changes nothing', async () => {
    await mount();
    const heard = await listen();

    // a clue cannot be written over, and an empty cell has nothing to rub out
    selectCell(0);
    typeDigit('2');
    selectCell(1);
    pressPad('Erase');

    expect(heard).toEqual([]);
  });

  it('clicks every other button, and a switch sounds like one', async () => {
    await mount();
    const heard = await listen();

    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('Naked Single'));

    const press = (label: string) =>
      act(() => (document.querySelector(`button[aria-label="${label}"]`) as HTMLButtonElement).click());
    press('Lock the keys');
    press('Unlock the keys');

    expect(heard).toEqual(['click', 'switchOn', 'switchOff']);
  });

  it('says how a check went, instead of clicking', async () => {
    await mount();
    const heard = await listen();

    selectCell(1);
    typeDigit(SOLUTION[1]!);
    await pressAction('Check');
    await waitFor(() => expect(heard).toContain('success'));

    selectCell(2);
    typeDigit('4');
    await pressAction('Check');
    await waitFor(() => expect(heard).toContain('fail'));

    expect(heard).toEqual(['place', 'success', 'place', 'fail']);
  });

  it('says so when the board fills up wrong, without being asked', async () => {
    await mount();
    const heard = await listen();

    for (let cell = 1; cell < SOLUTION.length; cell++) {
      selectCell(cell);
      typeDigit(cell === SOLUTION.length - 1 ? '2' : SOLUTION[cell]!);
    }

    await waitFor(() => expect(heard.at(-1)).toBe('fail'));
  });

  it('goes quiet when Settings says so, and is heard being turned back on', async () => {
    await home();
    const heard = await listen();

    window.location.hash = 'settings';
    await tap('Sound effects');
    expect(localStorage.getItem('multisudoku:sound-effects')).toBe('off');

    // a switch that would otherwise have sounded like one
    await tap('Auto clear marks');
    expect(heard).toEqual([]);

    await tap('Sound effects');
    expect(localStorage.getItem('multisudoku:sound-effects')).toBe('on');
    expect(heard).toEqual(['switchOn']);
  });

  it('starts quiet for somebody who turned it off last time', async () => {
    localStorage.setItem('multisudoku:sound-effects', 'off');
    await mount();
    const heard = await listen();

    selectCell(1);
    pressPad('2');
    pressHint();

    expect(heard).toEqual([]);
  });
});

/**
 * What the board lights up. Read off the elements the renderer draws for each flash rather than off
 * the screen — jsdom runs no animations — so these say *which* cells are told *what*, and leave how
 * it looks to the stylesheet.
 */
describe('the player, lighting up the board', () => {
  /** The cells carrying a flash of this kind, by id. */
  function lit(kind: 'place' | 'house'): number[] {
    const cells = [...document.querySelectorAll('.board svg > g')];

    return [...document.querySelectorAll(`.board svg .flash-${kind}`)]
      .map((flash) => cells.indexOf(flash.parentElement!))
      .sort((a, b) => a - b);
  }

  /** How long after a flash starts this cell lights up, in milliseconds. */
  function delayOf(kind: 'place' | 'house', cellId: number): number | null {
    const group = document.querySelectorAll('.board svg > g')[cellId];
    const flash = group?.querySelector<SVGElement>(`.flash-${kind}`);

    return flash ? parseFloat(flash.style.animationDelay) : null;
  }

  /** Whether the whole board is showing this verdict. */
  function showing(verdict: 'right' | 'wrong'): boolean {
    return document.querySelector(`.board svg > g.flash-${verdict}`) !== null;
  }

  it('flashes the cell a value goes into', async () => {
    await mount();

    selectCell(5);
    typeDigit('4');

    expect(lit('place')).toEqual([5]);
  });

  it('lights a cell under its glyph, but rings it over its colour in colour mode', async () => {
    await mount();

    // A glyph leaves most of the cell showing, so the tile goes underneath and the value just
    // entered stays crisp. A clue's colour patch covers nearly all of its cell, so there the flash
    // is a ring on top — which frames the colour without changing it.
    selectCell(5);
    typeDigit('4');
    const glyphCell = [...document.querySelectorAll('.board svg > g')[5]!.children];
    const underGlyph = glyphCell.findIndex((el) => el.classList.contains('flash-place'));
    expect(underGlyph).toBeLessThan(glyphCell.findIndex((el) => el.tagName === 'text'));

    const colours = [...document.querySelectorAll('.bar button')].find(
      (b) => b.getAttribute('aria-pressed') !== null,
    );
    act(() => { (colours as HTMLButtonElement).click(); });

    selectCell(6);
    typeDigit('1');
    const colourCell = [...document.querySelectorAll('.board svg > g')[6]!.children];
    const ring = colourCell.find((el) => el.classList.contains('flash-place'))!;
    expect(ring.getAttribute('fill')).toBe('none');
    expect(colourCell.indexOf(ring)).toBeGreaterThan(
      colourCell.findIndex((el) => el.getAttribute('fill')?.startsWith('var(--symbol-')));
  });

  it('does not flash for a mark', async () => {
    await mount();

    markCell(5, '4');

    expect(cellContents(5).marks).toEqual(['4']);
    expect(lit('place')).toEqual([]);
  });

  it('lights the whole row when its last cell goes in, and not before', async () => {
    await mount();

    // the top row is the clue, 1, and three cells to go: 2, 3, 4
    selectCell(1);
    typeDigit('2');
    selectCell(2);
    typeDigit('3');
    expect(lit('house')).toEqual([]);

    selectCell(3);
    typeDigit('4');
    expect(lit('house')).toEqual([0, 1, 2, 3]);
  });

  it('sweeps out from the cell that completed the row', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    selectCell(3);
    typeDigit('4');
    selectCell(2);
    typeDigit('3');

    // from the third cell, one step to each neighbour and two to the far end
    expect(delayOf('house', 2)).toBe(0);
    expect(delayOf('house', 1)).toBe(delayOf('house', 3));
    expect(delayOf('house', 0)).toBeGreaterThan(delayOf('house', 1)!);
  });

  it('does not light a full row with a symbol in it twice, which is plainly not done', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    selectCell(2);
    typeDigit('3');
    selectCell(3);
    typeDigit('2');

    expect(lit('house')).toEqual([]);
  });

  it('flashes the board green when a check finds nothing wrong, and red when it does', async () => {
    await mount();

    selectCell(1);
    typeDigit(SOLUTION[1]!);
    await pressAction('Check');
    await waitFor(() => expect(showing('right')).toBe(true));
    expect(showing('wrong')).toBe(false);

    selectCell(2);
    typeDigit('4');
    await pressAction('Check');
    await waitFor(() => expect(showing('wrong')).toBe(true));
  });

  it('flashes red when the board fills up wrong, the way it sounds', async () => {
    await mount();

    for (let cell = 1; cell < SOLUTION.length; cell++) {
      selectCell(cell);
      typeDigit(cell === SOLUTION.length - 1 ? '2' : SOLUTION[cell]!);
    }

    await waitFor(() => expect(showing('wrong')).toBe(true));
  });

  it('takes a flash away once it has played', async () => {
    await mount();

    selectCell(5);
    typeDigit('4');
    expect(lit('place')).toEqual([5]);

    await waitFor(() => expect(lit('place')).toEqual([]));
  });
});

/**
 * Where a hint points. Like the flashes, read off the elements rather than off the screen: these
 * say which cells are ringed in which colour, and when a ring is drawn again.
 */
describe('the player, ringing what a hint is about', () => {
  /** The cells ringed in this tone, by id. */
  function ringed(tone: 'hint' | 'error'): number[] {
    return [...document.querySelectorAll(`.board svg .callout-${tone}`)]
      .map((ring) => Number(ring.getAttribute('data-callout-cell')))
      .sort((a, b) => a - b);
  }

  it('rings the cells the next step changes', async () => {
    await mount();

    pressHint();

    await waitFor(() => expect(ringed('hint')).toEqual([5]));
    expect(ringed('error')).toEqual([]);
  });

  it('rings a mistake it found in the error colour instead', async () => {
    await mount();

    hint = { step: null, wrongValues: [3], missingCandidates: [6] };
    pressHint();

    await waitFor(() => expect(ringed('error')).toEqual([3, 6]));
    expect(ringed('hint')).toEqual([]);
  });

  it('lands the ring again when the same hint is asked for again', async () => {
    // the answer is identical, so without a fresh element the second press would change nothing on
    // screen — and a press that changes nothing looks like a press that did not register
    await mount();

    pressHint();
    await waitFor(() => expect(ringed('hint')).toEqual([5]));
    const first = document.querySelector('.board svg .callout');

    pressHint();
    await waitFor(() => expect(document.querySelector('.board svg .callout')).not.toBe(first));
    expect(ringed('hint')).toEqual([5]);
  });

  it('takes the ring away once the board moves on', async () => {
    await mount();

    pressHint();
    await waitFor(() => expect(ringed('hint')).toEqual([5]));

    selectCell(5);
    typeDigit('4');

    expect(ringed('hint')).toEqual([]);
  });

  it('gives the hint’s message the whole status line until the next move', async () => {
    // squeezed in beside the tags, a technique's name came out as its first word
    const line = () => document.querySelector('.statusline')?.className ?? '';
    await mount();
    expect(line()).not.toContain('takeover');

    pressHint();
    await waitFor(() => expect(line()).toContain('takeover'));

    selectCell(5);
    typeDigit('4');

    expect(line()).not.toContain('takeover');
  });

  it('gives a mistake it found the whole line as well', async () => {
    await mount();

    hint = { step: null, wrongValues: [3], missingCandidates: [] };
    pressHint();

    await waitFor(() => expect(document.querySelector('.statusline')?.className).toContain('error takeover'));
  });
});

describe('the player, keeping a game on the server', () => {
  beforeEach(() => playingAs('player'));

  it('writes the game down there rather than in this browser', async () => {
    await mount();

    selectCell(1);
    typeDigit('2');
    markCell(5, '3');
    await back();

    await waitFor(() => expect(games.abc123).toBeDefined());
    expect(games.abc123!.values).toBe('1200000000000000');
    expect(games.abc123!.marks[5]).toBe('3');
    expect(games.abc123!.name).toBe('test puzzle');
    expect(localStorage.getItem('multisudoku:progress')).toBeNull();
  });

  it('picks up a game started on another device', async () => {
    games = {
      abc123: {
        name: 'test puzzle',
        values: '1000000000000002',
        marks: ['', '34', ...Array.from({ length: 14 }, () => '')],
        history: [],
        elapsedMs: 90_000,
        hintKeys: [],
        checkKeys: [],
        marksFilled: false,
        startedAt: '2026-10-05T09:00:00Z',
        savedAt: '2026-10-05T09:30:00Z',
      },
    };

    await mount();

    expect(cellContents(15).value).toBe('2');
    expect(cellContents(1).marks).toEqual(['3', '4']);
    expect(document.querySelector('.clock')?.textContent).toBe('1:30');
  });

  it('keeps nothing for nobody, since there is nobody to keep it for', async () => {
    localStorage.removeItem('multisudoku:player');
    await mount();

    selectCell(1);
    typeDigit('2');
    await back();
    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(calls.some((call) => call.url.includes('/games'))).toBe(false);
  });

  it('hands over the games this browser kept before they moved, once', async () => {
    localStorage.setItem('multisudoku:progress', JSON.stringify({
      key: {
        id: 'abc123',
        geometryId: 'standard-4x4',
        clues: PUZZLE.values,
        name: 'test puzzle',
        board: { values: '1200000000000000', marks: [] },
        history: [],
        elapsedMs: 12_000,
        savedAt: 1,
      },
    }));

    await home();

    await waitFor(() => expect(games.abc123?.values).toBe('1200000000000000'));
    expect(localStorage.getItem('multisudoku:progress')).toBeNull();

    // and the home screen offers it, as it did when it was in this browser
    const tile = await screen.findByText('Progress & History', { selector: '.tile-name' });
    await waitFor(() => expect(tile.closest('button')!.textContent).toMatch(/test puzzle/));
  });
});

describe('the player, with friends', () => {
  beforeEach(() => playingAs('player'));

  it('finds somebody by name and asks them', async () => {
    searchable = [{ id: 'friend', name: 'Friend', relation: 'none' }];
    await home();

    window.location.hash = 'friends';

    const search = await screen.findByPlaceholderText(/Part of a name/);
    fireEvent.change(search, { target: { value: 'khol' } });

    await screen.findByText('Friend');
    await tap('Ask');

    expect(befriended).toEqual(['friend']);
    expect(requested.some((url) => url.includes('/friends/search?q=khol'))).toBe(true);
  });

  it('does not search on one letter', async () => {
    await home();
    window.location.hash = 'friends';

    const search = await screen.findByPlaceholderText(/Part of a name/);
    fireEvent.change(search, { target: { value: 'k' } });
    await new Promise((resolve) => setTimeout(resolve, 400));

    expect(requested.some((url) => url.includes('/friends/search'))).toBe(false);
  });

  it('says on the home screen that somebody is waiting, and takes the answer', async () => {
    friendsOf = {
      friends: [],
      incoming: [{ id: 'friend', name: 'Friend', requestedAt: '2026-10-05T10:00:00Z' }],
      outgoing: [],
    };

    await home();

    await tap('Friend would like to compare solves');

    await screen.findByText('Waiting for you');
    await tap('Accept');

    expect(befriended).toEqual(['friend']);
  });

  it('declines a request without asking anything back', async () => {
    friendsOf = {
      friends: [],
      incoming: [{ id: 'friend', name: 'Friend', requestedAt: '2026-10-05T10:00:00Z' }],
      outgoing: [],
    };

    await home();
    window.location.hash = 'friends';

    await tap('Decline');

    expect(unfriended).toEqual(['friend']);
    expect(befriended).toEqual([]);
  });

  it("leads from a friend to everything they have solved, and opens one you have not done to play", async () => {
    friendsOf = {
      friends: [{ id: 'friend', name: 'Friend', solved: 1, since: '2026-10-01T10:00:00Z' }],
      incoming: [],
      outgoing: [],
    };
    circleResults = [{
      playerId: 'friend',
      playerName: 'Friend',
      puzzleId: 'abc123',
      elapsedMs: 75_000,
      hintsUsed: 1,
      checks: 0,
      firstSolvedAt: '2026-10-04T10:00:00Z',
      lastSolvedAt: '2026-10-04T10:00:00Z',
      solves: 1,
      puzzleLabel: '2026-10-04',
      geometryId: 'standard-4x4',
      inStore: true,
      collectionIds: [],
    }];

    await home();
    window.location.hash = 'friends';

    await tap('Friend');
    await waitFor(() => expect(window.location.hash).toBe('#leaderboard/solves/friend'));

    const row = (await screen.findByText('1:15')).closest('.card')!;
    expect(row.textContent).toContain('Not solved by you yet');
    // two stars: the hint cost one
    expect(row.querySelector('.stars')?.getAttribute('aria-label')).toMatch(/^2 of 3 stars/);

    await act(async () => { (row as HTMLButtonElement).click(); });
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    // to play, not to look at: the pad is there and the answer is not
    expect(document.querySelector('.pad')).not.toBeNull();
    expect(cellContents(5).value).toBeNull();
  });
});

describe('the player, looking at the leaderboard', () => {
  beforeEach(() => playingAs('player'));

  const STANDINGS = [
    {
      playerId: 'friend', playerName: 'Friend', puzzleId: 'abc123', elapsedMs: 50_000,
      hintsUsed: 0, checks: 1, firstSolvedAt: '2026-10-04T10:00:00Z',
      lastSolvedAt: '2026-10-04T10:00:00Z', solves: 1,
    },
    {
      playerId: 'player', playerName: 'Player', puzzleId: 'abc123', elapsedMs: 61_000,
      hintsUsed: 2, checks: 0, marksFilled: true, firstSolvedAt: '2026-10-05T10:00:00Z',
      lastSolvedAt: '2026-10-05T10:00:00Z', solves: 1,
    },
  ];

  /** The rows of the open leaderboard, as what each one says. */
  function standings() {
    return [...document.querySelectorAll('.standings li')].map((row) => row.textContent);
  }

  it('is offered once the solve is recorded, and ranks the reader among their friends', async () => {
    leaderboard = STANDINGS;
    await mount();

    // not before: a list of other people's times is a race, not a record
    expect(screen.queryByText('Leaderboard')).toBeNull();

    await solveIt();
    await tap('Leaderboard');

    await waitFor(() => expect(standings()).toHaveLength(2));
    expect(standings()[0]).toContain('Friend');
    expect(standings()[0]).toContain('0:50');
    expect(standings()[0]).toContain('1 check');
    expect(standings()[1]).toContain('You');
    expect(standings()[1]).toContain('2 hints');
    expect(standings()[1]).toContain('marks filled');
  });

  it('says how to change it when nobody else is on it', async () => {
    leaderboard = [STANDINGS[1]];
    await mount();

    await solveIt();
    await tap('Leaderboard');

    await screen.findByText(/None of your friends has finished this one yet/);
  });

  it('is offered when looking back at a solve', async () => {
    leaderboard = STANDINGS;
    results = [{
      playerId: 'player', puzzleId: 'abc123', elapsedMs: 61_000, hintsUsed: 0,
      firstSolvedAt: '2026-10-05T10:00:00Z', lastSolvedAt: '2026-10-05T10:00:00Z',
      solves: 1, puzzleLabel: '2026-10-05', geometryId: 'standard-4x4', inStore: true,
    }];

    await home();
    window.location.hash = 'progress';

    // the history's one row, once the server's answer is on the screen
    const row = await waitFor(() => {
      const found = document.querySelector('.cards .card button.card-open');
      expect(found).not.toBeNull();
      return found as HTMLButtonElement;
    });
    await act(async () => { row.click(); });
    await waitFor(() => expect(cellContents(5).value).toBe(SOLUTION[5]));

    await tap('Leaderboard');
    await waitFor(() => expect(standings()).toHaveLength(2));
  });
});

describe('the player, on the central leaderboard', () => {
  beforeEach(() => {
    playingAs('player');
    friendsOf = {
      friends: [{ id: 'friend', name: 'Friend', solved: 2, since: '2026-10-01T10:00:00Z' }],
      incoming: [],
      outgoing: [],
    };
  });

  /** A rating at a level, as a solve carries one. */
  function rated(level: string) {
    return { level, maxLevel: level, label: level.toLowerCase(), solved: true, backtrackCount: 0, stepCount: 20, current: true };
  }

  /** A solve in the circle's list, with what a test does not care about filled in. */
  function circleSolve(row: Record<string, unknown>) {
    return {
      elapsedMs: 60_000,
      hintsUsed: 0,
      checks: 0,
      marksFilled: false,
      firstSolvedAt: new Date().toISOString(),
      lastSolvedAt: new Date().toISOString(),
      solves: 1,
      // listed, not drawn: opening one still lays out the 4x4 every board here is
      geometryId: 'standard-9x9',
      inStore: true,
      collectionIds: [],
      ...row,
    };
  }

  /** The standings, as each row's text. */
  function table() {
    return [...document.querySelectorAll('.standings.ranking li')].map((row) => row.textContent ?? '');
  }

  async function leaderboard(route = 'leaderboard') {
    await home();
    window.location.hash = route;
    await waitFor(() => expect(screen.queryByText('Loading…')).toBeNull());
  }

  it('is a tile on the home screen', async () => {
    await home();
    await tap('Leaderboard');

    await waitFor(() => expect(window.location.hash).toBe('#leaderboard'));
    await screen.findByText('Standings');
  });

  it('ranks everybody by stars times difficulty, not by time', async () => {
    circleResults = [
      // quick, but a beginner and with a hint and a check: one star, worth 3
      circleSolve({ playerId: 'player', puzzleId: 'p1', elapsedMs: 10_000, hintsUsed: 1, checks: 1, rating: rated('Beginner') }),
      // slow, but an expert with only a check: two stars, worth 24
      circleSolve({ playerId: 'friend', playerName: 'Friend', puzzleId: 'k1', elapsedMs: 900_000, checks: 1, rating: rated('Expert') }),
    ];

    await leaderboard();

    await waitFor(() => expect(table()).toHaveLength(2));
    expect(table()[0]).toMatch(/^1Friend1 solved · 0 with three stars48pts$/);
    expect(table()[1]).toMatch(/^2You1 solved · 0 with three stars3pts$/);
  });

  it('counts a puzzle of five grids five times, and filled marks not at all', async () => {
    circleResults = [
      circleSolve({ playerId: 'player', puzzleId: 'p1', rating: rated('Beginner'), geometryId: 'cross5-9x9', marksFilled: true }),
      circleSolve({ playerId: 'friend', playerName: 'Friend', puzzleId: 'k1', rating: rated('Beginner') }),
    ];

    await leaderboard();

    await waitFor(() => expect(table()).toHaveLength(2));
    expect(table()[0]).toMatch(/^1You1 solved · 1 with three stars45pts$/);
    expect(table()[1]).toMatch(/^2Friend1 solved · 1 with three stars9pts$/);
  });

  it('keeps a friend who has solved nothing on the table', async () => {
    circleResults = [circleSolve({ playerId: 'player', puzzleId: 'p1', rating: rated('Beginner') })];

    await leaderboard();

    await waitFor(() => expect(table()).toHaveLength(2));
    expect(table()[1]).toContain('Friend');
    expect(table()[1]).toContain('0 solved');
  });

  it('narrows to a period, by when each puzzle was first solved', async () => {
    circleResults = [
      circleSolve({ playerId: 'player', puzzleId: 'old', rating: rated('Expert'), firstSolvedAt: '2020-01-01T10:00:00Z' }),
      circleSolve({ playerId: 'player', puzzleId: 'new', rating: rated('Beginner') }),
    ];

    await leaderboard();

    // all time is the default
    await waitFor(() => expect(table()[0]).toContain('81pts'));

    await tap('This month');
    await waitFor(() => expect(table()[0]).toMatch(/stars9pts$/));
  });

  it('narrows to a family of puzzles, found by its collection names', async () => {
    circleResults = [
      circleSolve({ playerId: 'player', puzzleId: 'd1', rating: rated('Beginner'), collectionIds: ['daily'] }),
      circleSolve({ playerId: 'player', puzzleId: 'x1', rating: rated('Expert'), collectionIds: ['elsewhere'] }),
    ];

    await leaderboard();
    await waitFor(() => expect(table()[0]).toContain('81pts'));

    await tap('Daily');
    await waitFor(() => expect(table()[0]).toMatch(/stars9pts$/));
  });

  it('scores head to head on the puzzles both solved, by the quicker first solve', async () => {
    circleResults = [
      circleSolve({ playerId: 'player', puzzleId: 'both', puzzleLabel: '2026-10-04', elapsedMs: 50_000 }),
      circleSolve({ playerId: 'friend', playerName: 'Friend', puzzleId: 'both', puzzleLabel: '2026-10-04', elapsedMs: 70_000 }),
      circleSolve({ playerId: 'friend', playerName: 'Friend', puzzleId: 'hers', elapsedMs: 1_000 }),
    ];

    await leaderboard();

    const duel = await screen.findByText('You 1 – 0 Friend');
    expect(duel.closest('.card')?.textContent).toContain('1 solved by both');

    await act(async () => { (duel.closest('button') as HTMLButtonElement).click(); });
    await screen.findByText('You 0:50');
    await screen.findByText('Friend 1:10');
  });

  it('lists every puzzle once, with everybody who solved it and the quickest marked', async () => {
    circleResults = [
      circleSolve({ playerId: 'player', puzzleId: 'both', puzzleLabel: '2026-10-04', elapsedMs: 90_000 }),
      circleSolve({ playerId: 'friend', playerName: 'Friend', puzzleId: 'both', puzzleLabel: '2026-10-04', elapsedMs: 70_000 }),
      circleSolve({ playerId: 'player', puzzleId: 'mine', puzzleLabel: '2026-10-03' }),
    ];

    await leaderboard('leaderboard/solves');

    await waitFor(() => expect(document.querySelectorAll('.puzzle-solves')).toHaveLength(2));

    const shared = [...document.querySelectorAll('.puzzle-solves')].find((card) =>
      card.textContent?.includes('Friend'))!;

    expect(shared.querySelector('.solver.won')?.textContent).toBe('Friend');
    expect(shared.textContent).toContain('1:30');
  });

  it('picks out the puzzles still to beat', async () => {
    circleResults = [
      circleSolve({ playerId: 'player', puzzleId: 'both', puzzleLabel: '2026-10-04' }),
      circleSolve({ playerId: 'friend', playerName: 'Friend', puzzleId: 'both', puzzleLabel: '2026-10-04' }),
      circleSolve({ playerId: 'friend', playerName: 'Friend', puzzleId: 'abc123', puzzleLabel: '2026-10-05' }),
      circleSolve({ playerId: 'player', puzzleId: 'mine', puzzleLabel: '2026-10-03' }),
    ];

    await leaderboard('leaderboard/solves');
    await waitFor(() => expect(document.querySelectorAll('.puzzle-solves')).toHaveLength(3));

    await tap('To beat');

    await waitFor(() => expect(document.querySelectorAll('.puzzle-solves')).toHaveLength(1));
    expect(document.querySelector('.puzzle-solves')?.textContent).toContain('Not solved by you yet');
  });

  it('opens a puzzle you have solved as it came out, with its leaderboard to hand', async () => {
    circleResults = [
      circleSolve({ playerId: 'player', puzzleId: 'abc123', puzzleLabel: '2026-10-04', elapsedMs: 61_000 }),
    ];

    await leaderboard('leaderboard/solves');

    const card = await waitFor(() => {
      const found = document.querySelector('.puzzle-solves');
      expect(found).not.toBeNull();
      return found as HTMLButtonElement;
    });
    await act(async () => { card.click(); });

    await waitFor(() => expect(cellContents(5).value).toBe(SOLUTION[5]));
    expect(document.body.textContent).toContain('Solved in 1:01');
    await screen.findByText('Leaderboard');
  });
});

describe('the player, in a duel', () => {
  beforeEach(() => {
    playingAs('player');
    friendsOf = { friends: [{ id: 'friend', name: 'Friend', solved: 3, since: '2026-10-01T10:00:00Z' }], incoming: [], outgoing: [] };
  });

  /** Accepts the friend's challenge from the home screen and waits for the race to be on. */
  async function accept() {
    duels = [makeDuel('friend')];

    await home();
    await tap('Friend challenges you to a duel');
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());
    await waitFor(() => expect(duelStream).not.toBeNull());
    await waitFor(() => expect(document.querySelector('.vs-overlay')).toBeNull());
  }

  /** The other player's progress bar. */
  const theirBar = () => document.querySelector('.vs-bar.theirs');

  it('challenges the friend picked when a difficulty is chosen, and waits for them with the board covered', async () => {
    await home();
    await tap('Daily Challenge');
    await tap('Challenge a friend');
    await tap('Friend');
    await screen.findByText('Duel against Friend');
    await tap('Beginner');

    await screen.findByText('Waiting for Friend…');
    expect(duelSent[0]).toMatchObject({ kind: 'challenge', body: { puzzleId: 'abc123', friendId: 'friend' } });
    expect(document.querySelector('.vs-overlay.covering')).not.toBeNull();

    // nothing goes in before the start
    selectCell(1);
    typeDigit('2');
    expect(cellContents(1).value).toBeNull();
  });

  it('says why a duel cannot be had, and opens nothing', async () => {
    duelRefusal = 'You have already solved this puzzle, so it cannot be a duel.';

    await home();
    await tap('Daily Challenge');
    await tap('Challenge a friend');
    await tap('Friend');
    await tap('Beginner');

    await screen.findByText(duelRefusal);
    expect(document.querySelector('.board svg')).toBeNull();
  });

  it('accepts from the home screen, and races with no check, hint or restore point', async () => {
    await accept();

    expect(duelSent[0]).toMatchObject({ kind: 'accept' });
    expect(screen.queryByText('Save point')).toBeNull();
    expect(screen.queryByText('Restore')).toBeNull();

    const action = (label: string) =>
      [...document.querySelectorAll('.actions button')].find((b) => b.textContent === label) as HTMLButtonElement;
    expect(action('Hint').disabled).toBe(true);
    expect(action('Check').disabled).toBe(true);

    // two bars, mine first
    expect([...document.querySelectorAll('.vs-name')].map((n) => n.textContent)).toEqual(['You', 'Friend']);
  });

  it('reports the board as it changes, and keeps no game in progress', async () => {
    await accept();

    selectCell(1);
    typeDigit(SOLUTION[1]!);

    await waitFor(() => expect(duelSent.some((sent) => sent.kind === 'board')).toBe(true));
    expect(document.querySelector('.vs-bar.mine .vs-count')?.textContent).toBe('1/15');
    expect(calls.some((call) => /\/games\//.test(call.url) && call.method === 'PUT')).toBe(false);
  });

  it('moves the other player’s bar as they play, with a flash every time', async () => {
    await accept();

    act(() => {
      duels[0]!.challenger.filled = 4;
      duelEvent(duelChange({}));
    });

    await waitFor(() => expect(theirBar()?.querySelector('.vs-count')?.textContent).toBe('4/15'));
    // the flash is bumped by an effect, a render after the count, so wait for it too
    const first = await waitFor(() => {
      const flash = theirBar()?.querySelector('.vs-flash');
      expect(flash).not.toBeNull();
      return flash;
    });

    act(() => {
      duels[0]!.challenger.filled = 5;
      duelEvent(duelChange({}));
    });

    // a new flash, not the old one left standing
    await waitFor(() => expect(theirBar()?.querySelector('.vs-count')?.textContent).toBe('5/15'));
    await waitFor(() => expect(theirBar()?.querySelector('.vs-flash')).not.toBe(first));
  });

  it('says you win when your board is the first one right', async () => {
    await accept();
    await solveIt();

    await screen.findByText('You win!');
    expect(document.body.textContent).toContain('One duel point to you');
  });

  it('says you lose when the other gets there first, and lets you finish', async () => {
    await accept();

    act(() => duelEvent(duelChange({ state: 'over', outcome: 'solved', winnerId: 'friend', winnerMs: 50_000 })));

    await screen.findByText('You lose');
    await tap('Keep playing');
    expect(document.querySelector('.vs-overlay')).toBeNull();

    selectCell(1);
    typeDigit(SOLUTION[1]!);
    expect(cellContents(1).value).toBe(SOLUTION[1]);
  });

  it('asks before leaving a duel that has begun, and leaving is a forfeit', async () => {
    await accept();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);

    await back();

    expect(confirm).toHaveBeenCalledTimes(1);
    expect(String(confirm.mock.calls[0]![0])).toContain('forfeit');
    await waitFor(() => expect(duelSent.some((sent) => sent.kind === 'leave')).toBe(true));
  });

  it('declines from the home screen', async () => {
    duels = [makeDuel('friend')];

    await home();
    await tap('Decline');

    await waitFor(() => expect(duelSent).toContainEqual({ kind: 'leave', body: null }));
  });

  it('counts duel points on the leaderboard', async () => {
    duels = [
      makeDuel('player', { id: 'a', state: 'over', outcome: 'solved', winnerId: 'player' }),
      makeDuel('friend', { id: 'b', state: 'over', outcome: 'forfeit', winnerId: 'player' }),
      makeDuel('friend', { id: 'c', state: 'over', outcome: 'solved', winnerId: 'friend' }),
      // never raced: no point either way
      makeDuel('player', { id: 'd', state: 'over', outcome: 'declined' }),
    ];

    await home();
    window.location.hash = 'leaderboard';

    await screen.findByText('Your duel points');
    expect(document.querySelector('.duel-points .standing-points')?.textContent).toBe('2pts');
    await screen.findByText('You 2 – 1 Friend');
  });
});

describe('the player, finishing a symbol', () => {
  it('lights every copy of a symbol when its last one goes in, and sets its key back', async () => {
    await mount();

    const ones = [...SOLUTION].flatMap((symbol, id) => (symbol === '1' && id !== 0 ? [id] : []));
    for (const id of ones.slice(0, -1)) {
      selectCell(id);
      typeDigit('1');
    }

    const key = () => [...document.querySelectorAll('.pad button')].find((b) => b.textContent === '1');
    expect(document.querySelectorAll('.flash-symbol')).toHaveLength(0);
    expect(key()?.classList.contains('done')).toBe(false);

    selectCell(ones.at(-1)!);
    typeDigit('1');

    expect(document.querySelectorAll('.flash-symbol')).toHaveLength(4);
    expect(key()?.classList.contains('done')).toBe(true);
  });
});

describe('the player, solving a board together', () => {
  beforeEach(() => playingAs('player'));

  /** Taps the invitation on the home screen and waits for the shared board. */
  async function join() {
    await home();
    await tap('Friend asks you to solve a Twin 4x4 together');
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    // the stream has opened and said where the game stands
    await waitFor(() => expect(coopStream).not.toBeNull());
  }

  it('offers to invite a friend only on a shape that splits in two', async () => {
    collections = [COLLECTION, ...WEEKLY_COLLECTIONS];
    labels = [{ count: 40, difficulties: ['beginner'] }];
    friendsOf = { friends: [{ id: 'friend', name: 'Friend', solved: 3, since: '2026-10-01T10:00:00Z' }], incoming: [], outgoing: [] };

    await home();
    await tap('Weekly Challenge');
    await tap('Clover 9x9');

    // one grid: nothing to split
    await screen.findByText('Beginner');
    expect(screen.queryByText('Invite friend')).toBeNull();
  });

  it('asks the friend picked when a difficulty is chosen, and opens the board straight away', async () => {
    shareTwin();
    coopGames = [];
    collections = [COLLECTION, ...WEEKLY_COLLECTIONS];
    labels = [{ count: 40, difficulties: ['beginner'] }];
    friendsOf = { friends: [{ id: 'friend', name: 'Friend', solved: 3, since: '2026-10-01T10:00:00Z' }], incoming: [], outgoing: [] };

    await home();
    await tap('Weekly Challenge');
    await tap('Clover 9x9');
    await tap('Invite friend');
    await tap('Friend');
    await screen.findByText('With Friend');
    await tap('Beginner');

    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());
    expect(coopSent[0]).toMatchObject({ kind: 'invite', body: { puzzleId: 'twin1', friendId: 'friend' } });
  });

  it('joins from the invitation on the home screen, with no restore point and its own Clear', async () => {
    shareTwin();
    await join();

    expect(calls).toContainEqual({ method: 'PUT', url: '/api/players/player/coop/g1' });

    // a board put aside by one player would go back over the other's work
    expect(screen.queryByText('Save point')).toBeNull();
    expect(screen.queryByText('Restore')).toBeNull();
    expect(screen.queryByText('Restart')).toBeNull();
    await screen.findByText('Clear');

    // who it is with, on the line above the board
    expect(document.querySelector('.tag.partner')?.textContent).toContain('Friend');
  });

  it('writes in its own half and the shared block, and not in the other player’s', async () => {
    shareTwin();
    await join();

    selectCell(MINE);
    typeDigit(TWIN_SOLUTION[MINE]!);
    expect(cellContents(MINE).value).toBe(TWIN_SOLUTION[MINE]);

    selectCell(SHARED);
    typeDigit('3');

    await waitFor(() => expect(coopSent.filter((sent) => sent.kind === 'moves')).toHaveLength(2));
    const moves = coopSent.filter((sent) => sent.kind === 'moves');
    expect(moves[0]!.body).toEqual({ cells: [{ id: MINE, value: TWIN_SOLUTION[MINE], marks: '' }] });
    expect(moves[1]!.body).toEqual({ cells: [{ id: SHARED, value: '3', marks: '' }] });

    // theirs: set back on the board, and nothing typed there goes anywhere
    const theirs = document.querySelectorAll('.board svg > g')[THEIRS]!.querySelector('rect');
    expect(theirs?.getAttribute('fill')).toContain('--cell-foreign');

    selectCell(THEIRS);
    typeDigit('4');
    expect(cellContents(THEIRS).value).toBeNull();
    expect(coopSent.filter((sent) => sent.kind === 'moves')).toHaveLength(2);
  });

  it('still offers Fill marks after the other player filled theirs, and leaves the shared marks be', async () => {
    shareTwin();
    await join();

    // the other player filled their half, the shared block with it, and has worked that one down
    partnerMoves([
      { id: THEIRS, value: '0', marks: '34' },
      { id: SHARED, value: '0', marks: '4' },
    ]);
    await waitFor(() => expect(cellContents(SHARED).marks).toEqual(['4']));

    // none of this player's own cells is marked, so the fill is still theirs to take
    await tap('Fill marks');

    await waitFor(() => expect(coopSent.filter((sent) => sent.kind === 'moves')).toHaveLength(1));
    expect(coopSent.find((sent) => sent.kind === 'moves')!.body).toEqual({ cells: [{ id: MINE, value: '0', marks: '12' }] });
    expect(cellContents(SHARED).marks).toEqual(['4']);

    // and once it is taken, it goes
    await waitFor(() => expect(document.querySelector('.statusline .fillmarks')).toBeNull());
  });

  it('shows the other player’s moves as they arrive, lit in their colour', async () => {
    shareTwin();
    await join();

    partnerMoves([{ id: THEIRS, value: '3', marks: '' }]);

    await waitFor(() => expect(cellContents(THEIRS).value).toBe('3'));
    expect(document.querySelector('.flash-partner')).not.toBeNull();
  });

  it('sends Undo to the server, which takes back only this player’s own move', async () => {
    shareTwin();
    await join();

    // nothing of this player's to take back yet
    const undo = () => [...document.querySelectorAll('.actions button')].find((b) => b.textContent === 'Undo') as HTMLButtonElement;
    expect(undo().disabled).toBe(true);

    selectCell(MINE);
    typeDigit('1');
    await waitFor(() => expect(undo().disabled).toBe(false));

    pressUndo();

    await waitFor(() => expect(coopSent.some((sent) => sent.kind === 'undo')).toBe(true));
  });

  it('counts a hint towards the game rather than keeping it to itself', async () => {
    shareTwin();
    await join();

    pressHint();

    await waitFor(() => expect(coopSent.some((sent) => sent.kind === 'help')).toBe(true));
    expect(coopSent.find((sent) => sent.kind === 'help')!.body).toHaveProperty('hintKey');
  });

  it('is filed by the server for both when the last cell goes in, and says it was done together', async () => {
    shareTwin();
    await join();

    partnerMoves([{ id: THEIRS, value: TWIN_SOLUTION[THEIRS]!, marks: '' }]);
    await waitFor(() => expect(cellContents(THEIRS).value).toBe(TWIN_SOLUTION[THEIRS]));

    selectCell(MINE);
    typeDigit(TWIN_SOLUTION[MINE]!);
    selectCell(SHARED);
    typeDigit(TWIN_SOLUTION[SHARED]!);

    await waitFor(() => expect(document.querySelector('.statusline')?.textContent).toContain('Solved together'));
    expect(document.querySelector('.statusline')?.textContent).toContain('recorded for you and Friend');

    // the board did not file anything itself: the server did, for both
    expect(recorded).toEqual([]);
  });

  it('carries on when the other player leaves, and says they have', async () => {
    shareTwin();
    await join();

    act(() => streamEvent({
      kind: 'status',
      by: 'friend',
      status: { ...shared!.status, version: shared!.status.version + 1, left: ['friend'] },
    }));

    await waitFor(() => expect(document.querySelector('.tag.partner')?.textContent).toContain('left'));

    // the game goes on: this player's moves still go to it
    selectCell(MINE);
    typeDigit('1');
    expect(cellContents(MINE).value).toBe('1');
    await waitFor(() => expect(coopSent.some((sent) => sent.kind === 'moves')).toBe(true));
  });

  it('says the game is over once both have left, and stops taking moves', async () => {
    shareTwin();
    await join();

    act(() => streamEvent({ kind: 'ended', by: 'friend' }));

    await waitFor(() =>
      expect(document.querySelector('.statusline')?.textContent).toContain('Friend has left as well'));

    selectCell(MINE);
    typeDigit('1');
    expect(cellContents(MINE).value).toBeNull();
  });

  it('shows a game this player left on the home screen, and rejoins it from there', async () => {
    shareTwin();
    shared!.status = { ...shared!.status, accepted: true, left: ['player'] };

    await home();
    await tap('Your Twin 4x4 with Friend is still going — rejoin');
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    // rejoined on the way in, without anybody being asked again
    expect(coopSent.map((sent) => sent.kind)).toContain('join');
    expect(shared!.status.left).toEqual([]);
  });

  it('shows a game going on the home screen, and opens it without joining it again', async () => {
    shareTwin();
    shared!.status = { ...shared!.status, accepted: true };

    await home();
    await tap('Your Twin 4x4 with Friend — carry on');
    await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());

    expect(coopSent.map((sent) => sent.kind)).not.toContain('join');
  });

  it('leaves from the list of games without ending it, and says the other one carries on', async () => {
    shareTwin();
    shared!.status = { ...shared!.status, accepted: true };
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);

    await home();
    window.location.hash = 'progress';

    const leave = await screen.findByLabelText('Leave Twins');
    await act(async () => { leave.click(); });

    await waitFor(() => expect(coopSent.map((sent) => sent.kind)).toContain('leave'));
    expect(confirm.mock.calls[0]![0]).toContain('Friend can carry on without you');

    // still listed, as one to rejoin — and with nothing more to leave
    await screen.findByText(/you left — tap to rejoin/);
    expect(screen.queryByLabelText('Leave Twins')).toBeNull();
  });
});

/**
 * "More…" on a hint: the whole pattern, in the roles a worked example uses, drawn over the board
 * the hint was asked on. It came with the hint, so it is never a second request or a second hint.
 */
describe('the player, showing a hint’s whole pattern', () => {
  const WITH_PATTERN = {
    ...deduction(NAKED_SINGLE),
    pattern: {
      cells: [{ cellId: 6, role: 'Pattern', note: null }],
      candidates: [],
      partitions: [],
      links: [],
    },
    note: 'Every other symbol is already in a house of this cell.',
  };

  /** The tint behind a cell, as the grid fills its rectangle. */
  const tint = (id: number) =>
    document.querySelector(`.board svg [data-cell-id="${id}"] rect`)?.getAttribute('fill') ?? '';

  const moreButton = () =>
    [...document.querySelectorAll('.statusline button')].find((b) => b.textContent === 'more…') as
      | HTMLButtonElement
      | undefined;

  it('offers nothing more for a hint that came without a pattern', async () => {
    await mount();

    pressHint();
    await waitFor(() => expect(document.body.textContent).toContain('Naked Single'));
    expect(moreButton()).toBeUndefined();
  });

  it('draws the pattern on the board when asked, and the plain hint again when asked', async () => {
    hint = WITH_PATTERN;
    await mount();

    pressHint();
    await waitFor(() => expect(moreButton()).toBeDefined());
    expect(tint(6)).not.toContain('role-pattern');

    act(() => moreButton()!.click());

    expect(tint(6)).toContain('role-pattern');
    // the cell the hint fills, in the colour a placement has on the technique page
    expect(tint(5)).toContain('role-placed');

    const less = [...document.querySelectorAll('.statusline button')].find((b) => b.textContent === 'less');
    act(() => (less as HTMLButtonElement).click());
    expect(tint(6)).not.toContain('role-pattern');
  });

  it('starts the next hint plain again', async () => {
    hint = WITH_PATTERN;
    await mount();

    pressHint();
    await waitFor(() => expect(moreButton()).toBeDefined());
    act(() => moreButton()!.click());
    expect(tint(6)).toContain('role-pattern');

    pressHint();
    await waitFor(() => expect(moreButton()).toBeDefined());
    expect(tint(6)).not.toContain('role-pattern');
  });

  it('is neither another request nor another hint on the record', async () => {
    playingAs('player');
    hint = WITH_PATTERN;
    await mount();

    pressHint();
    await waitFor(() => expect(moreButton()).toBeDefined());
    act(() => moreButton()!.click());

    expect(hintRequests).toHaveLength(1);

    await solveIt();

    await waitFor(() => expect(recorded).toHaveLength(1));
    expect(recorded[0]!.hintsUsed).toBe(1);
  });
});
