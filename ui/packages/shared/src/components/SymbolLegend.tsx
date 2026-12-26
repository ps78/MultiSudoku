import { symbolLegend } from '../colors';

export interface SymbolLegendProps {
  /** The puzzle's alphabet, in order. */
  symbols: readonly string[];
  /** Called when a chip is pressed, where the legend doubles as an input. Omit for a legend only. */
  onPick?: (symbol: string) => void;
  /** Set while nothing can be entered, so the chips do not look pressable when they are not. */
  disabled?: boolean;
  className?: string;
}

/**
 * Which key writes which colour.
 *
 * Colour mode takes the one thing off the board that said what a symbol was, so without this the
 * keyboard is unusable: there is nothing on screen connecting the `4` key to the green square it
 * produces. The chip carries the key's own character, which is also the symbol — on a 16x16 board
 * the symbols above 9 are letters, and they are typed as themselves.
 *
 * Rendered as buttons when `onPick` is given, so on a touch screen the legend is also the pad.
 */
export function SymbolLegend({ symbols, onPick, disabled, className }: SymbolLegendProps) {
  const entries = symbolLegend(symbols);
  if (entries.length === 0) return null;

  return (
    <div className={className ? `legend ${className}` : 'legend'} role="list">
      {entries.map(({ symbol, color }) =>
        onPick ? (
          <button
            key={symbol}
            type="button"
            role="listitem"
            className="legend-key"
            disabled={disabled}
            title={`Key ${symbol}`}
            onClick={() => onPick(symbol)}
          >
            <span className="legend-swatch" style={{ background: color }} />
            <span className="legend-label">{symbol}</span>
          </button>
        ) : (
          <span key={symbol} role="listitem" className="legend-key" title={`Key ${symbol}`}>
            <span className="legend-swatch" style={{ background: color }} />
            <span className="legend-label">{symbol}</span>
          </span>
        ),
      )}
    </div>
  );
}
