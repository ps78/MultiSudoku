import { memo, useMemo } from 'react';
import { AXES, AXIS_NAMES, type Geometry } from '../model/geometry';
import { TIER_NAMES, type Tier } from '../model/moves';
import type { Derived, HelpLevel } from './derive';
import type { Fx } from './fx';

/**
 * All 27 slices at once, each a thumbnail that fills with colour as its digits go in — and each
 * glowing in the colour of the easiest move it holds.
 *
 * This is the answer to the plan's narrow opening. A minimal cube can come down to one move
 * somewhere in 729 cells, and finding it is a search through 27 boards. Here the search is done:
 * the slices with something to do light up, and the colour says how hard the easiest thing is. A
 * click takes the selection into that slice, keeping its place in the other two directions.
 */

interface NavigatorProps {
  geo: Geometry;
  values: Uint8Array;
  derived: Derived;
  help: HelpLevel;
  /** The slices through the selected cell, which the planes show. */
  current: readonly number[];
  fx: readonly Fx[];
  onPick: (slice: number) => void;
}

export const Navigator = memo(function Navigator({ geo, values, derived, help, current, fx, onPick }: NavigatorProps) {
  const pinged = new Set<number>();
  for (const f of fx) if (f.kind === 'unlock') for (const s of f.slices) pinged.add(s);
  const flashed = new Set<number>();
  for (const f of fx) if (f.kind === 'slice') for (const s of f.slices) flashed.add(s);

  const done = derived.slices.filter((s) => s.complete).length;
  // each slice's 81 values as a string, worked out once per board rather than once per render
  const signatures = useMemo(
    () =>
      geo.slices.map((s) => {
        let signature = '';
        for (const c of s.cells) signature += values[c] || '.';
        return signature;
      }),
    [geo, values],
  );

  return (
    <nav className="navigator" aria-label="Slices">
      <div className="nav-head">
        <span>Slices</span>
        <span className="nav-count">
          {done}/{geo.slices.length} done
        </span>
      </div>
      {AXES.map((axis) => (
        <section key={axis} className="nav-axis">
          <h3 className={`axis-label axis-${AXIS_NAMES[axis]}`}>{AXIS_NAMES[axis]}</h3>
          <div className="nav-grid">
            {geo.slices
              .filter((s) => s.axis === axis)
              .map((s) => {
                const info = derived.slices[s.index]!;
                return (
                  <Thumb
                    key={s.index}
                    slice={s.index}
                    label={`${AXIS_NAMES[s.axis]} ${s.at + 1}`}
                    signature={signatures[s.index]!}
                    tier={help === 'off' ? null : info.tier}
                    ready={help === 'off' ? 0 : info.ready}
                    complete={info.complete}
                    current={current.includes(s.index)}
                    pinged={pinged.has(s.index)}
                    flashed={flashed.has(s.index)}
                    onPick={onPick}
                  />
                );
              })}
          </div>
        </section>
      ))}
    </nav>
  );
});

interface ThumbProps {
  slice: number;
  label: string;
  /** The slice's 81 values as a string, so a thumbnail redraws only when its own slice changed. */
  signature: string;
  tier: Tier | null;
  ready: number;
  complete: boolean;
  current: boolean;
  pinged: boolean;
  flashed: boolean;
  onPick: (slice: number) => void;
}

const Thumb = memo(function Thumb({
  slice,
  label,
  signature,
  tier,
  ready,
  complete,
  current,
  pinged,
  flashed,
  onPick,
}: ThumbProps) {
  const classes = ['thumb'];
  if (complete) classes.push('thumb-done');
  else if (tier !== null) classes.push(`thumb-t${tier}`);
  if (current) classes.push('thumb-current');
  if (pinged) classes.push('thumb-ping');
  if (flashed) classes.push('thumb-flash');

  const title = complete
    ? `${label}: complete`
    : tier === null
      ? `${label}: nothing to do here yet`
      : `${label}: ${ready > 0 ? `${ready} cell${ready === 1 ? '' : 's'} ready, ` : ''}easiest is ${TIER_NAMES[tier]}`;

  return (
    <button type="button" className={classes.join(' ')} title={title} aria-label={title} onClick={() => onPick(slice)}>
      <ThumbPicture signature={signature} />
      <span className="thumb-label">{label.split(' ')[1]}</span>
      {!complete && ready > 0 && <span className="thumb-ready">{ready}</span>}
    </button>
  );
});

/**
 * A thumbnail's 81 squares, apart from the button round them, so that a thumbnail lit or unlit by
 * the selection passing through its slice redraws its frame and not its picture.
 */
const ThumbPicture = memo(function ThumbPicture({ signature }: { signature: string }) {
  return (
    <svg viewBox="0 0 9 9" aria-hidden="true">
      {Array.from(signature, (ch, i) =>
        ch === '.' ? null : <rect key={i} x={i % 9} y={Math.floor(i / 9)} width={1} height={1} style={{ fill: `var(--symbol-${ch})` }} />,
      )}
      <path className="thumb-grid" d="M3 0V9M6 0V9M0 3H9M0 6H9" />
    </svg>
  );
});
