import {
  ApiError,
  api,
  boardFromCells,
  countFilled,
  emptyBoard,
  marksPerCell,
  puzzleFromClues,
  type Board,
  type Puzzle,
  type SaveGameRequest,
  type SavedGameState,
  type SavedGameSummary,
} from '@multisudoku/shared';

/**
 * The games a player is part-way through, kept so that leaving a puzzle is not the same as throwing
 * it away — and kept on the server, so that a game started on a phone carries on on a laptop and
 * survives a cleared cache.
 *
 * They used to be in this browser's `localStorage`, twelve at a time. What moved is where they live;
 * what a game *is* did not: the board, the marks, the undo stack, the clock, and the help taken so
 * far, written on every change. The server keeps them first-person — nobody else reads a
 * half-finished grid, friends included.
 *
 * Two shapes cross the wire. A list gets {@link SavedGameSummary}: enough to say what a game is, how
 * far in, and to lay its board out again. Opening one gets {@link SavedGameState}, the whole thing.
 */
export type SavedGame = SavedGameSummary;

/**
 * How many steps of the undo stack go with a save. The whole stack of a 5-cross with marks is the
 * one thing here big enough to matter, and the last twenty steps are what anybody undoes. The server
 * refuses more.
 */
export const KEEP_HISTORY = 20;

/** How long after the last change a save goes out. Long enough not to send one per tap. */
export const SAVE_DELAY_MS = 800;

/** A game as the board needs it back. */
export interface ResumedGame {
  board: Board;
  history: Board[];
  elapsedMs: number;
  hintsUsed: string[];
  checks: string[];
  marksFilled: boolean;
}

/**
 * What a game is written down as.
 *
 * The board and every step of the undo stack go as values plus per-cell marks — the shape a restore
 * point and a hint request already use — because a `Map` is not something JSON keeps.
 */
export function toSaveRequest(
  puzzle: Puzzle,
  board: Board,
  history: readonly Board[],
  elapsedMs: number,
  hintsUsed: ReadonlySet<string>,
  checks: ReadonlySet<string>,
  marksFilled: boolean,
): SaveGameRequest {
  return {
    name: puzzle.name,
    values: board.values,
    marks: marksPerCell(board),
    history: history.slice(-KEEP_HISTORY).map((step) => ({
      values: step.values,
      marks: marksPerCell(step),
    })),
    elapsedMs: Math.round(elapsedMs),
    hintKeys: [...hintsUsed],
    checkKeys: [...checks],
    marksFilled,
  };
}

/**
 * A saved game as the board takes it back, or null when it is not a game of this puzzle.
 *
 * The clues are checked rather than trusted: restoring the wrong board onto a puzzle would be worse
 * than the lost progress this whole module exists to prevent.
 */
export function resumeGame(puzzle: Puzzle, saved: SavedGameState | null): ResumedGame | null {
  if (!saved || saved.clues !== puzzle.values || saved.values.length !== puzzle.values.length) {
    return null;
  }

  return {
    board: boardFromCells(saved.values, saved.marks),
    history: saved.history.map((step) => boardFromCells(step.values, step.marks)),
    elapsedMs: saved.elapsedMs,
    hintsUsed: saved.hintKeys,
    checks: saved.checkKeys,
    marksFilled: saved.marksFilled,
  };
}

/**
 * The board a puzzle on paper has got to, as the app plays it: the entries read off the paper
 * written into the puzzle's own clues, or null when nothing was written in or the reading is not of
 * this puzzle.
 *
 * Entries, never clues — they are what Erase and Check act on, and a wrong one goes across as it
 * is, because it is the player's and Check is what finds it. The clues are the puzzle's, which is
 * also what keeps the puzzle the paper's rather than a new one per scan. No marks: the paper's pencil
 * marks are not read.
 *
 * @param entries 81 characters for a 9x9, a digit where one was written and `.` elsewhere.
 */
export function paperBoard(puzzle: Puzzle, entries: string): Board | null {
  if (entries.length !== puzzle.values.length) return null;
  let written = false;
  const values = [...puzzle.values]
    .map((clue, i) => {
      const entry = entries[i]!;
      if (!/[1-9]/.test(entry) || /[1-9A-Za-z]/.test(clue)) return clue;
      written = true;
      return entry;
    })
    .join('');
  return written ? emptyBoard(values) : null;
}

/**
 * Whether a saved game has anything on it the paper would replace: an entry or a mark beyond the
 * clues. Only then is a player asked which board to keep.
 */
