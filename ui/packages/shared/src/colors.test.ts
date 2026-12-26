import { describe, expect, it } from 'vitest';
import {
  MAX_COLOR_SYMBOLS,
  supportsColorMode,
  symbolColor,
  symbolColors,
  symbolLegend,
} from './colors';

const digits = (count: number) =>
  Array.from({ length: count }, (_, i) => String.fromCharCode(49 + i));

describe('the symbol palette', () => {
  it('colours an alphabet up to the cap and refuses one past it', () => {
    expect(supportsColorMode(digits(4))).toBe(true);
    expect(supportsColorMode(digits(MAX_COLOR_SYMBOLS))).toBe(true);
    expect(supportsColorMode(digits(MAX_COLOR_SYMBOLS + 1))).toBe(false);

    // an empty alphabet is not a board, and colouring nothing is not the sensible reading
    expect(supportsColorMode([])).toBe(false);
  });

  it('gives every symbol a colour of its own', () => {
    const colors = symbolColors(digits(MAX_COLOR_SYMBOLS));

    expect(colors).not.toBeNull();
    expect(new Set(colors!.values()).size).toBe(MAX_COLOR_SYMBOLS);
  });

  it('goes through a custom property, so the two themes can differ', () => {
    // a literal here would be a colour that only reads in one theme, which is the bug the whole
    // custom-property rule exists to stop
    expect(symbolColor(digits(4), '1')).toMatch(/^var\(--symbol-1, #[0-9a-f]{6}\)$/);
    expect(symbolColor(digits(4), '4')).toMatch(/^var\(--symbol-4, /);
  });

  it('keys a colour on the symbol’s place in the alphabet, not on the character', () => {
    // a 16x16 board's symbols run into letters; what matters is where in the alphabet it sits
    const letters = ['A', 'B', 'C', 'D'];

    expect(symbolColor(letters, 'A')).toBe(symbolColor(digits(4), '1'));
    expect(symbolColor(letters, 'D')).toBe(symbolColor(digits(4), '4'));
  });

  it('has nothing to say about a symbol that is not in the alphabet', () => {
    expect(symbolColor(digits(4), '9')).toBeNull();
    expect(symbolColors(digits(MAX_COLOR_SYMBOLS + 1))).toBeNull();
  });

  it('builds a legend in alphabet order, so the keys read left to right', () => {
    const legend = symbolLegend(digits(4));

    expect(legend.map((entry) => entry.symbol)).toEqual(['1', '2', '3', '4']);
    expect(legend.every((entry) => entry.color.startsWith('var(--symbol-'))).toBe(true);

    // no legend where there is no colour mode to explain
    expect(symbolLegend(digits(MAX_COLOR_SYMBOLS + 1))).toEqual([]);
  });
});
