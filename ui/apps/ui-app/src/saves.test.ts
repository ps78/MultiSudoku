import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { puzzleFromClues, type Board, type SavedGameState } from '@multisudoku/shared';
import { checkKey, createSaver, hasProgress, paperBoard, resumeGame, toSaveRequest, type GameWrite } from './saves';

/**
 * The games in progress, which live on the server now: what goes out, in what order, and what is
 * taken back.
 *
 * The order is the part worth the most care. A save goes out a moment after a change, and only one
 * is ever in flight — two racing would let an older board land after a newer one and overwrite it,
 * which is a lost evening with no error anywhere.
 */

const PUZZLE = puzzleFromClues({ id: 'abc123', geometryId: 'standard-4x4', name: 'Test', values: '1000000000000000' });

function board(values: string, marks: [number, string[]][] = []): Board {
  return { values, marks: new Map(marks) };
}

/** A write that records itself and finishes when the test says so. */
function controlled(log: string[], name: string) {
  let finish: () => void = () => undefined;
  let fail: (error: Error) => void = () => undefined;

  const write: GameWrite = ({ keepalive }) => {
    log.push(keepalive ? `${name} (keepalive)` : name);
    return new Promise<void>((resolve, reject) => {
      finish = resolve;
      fail = reject;
    });
  };

  return { write, finish: () => finish(), fail: (error: Error) => fail(error) };
}

describe('the saver', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('waits for things to settle, then sends only the newest', async () => {
    const log: string[] = [];
    const saver = createSaver(undefined, 100);

    saver.schedule(controlled(log, 'first').write);
    saver.schedule(controlled(log, 'second').write);
    await vi.advanceTimersByTimeAsync(50);
    expect(log).toEqual([]);

    await vi.advanceTimersByTimeAsync(100);
    expect(log).toEqual(['second']);
  });

  it('never has two writes out at once, and sends the one that waited when the first comes back', async () => {
    const log: string[] = [];
    const saver = createSaver(undefined, 10);

    const first = controlled(log, 'first');
    saver.schedule(first.write);
    await vi.advanceTimersByTimeAsync(10);

    saver.schedule(controlled(log, 'second').write);
    saver.schedule(controlled(log, 'third').write);
    await vi.advanceTimersByTimeAsync(50);

    // the first is still out, so nothing else has gone
    expect(log).toEqual(['first']);

    first.finish();
    await vi.advanceTimersByTimeAsync(0);

    // and only the newest of what waited
    expect(log).toEqual(['first', 'third']);
  });

  it('sends at once when flushed, and says so when the page is going away', async () => {
    const log: string[] = [];
    const saver = createSaver(undefined, 10_000);

    const write = controlled(log, 'save');
    saver.schedule(write.write);

    const flushed = saver.flush(true);
    expect(log).toEqual(['save (keepalive)']);

    write.finish();
    await flushed;
  });

  it('forgets what is waiting when cancelled, but lets what is out finish', async () => {
    const log: string[] = [];
    const saver = createSaver(undefined, 10);

    const out = controlled(log, 'out');
    saver.schedule(out.write);
    await vi.advanceTimersByTimeAsync(10);

    saver.schedule(controlled(log, 'waiting').write);
    saver.cancel();

    out.finish();
    await saver.idle();
    await vi.advanceTimersByTimeAsync(100);

    expect(log).toEqual(['out']);
  });

  it('reports a write that failed, and the next one that went through', async () => {
    const results: boolean[] = [];
    const saver = createSaver((ok) => results.push(ok), 10);
    const log: string[] = [];

    const failing = controlled(log, 'failing');
    saver.schedule(failing.write);
    await vi.advanceTimersByTimeAsync(10);
    failing.fail(new Error('offline'));
    await vi.advanceTimersByTimeAsync(0);

    const working = controlled(log, 'working');
    saver.schedule(working.write);
    await vi.advanceTimersByTimeAsync(10);
    working.finish();
    await saver.idle();

    expect(results).toEqual([false, true]);
  });
});