export function hasProgress(saved: SavedGameState | null, puzzle: Puzzle): boolean {
  if (!saved) return false;
  return countFilled(saved.values) > countFilled(puzzle.values) || saved.marks.some((m) => m.length > 0);
}

/**
 * Whether there is a game here worth remembering.
 *
 * Opening a puzzle and looking at it is not playing it: without this, every puzzle ever tapped
 * would sit in the list of games in progress for ever. Time counts as well as entries, because a
 * few minutes of staring at a hard grid is progress of a kind and losing the clock would sting.
 *
 * So does asking for help, and for a sharper reason than the others: the help a solve took is part
 * of what gets recorded when it is finished, and a game that is not saved does not keep it. Without
 * this, leaving the puzzle after a hint and coming back would file the solve as having needed none.
 */
export function hasStarted(
  puzzle: Puzzle,
  board: Board,
  elapsedMs: number,
  hintsUsed: ReadonlySet<string> = new Set(),
  marksFilled = false,
  checks: ReadonlySet<string> = new Set(),
): boolean {
  return (
    countFilled(board.values) > countFilled(puzzle.values) ||
    board.marks.size > 0 ||
    hintsUsed.size > 0 ||
    checks.size > 0 ||
    marksFilled ||
    elapsedMs >= 30_000
  );
}

/**
 * What identifies a check, so that checking the same board twice counts once.
 *
 * A check compares the values on the board against the answer, so the values are what it is
 * *about*: two presses on the same values are the same question, and the second is told nothing new.
 * The marks do not enter into it — a check never looks at them. Hashed because the set is kept with
 * the game, and a 369-character board per check would be most of it.
 */
export function checkKey(values: string): string {
  let hash = 5381;
  for (let i = 0; i < values.length; i++) hash = ((hash * 33) ^ values.charCodeAt(i)) >>> 0;

  return `${values.length}:${hash.toString(36)}`;
}

/**
 * A saved game as the puzzle it was, so a list can offer to carry on with it.
 *
 * Rebuilt from the clues rather than fetched again: everything the board needs is in the clue
 * string, and the rating came with the summary.
 */
export function toPuzzle(saved: SavedGame): Puzzle {
  return puzzleFromClues({
    id: saved.puzzleId,
    geometryId: saved.geometryId,
    name: saved.name,
    values: saved.clues,
    rating: saved.rating,
    sourceDifficulty: saved.sourceDifficulty,
  });
}

/** How far through a saved game is, for a line in the list. */
export function progressOf(saved: SavedGame): { filled: number; total: number } {
  return { filled: saved.filled, total: saved.total };
}

/**
 * Whether there is nothing left to enter on a saved game.
 *
 * "Finished" here means *full*, not *correct* — a full board that is wrong is one somebody still has
 * to put right, and a solved one is deleted by the server in the same write that records it. So a
 * full game in this list is a board whose solve could not be filed, and it is kept out of the games
 * to carry on with rather than offered as one.
 */
export function isFinished(saved: SavedGame): boolean {
  return saved.total > 0 && saved.filled === saved.total;
}

/**
 * The public ids of the games still going, for a draw that must not hand one of them back.
 *
 * Here rather than at the screen that uses it, so that what counts as "a game I am in the middle
 * of" is decided in the same file as what counts as finished.
 */
export function openPuzzleIds(saved: readonly SavedGame[]): string[] {
  return saved.filter((game) => !isFinished(game)).map((game) => game.puzzleId);
}

// ---- writing them down ----------------------------------------------------------------------

/** One write to the server: a save or a deletion of a game. */
export type GameWrite = (options: { keepalive: boolean }) => Promise<void>;

/**
 * The queue a game's writes go through, so that they reach the server in the order they were made.
 *
 * A save goes out a moment after the last change rather than on every tap, and only one request is
 * ever in flight: two saves racing would let an older board land after a newer one and overwrite
 * it. Only the newest write waiting is kept — a board three taps old is not worth sending once the
 * current one is known — and it goes the moment the one in flight comes back.
 *
 * Deleting a game goes through the same queue for the same reason: a save still in flight must not
 * land after the deletion and bring the game back.
 */
export interface GameSaver {
  /** Waits {@link SAVE_DELAY_MS} for things to settle, then writes. Replaces any write still waiting. */
  schedule(write: GameWrite): void;
  /**
   * Writes whatever is waiting now, and resolves once nothing is waiting or in flight. `keepalive`
   * lets the request outlive the page — what a save made as the tab closes needs.
   */
  flush(keepalive?: boolean): Promise<void>;
  /** Forgets whatever is waiting. What is already in flight goes on. */
  cancel(): void;
  /** Resolves once nothing is in flight. */
  idle(): Promise<void>;
}

