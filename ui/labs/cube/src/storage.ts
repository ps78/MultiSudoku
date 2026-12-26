import type { Kind } from './model/geometry';
import type { AutoFill } from './model/autofill';
import { formatValues, newGame, parseValues, type Game, type LogEvent, type MistakeRule, type Puzzle } from './model/game';
import type { HelpLevel } from './view/derive';
import type { SpaceHelp } from './space/scene';

/**
 * What the lab remembers, in this browser only: one game of each shape, one in the Space view, and
 * the settings of each view.
 *
 * A prototype with no backend, so `localStorage` — the plan's point that nobody finishes a cube in
 * one sitting is the reason it remembers anything at all. Undo history is not kept across a reload:
 * four hundred boards is most of a megabyte, and the board is what matters. Every access is
 * guarded, because storage throws outright in some privacy settings.
 */

const PREFIX = 'cube-lab:';

export interface Settings {
  kind: Kind;
  help: HelpLevel;
  candidates: boolean;
  mistakes: MistakeRule;
  /**
   * What the board fills by itself on a beginner or intermediate puzzle (`autofill.ts`). A key-move
   * puzzle always fills every single: that is what it was made for.
   */
  autofill: AutoFill;
  /** What the cube's fourth corner shows: the 3D overview, or the selected cell's sub-cube close up. */
  corner: Corner;
  sound: boolean;
}

export type Corner = 'overview' | 'subcube';

export const DEFAULT_SETTINGS: Settings = {
  kind: 'cube',
  help: 'slices',
  candidates: false,
  mistakes: 'bounce',
  autofill: 'chains',
  corner: 'overview',
  sound: true,
};

export function loadSettings(): Settings {
  try {
    const raw = localStorage.getItem(PREFIX + 'settings');
    if (raw) return fromStored(JSON.parse(raw) as Partial<Settings> & { chains?: boolean });
  } catch {
    /* storage unavailable or garbled: the defaults stand */
  }
  return DEFAULT_SETTINGS;
}

/** Settings as stored, from before or after auto-fill had more than the chains to offer. */
export function fromStored(stored: Partial<Settings> & { chains?: boolean }): Settings {
  const { chains, ...rest } = stored;
  const settings = { ...DEFAULT_SETTINGS, ...rest };
  if (stored.autofill === undefined && chains !== undefined) settings.autofill = chains ? 'chains' : 'off';
  return settings;
}

export function saveSettings(settings: Settings): void {
  try {
    localStorage.setItem(PREFIX + 'settings', JSON.stringify(settings));
  } catch {
    /* lasts for this page only */
  }
}

interface SavedGame {
  v: 1;
  puzzle: Puzzle;
  values: string;
  /** Struck candidates, only the cells that have any, as [cell, bits] pairs. */
  struck: [number, number][];
  mistakes: number;
  hints: number;
  elapsedMs: number;
  log: LogEvent[];
}

/**
 * Where a game is kept: one per shape for the planes view, and one for the Space view, which plays
 * its own key-move cube rather than taking over the planes view's.
 */
export type Slot = Kind | 'space';

export function saveGame(slot: Slot, game: Game | null, elapsedMs: number): void {
  try {
    if (!game) {
      localStorage.removeItem(PREFIX + 'game:' + slot);
      return;
    }
    const struck: [number, number][] = [];
    game.board.struck.forEach((bits, cell) => bits && struck.push([cell, bits]));
    const saved: SavedGame = {
      v: 1,
      puzzle: game.puzzle,
      values: formatValues(game.board.values),
      struck,
      mistakes: game.mistakes,
      hints: game.hints,
      elapsedMs,
      log: game.log.slice(-5000),
    };
    localStorage.setItem(PREFIX + 'game:' + slot, JSON.stringify(saved));
  } catch {
    /* a full or missing store loses the save, not the game on screen */
  }
}

export function loadGame(slot: Slot, cellCount: number): { game: Game; elapsedMs: number } | null {
  try {
    const raw = localStorage.getItem(PREFIX + 'game:' + slot);
    if (!raw) return null;
    const saved = JSON.parse(raw) as SavedGame;
    if (saved.v !== 1 || saved.puzzle.givens.length !== cellCount) return null;

    const fresh = newGame(saved.puzzle, cellCount);
    const struck = new Uint16Array(cellCount);
    for (const [cell, bits] of saved.struck) struck[cell] = bits;
    const game: Game = {
      ...fresh,
      board: { values: parseValues(saved.values, cellCount), struck },
      mistakes: saved.mistakes,
      hints: saved.hints,
      log: saved.log,
    };
    return { game, elapsedMs: saved.elapsedMs };
  } catch {
    return null;
  }
}

// ---- the Space view ---------------------------------------------------------------------------

export interface SpaceSettings {
  help: SpaceHelp;
  /** The cube's sub-cubes pulled a cell apart. */
  spread: boolean;
  /** The cube turning slowly by itself while nobody is touching it. */
  spin: boolean;
  sound: boolean;
  /** The digit on show, 1 to 9. */
  digit: number;
}

export const DEFAULT_SPACE_SETTINGS: SpaceSettings = { help: 'subcubes', spread: true, spin: true, sound: true, digit: 1 };

export function loadSpaceSettings(): SpaceSettings {
  try {
    const raw = localStorage.getItem(PREFIX + 'space-settings');
    if (raw) {
      const stored = { ...DEFAULT_SPACE_SETTINGS, ...(JSON.parse(raw) as Partial<SpaceSettings>) };
      if (!(stored.digit >= 1 && stored.digit <= 9)) stored.digit = 1;
      return stored;
    }
  } catch {
    /* the defaults stand */
  }
  return DEFAULT_SPACE_SETTINGS;
}

export function saveSpaceSettings(settings: SpaceSettings): void {
  try {
    localStorage.setItem(PREFIX + 'space-settings', JSON.stringify(settings));
  } catch {
    /* lasts for this page only */
  }
}