describe('what a check is', () => {
  it('is the same check on the same values, whatever the marks', () => {
    expect(checkKey('1200000000000000')).toBe(checkKey('1200000000000000'));
  });

  it('is a different check once a value has changed', () => {
    expect(checkKey('1200000000000000')).not.toBe(checkKey('1300000000000000'));
  });
});

describe('writing a game down and taking it back', () => {
  it('keeps the board, the marks and the most recent steps of the undo stack', () => {
    const history = Array.from({ length: 30 }, (_, i) => board(i % 2 ? '1200000000000000' : '1000000000000000'));

    const request = toSaveRequest(
      PUZZLE,
      board('1200000000000000', [[5, ['3', '4']]]),
      history,
      61_000.4,
      new Set(['hint']),
      new Set(['check']),
      true,
    );

    expect(request.values).toBe('1200000000000000');
    expect(request.marks).toHaveLength(16);
    expect(request.marks[5]).toBe('34');
    expect(request.history).toHaveLength(20);
    expect(request.elapsedMs).toBe(61_000);
    expect(request.hintKeys).toEqual(['hint']);
    expect(request.checkKeys).toEqual(['check']);
    expect(request.marksFilled).toBe(true);
  });

  it('takes back a game of this puzzle exactly', () => {
    const saved: SavedGameState = {
      puzzleId: 'abc123',
      geometryId: 'standard-4x4',
      name: 'Test',
      clues: PUZZLE.values,
      values: '1200000000000000',
      marks: ['', '', '', '', '', '34', '', '', '', '', '', '', '', '', '', ''],
      history: [{ values: PUZZLE.values, marks: Array.from({ length: 16 }, () => '') }],
      elapsedMs: 5_000,
      hintKeys: ['a'],
      checkKeys: ['b'],
      marksFilled: true,
      startedAt: '2026-10-05T10:00:00Z',
      savedAt: '2026-10-05T10:05:00Z',
    };

    const resumed = resumeGame(PUZZLE, saved)!;

    expect(resumed.board.values).toBe('1200000000000000');
    expect(resumed.board.marks.get(5)).toEqual(['3', '4']);
    expect(resumed.history).toHaveLength(1);
    expect(resumed.elapsedMs).toBe(5_000);
    expect(resumed.hintsUsed).toEqual(['a']);
    expect(resumed.checks).toEqual(['b']);
    expect(resumed.marksFilled).toBe(true);
  });

  it('refuses a game whose clues are not this puzzle’s', () => {
    expect(resumeGame(PUZZLE, null)).toBeNull();
    expect(resumeGame(PUZZLE, {
      puzzleId: 'abc123', geometryId: 'standard-4x4', name: '', clues: '2000000000000000',
      values: '2000000000000000', marks: [], history: [], elapsedMs: 0, hintKeys: [], checkKeys: [],
      marksFilled: false, startedAt: '', savedAt: '',
    })).toBeNull();
  });
});

describe('a board read off paper', () => {
  it('writes the entries into the puzzle’s own clues, as entries, wrong ones and all', () => {
    // r1c2 is right or wrong alike: what is written goes across, and Check finds it
    const written = paperBoard(PUZZLE, '.4..3...........')!;
    expect(written.values).toBe('1400300000000000');
    expect(written.marks.size).toBe(0);
  });

  it('never writes over a clue, whatever the paper was read as', () => {
    expect(paperBoard(PUZZLE, '9...............')).toBeNull();
    expect(paperBoard(PUZZLE, '92..............')!.values).toBe('1200000000000000');
  });

  it('is nothing when nothing was written, or the reading is not of this puzzle', () => {
    expect(paperBoard(PUZZLE, '.'.repeat(16))).toBeNull();
    expect(paperBoard(PUZZLE, '.2')).toBeNull();
  });

  it('asks which board to keep only when the game in the app has something on it', () => {
    const game = (values: string, marks: string[] = []): SavedGameState => ({
      puzzleId: 'abc123', geometryId: 'standard-4x4', name: '', clues: PUZZLE.values,
      values, marks, history: [], elapsedMs: 90_000, hintKeys: [], checkKeys: [],
      marksFilled: false, startedAt: '', savedAt: '',
    });
    expect(hasProgress(null, PUZZLE)).toBe(false);
    expect(hasProgress(game(PUZZLE.values), PUZZLE)).toBe(false);
    expect(hasProgress(game('1200000000000000'), PUZZLE)).toBe(true);
    expect(hasProgress(game(PUZZLE.values, ['', '34']), PUZZLE)).toBe(true);
  });
});

