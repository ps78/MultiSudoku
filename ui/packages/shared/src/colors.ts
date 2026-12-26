import { useCallback, useState } from 'react';

/**
 * The symbol palette: one colour per symbol, for boards drawn as colours rather than as glyphs.
 *
 * A colour is a faster thing to read than a digit — you see that two cells clash before you have
 * read either of them — and for a child or anyone who does not want a puzzle to be about numerals
 * it is the whole point. The rules do not change: the symbols are still the alphabet the geometry
 * declares, and a colour is only how one is drawn.
 */

/**
 * How many symbols a board may have before colours stop being worth it.
 *
 * Sixteen is where distinguishable colours run out, not an arbitrary cap: past it two symbols would
 * have to share one or take one nobody could tell from its neighbour, and a board you cannot read is
 * worse than a board of digits. Every geometry in the catalogue is 16 or under, so this is a guard
 * against a future one rather than a limit anybody meets today.
 *
 * The first nine are the ones that carry every 9x9, so they are the ones chosen to be as far apart
 * as nine colours can be — by lightness as well as hue, and checked with red-green colour blindness
 * simulated. See the palette comment in each app's stylesheet.
 */
export const MAX_COLOR_SYMBOLS = 16;

/**
 * The fallbacks, in symbol order. The real values are the `--symbol-N` custom properties each app
 * defines for both themes; these are what a stylesheet that forgot to define them would show, and
 * exist so the renderer is never asked to draw `undefined`.
 */
const FALLBACKS = [
  '#c8063a',   // crimson
  '#f57500',   // orange
  '#d0c807',   // yellow
  '#00b068',   // green
  '#10d4f6',   // sky
  '#1851b6',   // blue
  '#9d4df7',   // violet
  '#f663b9',   // pink
  '#692301',   // brown
  '#436d03',   // olive
  '#025050',   // pine
  '#acb5d7',   // periwinkle
  '#753875',   // mulberry
  '#1e8f8f',   // teal
  '#eaa29a',   // salmon
  '#997a33',   // bronze
] as const;

/** Whether a board with this alphabet can be drawn in colours at all. */
export function supportsColorMode(symbols: readonly string[]): boolean {
  return symbols.length > 0 && symbols.length <= MAX_COLOR_SYMBOLS;
}

/**
 * The colour for one symbol, as a CSS value, or null when the alphabet is too long to colour or
 * the symbol is not in it.
 *
 * Goes through a custom property so the two themes can differ — the light palette is too dark to
 * read against a dark board and the other way round — which is the same rule every other colour in
 * these apps follows.
 */
export function symbolColor(symbols: readonly string[], symbol: string): string | null {
  if (!supportsColorMode(symbols)) return null;

  const index = symbols.indexOf(symbol);
  if (index < 0) return null;

  return `var(--symbol-${index + 1}, ${FALLBACKS[index]})`;
}

/**
 * Every symbol's colour, or null when the alphabet is too long to colour.
 *
 * Built once per alphabet rather than looked up per cell: a 5-cross draws 369 of them, each with up
 * to nine marks, and `indexOf` down the alphabet for every one of those is work the map
 * does once.
 */
export function symbolColors(symbols: readonly string[]): Map<string, string> | null {
  if (!supportsColorMode(symbols)) return null;

  const colors = new Map<string, string>();
  symbols.forEach((symbol, index) => {
    colors.set(symbol, `var(--symbol-${index + 1}, ${FALLBACKS[index]})`);
  });

  return colors;
}

/**
 * Every symbol's colour as a literal hex value, for drawing on paper; null when the alphabet is too
 * long to colour.
 *
 * A PDF has no stylesheet to resolve a custom property against, so this is the one place a colour
 * is handed out as a literal. The fallbacks are the light palette, which is the right one for paper
 * whatever theme the screen is in: a sheet is white.
 */
export function printSymbolColors(symbols: readonly string[]): Map<string, string> | null {
  if (!supportsColorMode(symbols)) return null;

  const colors = new Map<string, string>();
  symbols.forEach((symbol, index) => {
    colors.set(symbol, FALLBACKS[index] ?? '#000000');
  });

  return colors;
}

/**
 * The outline colours for the grids of a board made of several, in grid order.
 *
 * On a whirlwind or a dense quint the grids overlap, and the edge of one runs through the middle of
 * another; in one colour the outlines are a tangle of orange rectangles nobody can follow round.
 * Eight because the largest shape in the catalogue, the whirlwind, has eight grids, so every grid
 * there has a colour of its own; a bigger composition repeats from the start. Like the symbols,
 * these are fallbacks and the print palette — the real values are `--grid-N` in each stylesheet,
 * for both themes.
 */
const GRID_FALLBACKS = [
  '#e8590c',   // orange
  '#1c7ed6',   // blue
  '#2f9e44',   // green
  '#c2255c',   // raspberry
  '#7048e8',   // violet
  '#0c8599',   // teal
  '#b5850b',   // gold
  '#8d5524',   // brown
] as const;

/** How many grids get a colour of their own before the palette starts again. */
export const GRID_COLOR_COUNT = GRID_FALLBACKS.length;

/** The outline colour of the grid at this index, as a CSS value. */
export function gridColor(index: number): string {
  const slot = index % GRID_COLOR_COUNT;
  return `var(--grid-${slot + 1}, ${GRID_FALLBACKS[slot]})`;
}

/** The outline colour of the grid at this index as a literal, for paper; see `printSymbolColors`. */
export function printGridColor(index: number): string {
  return GRID_FALLBACKS[index % GRID_COLOR_COUNT] ?? '#000000';
}

/** The key that enters a symbol, which is the symbol itself. Named for what a legend calls it. */
export interface SymbolKey {
  symbol: string;
  color: string;
}

/**
 * The legend a player needs in colour mode: which key produces which colour.
 *
 * Without it the pad is a row of unlabelled swatches and the keyboard is unusable, since the thing
 * a key writes is no longer drawn anywhere on the board. Empty when the alphabet cannot be
 * coloured.
 */
export function symbolLegend(symbols: readonly string[]): SymbolKey[] {
  const colors = symbolColors(symbols);
  if (!colors) return [];

  return symbols.map((symbol) => ({ symbol, color: colors.get(symbol) ?? '' }));
}

export const COLOR_MODE_STORAGE_KEY = 'multisudoku:colors';

/**
 * Whether colour mode was left on, defaulting to off.
 *
 * localStorage throws outright in some privacy configurations rather than returning null, so every
 * access is guarded — the same rule the theme preference follows.
 */
export function readColorMode(): boolean {
  try {
    return localStorage.getItem(COLOR_MODE_STORAGE_KEY) === 'on';
  } catch {
    /* storage unavailable */
  }
  return false;
}

export interface ColorMode {
  on: boolean;
  toggle: () => void;
}

/**
 * Owns colour mode for an app, and remembers it.
 *
 * It is a way of reading a board rather than a property of a puzzle, so it belongs to the person
 * and not to what is open: someone who wants colours wants them for the next puzzle too.
 */
export function useColorMode(): ColorMode {
  const [on, setOn] = useState<boolean>(readColorMode);

  const toggle = useCallback(() => {
    setOn((current) => {
      const next = !current;
      try {
        localStorage.setItem(COLOR_MODE_STORAGE_KEY, next ? 'on' : 'off');
      } catch {
        /* storage unavailable; the choice lasts for this page only */
      }
      return next;
    });
  }, []);

  return { on, toggle };
}