/**
 * Makes a {@link GameSaver}.
 *
 * `onResult` hears about every write: `true` when it went through, `false` with the error when it did
 * not — which the board turns into a line saying the game is not saved, until the next one goes
 * through.
 */
export function createSaver(
  onResult: (saved: boolean, error?: unknown) => void = () => undefined,
  delayMs = SAVE_DELAY_MS,
): GameSaver {
  let waiting: GameWrite | null = null;
  let timer: ReturnType<typeof setTimeout> | null = null;
  let inFlight: Promise<void> | null = null;

  const clearTimer = () => {
    if (timer !== null) clearTimeout(timer);
    timer = null;
  };

  const run = (keepalive: boolean) => {
    if (inFlight || !waiting) return;

    const write = waiting;
    waiting = null;

    inFlight = write({ keepalive })
      .then(() => onResult(true))
      .catch((error: unknown) => onResult(false, error))
      .finally(() => {
        inFlight = null;

        // something newer arrived while this was out, and its own wait is already over
        if (waiting && timer === null) run(false);
      });
  };

  return {
    schedule(write) {
      waiting = write;
      clearTimer();
      timer = setTimeout(() => {
        timer = null;
        run(false);
      }, delayMs);
    },

    async flush(keepalive = false) {
      clearTimer();

      while (inFlight || waiting) {
        if (!inFlight) run(keepalive);
        await inFlight;
      }
    },

    cancel() {
      clearTimer();
      waiting = null;
    },

    async idle() {
      while (inFlight) await inFlight;
    },
  };
}

// ---- the games this browser used to keep ------------------------------------------------------

/** Where the browser kept games before they moved to the server. */
const LEGACY_KEY = 'multisudoku:progress';

/** A game as the browser used to keep it: a board's marks as `[cell, symbols]` pairs. */
interface LegacyBoard {
  values: string;
  marks: [number, string[]][];
}

interface LegacyGame {
  id?: string;
  clues?: string;
  name?: string;
  board?: LegacyBoard;
  history?: LegacyBoard[];
  elapsedMs?: number;
  hintsUsed?: string[];
  marksFilled?: boolean;
}

function fromLegacy(board: LegacyBoard): Board {
  return { values: board.values, marks: new Map(board.marks) };
}

/**
 * Hands the games this browser kept before they moved to the server over to the player now playing,
 * once, and forgets them here.
 *
 * Without this the move would have quietly dropped every game somebody had on the go the day it
 * shipped. A game the server already holds for that puzzle wins — it is the newer one — and a game
 * the server refuses outright (a puzzle it has never heard of, a save from before ids were kept) is
 * dropped rather than offered again on every start. Anything that fails for a reason that might pass
 * — the server being unreachable — keeps the lot for next time.
 *
 * Returns how many were handed over.
 */
export async function adoptLocalGames(playerId: string): Promise<number> {
  let stored: Record<string, LegacyGame>;

  try {
    const raw = localStorage.getItem(LEGACY_KEY);
    if (!raw) return 0;

    const parsed: unknown = JSON.parse(raw);
    stored = parsed && typeof parsed === 'object' ? (parsed as Record<string, LegacyGame>) : {};
  } catch {
    return 0;
  }

  let adopted = 0;

  for (const game of Object.values(stored)) {
    if (!game.id || !game.board || !game.clues) continue;

    try {
      if (await api.getSavedGame(playerId, game.id)) continue;

      const board = fromLegacy(game.board);

      await api.saveGame(playerId, game.id, {
        name: game.name ?? '',
        values: board.values,
        marks: marksPerCell(board),
        history: (game.history ?? []).slice(-KEEP_HISTORY).map((step) => {
          const past = fromLegacy(step);
          return { values: past.values, marks: marksPerCell(past) };
        }),
        elapsedMs: Math.round(game.elapsedMs ?? 0),
        hintKeys: game.hintsUsed ?? [],
        checkKeys: [],
        marksFilled: game.marksFilled ?? false,
      });

      adopted++;
    } catch (error) {
      // the server said no to this one, and will say no again: let it go
      if (error instanceof ApiError && error.status >= 400 && error.status < 500) continue;

      // anything else might work next time, so nothing is forgotten yet
      return adopted;
    }
  }

  try {
    localStorage.removeItem(LEGACY_KEY);
  } catch {
    /* it will be offered again next time, and the server will already have it */
  }

  return adopted;
}
