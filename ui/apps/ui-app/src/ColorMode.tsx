import { symbolColors, symbolLegend, type ColorMode } from '@multisudoku/shared';

/**
 * Colour mode's pieces that are not the board itself: the switch, and the legend that has to go
 * with it wherever the pad is not there to be one.
 *
 * Here rather than in the board screen because three screens draw a board — a puzzle, a technique's
 * worked examples and a practice board — and a way of reading a board that worked on one of them and
 * not the others would be a setting that seemed to switch itself off. The choice itself is owned by
 * `App` and handed down, for the same reason: one copy, so that turning it on anywhere turns it on
 * everywhere without a reload.
 */

/**
 * The switch, as the board's bar has always worn it.
 *
 * A swatch rather than a glyph: it is the palette it turns on, which says "colours" without needing
 * a legend of its own.
 */
export function ColorToggle({ colors }: { colors: ColorMode }) {
  return (
    <button
      className={colors.on ? 'icon active' : 'icon'}
      aria-pressed={colors.on}
      title={
        colors.on
          ? 'Show symbols as glyphs'
          : 'Show symbols as colours. The keys are unchanged — the pad, or the legend under a ' +
            'board without one, says which is which.'
      }
      onClick={colors.toggle}
    >
      <span className="colorswatch" aria-hidden="true" />
    </button>
  );
}

/**
 * Which colour is which symbol, as a row of small swatches with their characters.
 *
 * On a puzzle the pad is the legend. A worked example has no pad, and a practice board loses its
 * pad once it is finished — and both go on talking about symbols by their characters ("3 is confined
 * to two rows", "7 from r4c5"), which on a board of colours names nothing that is on it. Nothing at
 * all when the board is not in colours.
 */
export function SymbolLegend({ symbols, on }: { symbols: readonly string[]; on: boolean }) {
  const legend = on ? symbolLegend(symbols) : [];
  if (legend.length === 0) return null;

  return (
    <ul className="symbollegend" aria-label="Which colour is which symbol">
      {legend.map((key) => (
        <li key={key.symbol}>
          <span className="symbollegend-swatch" style={{ background: key.color }} />
          <span className="symbollegend-label">{key.symbol}</span>
        </li>
      ))}
    </ul>
  );
}

/**
 * A symbol named in a sentence: its character, with its colour in front of it when the board is
 * showing colours, so that "look at the 3s" points at something visible.
 */
export function SymbolName({
  symbol,
  symbols,
  on,
}: {
  symbol: string;
  symbols: readonly string[];
  on: boolean;
}) {
  const color = on ? symbolColors(symbols)?.get(symbol) : undefined;

  return (
    <>
      {color && <span className="symbolname-swatch" style={{ background: color }} aria-hidden="true" />}
      {symbol}
    </>
  );
}
