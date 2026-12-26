import { memo } from 'react';
import { remaining } from '../model/game';

/**
 * The digit pad, with how many of each digit are left to place. A digit with none left lights up
 * and stays lit: on the cube that is 81 copies placed, and worth seeing from across the room.
 *
 * Below it the lens: pin a digit and every board shows where it is and where it can still go —
 * cross-hatching across slices without having to look at them. Selecting a filled cell lenses its
 * digit for as long as it is selected, so the pinned lens is for keeping one on while moving about.
 */

interface PadProps {
  values: Uint8Array;
  solution: Uint8Array;
  striking: boolean;
  lens: number;
  pinned: number;
  selectedCandidates: number;
  onDigit: (digit: number) => void;
  onMode: (striking: boolean) => void;
  onLens: (digit: number) => void;
  onErase: () => void;
  onUndo: () => void;
  canUndo: boolean;
}

export const Pad = memo(function Pad({
  values,
  solution,
  striking,
  lens,
  pinned,
  selectedCandidates,
  onDigit,
  onMode,
  onLens,
  onErase,
  onUndo,
  canUndo,
}: PadProps) {
  return (
    <section className="pad" aria-label="Digits">
      <div className="mode-switch" role="radiogroup" aria-label="What a digit does">
        <button type="button" role="radio" aria-checked={!striking} className={!striking ? 'on' : ''} onClick={() => onMode(false)}>
          Place
        </button>
        <button type="button" role="radio" aria-checked={striking} className={striking ? 'on strike' : ''} onClick={() => onMode(true)}>
          Strike <kbd>⇧</kbd>
        </button>
      </div>

      <div className="digits">
        {[1, 2, 3, 4, 5, 6, 7, 8, 9].map((d) => {
          const left = remaining(values, solution, d);
          const possible = (selectedCandidates & (1 << (d - 1))) !== 0;
          return (
            <button
              key={d}
              type="button"
              className={`digit ${left === 0 ? 'done' : ''} ${possible ? 'possible' : ''} ${lens === d ? 'lensed' : ''}`}
              style={{ ['--digit' as string]: `var(--symbol-${d})` }}
              onClick={() => onDigit(d)}
              aria-label={`${striking ? 'Strike' : 'Place'} ${d}, ${left} left`}
            >
              <span className="digit-value">{d}</span>
              <span className="digit-left">{left === 0 ? '✓' : left}</span>
            </button>
          );
        })}
      </div>

      <div className="pad-actions">
        <button type="button" onClick={onErase}>
          Erase
        </button>
        <button type="button" onClick={onUndo} disabled={!canUndo}>
          Undo <kbd>Z</kbd>
        </button>
      </div>

      <div className="lens-row" aria-label="Lens: show where a digit is and can go">
        <span className="lens-title">Lens</span>
        {[1, 2, 3, 4, 5, 6, 7, 8, 9].map((d) => (
          <button
            key={d}
            type="button"
            className={`lens-chip ${pinned === d ? 'on' : ''}`}
            style={{ ['--digit' as string]: `var(--symbol-${d})` }}
            aria-pressed={pinned === d}
            title={`Pin the lens on ${d} (Alt+${d})`}
            onClick={() => onLens(pinned === d ? 0 : d)}
          >
            {d}
          </button>
        ))}
      </div>
    </section>
  );
});
