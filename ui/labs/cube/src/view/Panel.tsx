import { memo, useCallback, useMemo, type ReactNode } from 'react';
import { AXIS_NAMES, cellAt, N, type Axis, type Geometry } from '../model/geometry';
import { bit } from '../model/digits';
import type { Move } from '../model/moves';
import type { Derived, Focus, HelpLevel } from './derive';
import type { Fx } from './fx';
import { CellLayer, PANEL_POSITIONS, type CellLook } from './CellLayer';

/**
 * One slice drawn flat: a 9x9 board in any orientation. The cube's three planes and the surface's
 * six faces are all this, placed differently.
 *
 * An orientation is which axis runs down the rows and which across the columns, and whether either
 * runs backwards — the net needs that, since a face unfolded to the left of the front one has to
 * run its depth axis towards the front for the shared edge to meet.
 *
 * **Drawn to be cheap to redraw**, because it is redrawn on everything: a selection, a lens, every
 * beat of a cascade. Three planes are 243 cells and well over a thousand SVG elements, and React's
 * development build — the only build the lab is usually run in — spent 0.2 s re-creating them on a
 * fast desktop and over a second on a slow one, for every click. So:
 *
 * - the cells are a `CellLayer`: SVG nodes made once and written to only where something changed;
 * - **the lens is CSS**, not a redraw: a cell carries its value (`v5`) and its candidates (`k3 k5`)
 *   as classes, the board says which digit is lensed (`data-lens`), and the stylesheet does the
 *   rest — pinning another digit writes nothing at all;
 * - the effects are a layer of their own, so a cascade's flashes do not touch the cells under them.
 */

export interface PanelSpec {
  key: string;
  slice: number;
  rowAxis: Axis;
  rowFlip: boolean;
  colAxis: Axis;
  colFlip: boolean;
}

export interface BoardState {
  geo: Geometry;
  values: Uint8Array;
  givens: Uint8Array;
  struck: Uint16Array;
  derived: Derived;
  focus: Focus;
  selected: number;
  showCandidates: boolean;
  striking: boolean;
  help: HelpLevel;
  hint: Move | null;
  fx: readonly Fx[];
}

export function panelCells(geo: Geometry, spec: PanelSpec): Int16Array {
  const slice = geo.slices[spec.slice]!;
  const out = new Int16Array(N * N);
  for (let r = 0; r < N; r++)
    for (let c = 0; c < N; c++) {
      const p = [0, 0, 0];
      p[slice.axis] = slice.at;
      p[spec.rowAxis] = spec.rowFlip ? N - 1 - r : r;
      p[spec.colAxis] = spec.colFlip ? N - 1 - c : c;
      out[r * N + c] = cellAt(geo, p);
    }
  return out;
}

interface PanelProps {
  spec: PanelSpec;
  state: BoardState;
  active: boolean;
  /** Something laid over the panel, such as a label at an edge of the net. */
  children?: ReactNode;
  onPick: (cell: number, panel: string) => void;
}

const LINE_CLASS = ['line-x', 'line-y', 'line-z'] as const;

/** `k1 k4 k9`: a cell's candidates as classes, for the lens to find in the stylesheet. */
export function candidateClasses(cand: number): string {
  let out = '';
  for (let d = 1; d <= 9; d++) if (cand & bit(d)) out += ` k${d}`;
  return out;
}