describe('the games this browser used to keep', () => {
  const LEGACY_KEY = 'multisudoku:progress';

  /** Every request the handover made, and what the stubbed server holds. */
  let requests: { method: string; url: string; body?: unknown }[] = [];
  let held: Record<string, unknown> = {};
  let failWith: number | null = null;

  beforeEach(() => {
    requests = [];
    held = {};
    failWith = null;
    localStorage.clear();

    // The api client binds fetch when its module is first evaluated, and this file has already
    // imported it once at the top — so the registry is cleared and the stub put in place before the
    // dynamic import in each test evaluates it again.
    vi.resetModules();
    vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      const method = init?.method ?? 'GET';
      requests.push({ method, url, body: init?.body ? JSON.parse(String(init.body)) : undefined });

      if (failWith) return new Response(JSON.stringify({ title: 'No' }), { status: failWith });

      const id = url.slice(url.lastIndexOf('/') + 1);

      if (method === 'PUT') {
        held[id] = JSON.parse(String(init!.body));
        return new Response(null, { status: 204 });
      }

      return held[id]
        ? new Response(JSON.stringify(held[id]), { status: 200 })
        : new Response(null, { status: 204 });
    }));
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.resetModules();
    localStorage.clear();
  });

  function legacy(games: Record<string, unknown>) {
    localStorage.setItem(LEGACY_KEY, JSON.stringify(games));
  }

  const OLD_GAME = {
    id: 'abc123',
    geometryId: 'standard-4x4',
    clues: '1000000000000000',
    name: 'Old game',
    board: { values: '1200000000000000', marks: [[5, ['3', '4']]] },
    history: [{ values: '1000000000000000', marks: [] }],
    elapsedMs: 42_000,
    hintsUsed: ['a hint'],
    marksFilled: true,
    savedAt: 1,
  };

  it('hands each game over to the player, and then forgets it here', async () => {
    legacy({ key: OLD_GAME });
    const { adoptLocalGames } = await import('./saves');

    expect(await adoptLocalGames('player')).toBe(1);

    const put = requests.find((request) => request.method === 'PUT')!;
    expect(put.url).toContain('/players/player/games/abc123');
    expect(put.body).toMatchObject({
      name: 'Old game',
      values: '1200000000000000',
      elapsedMs: 42_000,
      hintKeys: ['a hint'],
      marksFilled: true,
    });
    expect((put.body as { marks: string[] }).marks[5]).toBe('34');

    expect(localStorage.getItem(LEGACY_KEY)).toBeNull();
  });

  it('leaves a game the server already holds alone, since that one is newer', async () => {
    legacy({ key: OLD_GAME });
    held.abc123 = { puzzleId: 'abc123' };
    const { adoptLocalGames } = await import('./saves');

    expect(await adoptLocalGames('player')).toBe(0);
    expect(requests.some((request) => request.method === 'PUT')).toBe(false);
    expect(localStorage.getItem(LEGACY_KEY)).toBeNull();
  });

  it('keeps everything for next time when the server cannot be reached', async () => {
    legacy({ key: OLD_GAME });
    failWith = 503;
    const { adoptLocalGames } = await import('./saves');

    expect(await adoptLocalGames('player')).toBe(0);
    expect(localStorage.getItem(LEGACY_KEY)).not.toBeNull();
  });

  it('lets go of a game the server refuses, rather than offering it on every start', async () => {
    legacy({ key: OLD_GAME });
    failWith = 404;
    const { adoptLocalGames } = await import('./saves');

    await adoptLocalGames('player');

    expect(localStorage.getItem(LEGACY_KEY)).toBeNull();
  });
});