function PanelImpl({ spec, state, active, children, onPick }: PanelProps) {
  const { geo, values, givens, derived, focus, selected, help, hint } = state;
  const pickHere = useCallback((cell: number) => onPick(cell, spec.key), [onPick, spec.key]);
  const cells = useMemo(
    () => panelCells(geo, spec),
    // a spec is rebuilt on every render of the board; what it says is these five things
    [geo, spec.slice, spec.rowAxis, spec.rowFlip, spec.colAxis, spec.colFlip],
  );
  const sliceInfo = derived.slices[spec.slice]!;

  const hintCells = new Set(hint?.cells ?? []);
  const hintStrikes = new Map<number, number>();
  for (const e of hint?.eliminate ?? []) hintStrikes.set(e.cell, (hintStrikes.get(e.cell) ?? 0) | bit(e.digit));

  const frame = `frame-${frameTone(sliceInfo, help)}`;

  const lookOf = (cell: number): CellLook => {
    const v = values[cell]!;
    let cls = 'cell';
    if (givens[cell]) cls += ' given';
    else if (v) cls += ' entered';
    if (cell === selected) cls += ' sel';
    else if (focus.lineOf[cell]! >= 0) cls += ` ${LINE_CLASS[focus.lineOf[cell]!]}`;
    else if (focus.peer[cell]) cls += ' peer';
    cls += v ? ` v${v}` : candidateClasses(derived.cand[cell]!);
    if ((help === 'houses' || help === 'cells') && derived.houseTier[cell]! >= 0) cls += ` tint-t${derived.houseTier[cell]}`;
    if (help === 'cells' && derived.targetTier[cell]! >= 0) cls += ` target-t${derived.targetTier[cell]}`;
    if (hintCells.has(cell)) cls += ` hint-cell hint-t${hint!.tier}`;
    if (hint?.place?.cell === cell) cls += ' hint-target';
    return {
      cell,
      cls,
      v,
      cand: v || !state.showCandidates ? 0 : derived.cand[cell]!,
      struck: v || !state.striking ? 0 : state.struck[cell]!,
      strike: hintStrikes.get(cell) ?? 0,
      ghost: hint?.place?.cell === cell ? hint.place.digit : 0,
    };
  };
  const sliceFlash = state.fx.filter((f) => f.kind === 'slice' && f.slices.includes(spec.slice));
  const unlocked = state.fx.filter((f) => f.kind === 'unlock' && f.slices.includes(spec.slice));

  return (
    <svg
      className={`panel ${active ? 'panel-active' : ''}`}
      viewBox="-0.35 -0.35 9.7 9.7"
      role="grid"
      aria-label={`Slice ${AXIS_NAMES[geo.slices[spec.slice]!.axis]} ${geo.slices[spec.slice]!.at + 1}`}
    >
      <rect className={`frame ${frame}`} x={-0.2} y={-0.2} width={9.4} height={9.4} rx={0.3} />
      {unlocked.map((f) => (
        <rect key={`u${f.id}`} className="frame-ping" x={-0.2} y={-0.2} width={9.4} height={9.4} rx={0.3} />
      ))}
      {sliceFlash.map((f) => (
        <rect key={`s${f.id}`} className="frame-flash" x={-0.2} y={-0.2} width={9.4} height={9.4} rx={0.3} />
      ))}

      <CellLayer looks={Array.from(cells, (cell) => lookOf(cell))} positions={PANEL_POSITIONS} onPick={pickHere} />

      <GridLines />
      <FxLayer cells={cells} fx={state.fx} />
      {children}
    </svg>
  );
}

export const Panel = memo(PanelImpl);

/**
 * What the panel says about a slice's frame: `done`, the easiest move's tier (`t0`–`t5`), or
 * `none`. The breathing glow that goes with it is drawn by the panel's wrapper, outside the SVG, as
 * an opacity animation the compositor can run alone — inside the SVG it repainted every one of the
 * board's thousand elements on every frame.
 */
export function frameTone(info: { complete: boolean; tier: number | null }, help: HelpLevel): string {
  if (info.complete) return 'done';
  if (help !== 'off' && info.tier !== null) return `t${info.tier}`;
  return 'none';
}

const GRID_PATH = (() => {
  let thin = '';
  let thick = '';
  for (let i = 0; i <= N; i++) {
    const seg = `M${i} 0V${N}M0 ${i}H${N}`;
    if (i % 3 === 0) thick += seg;
    else thin += seg;
  }
  return { thin, thick };
})();

const GridLines = memo(function GridLines() {
  return (
    <g className="grid" pointerEvents="none">
      <path className="thin" d={GRID_PATH.thin} />
      <path className="thick" d={GRID_PATH.thick} />
    </g>
  );
});

/** The live effects that land in this panel: a ripple of evaporating candidates, a sweep, a pop. */
const FxLayer = memo(function FxLayer({ cells, fx }: { cells: Int16Array; fx: readonly Fx[] }) {
  const here = effectsIn(cells, fx);
  if (here.length === 0) return null;
  return (
    <g pointerEvents="none">
      {here.map(({ fx: f, cell, i, delay }) => {
        const r = Math.floor(i / N);
        const c = i % N;
        const style = { animationDelay: `${delay}ms` };
        if (f.kind === 'cascade') {
          const d = f.digit - 1;
          return (
            <circle
              key={`${f.id}:${cell}:${i}`}
              className="fx fx-cascade"
              cx={c + ((d % 3) + 0.5) / 3}
              cy={r + (Math.floor(d / 3) + 0.5) / 3}
              r={0.13}
              style={{ ...style, fill: `var(--symbol-${f.digit})` }}
            />
          );
        }
        return <rect key={`${f.id}:${cell}:${i}`} className={`fx fx-${f.kind}`} x={c} y={r} width={1} height={1} style={style} />;
      })}
    </g>
  );
});

/** The parts of the live effects that land in this panel, each with its cell's place and delay. */
function effectsIn(cells: Int16Array, fx: readonly Fx[]): { fx: Fx; cell: number; i: number; delay: number }[] {
  if (fx.length === 0) return [];
  const where = new Map<number, number[]>();
  cells.forEach((cell, i) => {
    const list = where.get(cell);
    if (list) list.push(i);
    else where.set(cell, [i]);
  });
  const out: { fx: Fx; cell: number; i: number; delay: number }[] = [];
  for (const f of fx) {
    if (f.kind === 'unlock' || f.kind === 'solved') continue;
    f.cells.forEach((cell, k) => {
      for (const i of where.get(cell) ?? []) out.push({ fx: f, cell, i, delay: f.delays[k] ?? 0 });
    });
  }
  return out;
}
