import { memo, type ReactNode } from 'react';
import { AXIS_NAMES, N, cellAt, coordsOf, sliceFor, type Axis, type Geometry } from '../model/geometry';
import { TIER_NAMES } from '../model/moves';
import { Panel, frameTone, type BoardState, type PanelSpec } from './Panel';

/**
 * The two ways of laying slices out flat.
 *
 * **The cube: three planes, the plan's first candidate view.** The three slices through the
 * selected cell, in an L: the z-slice top left, the x-slice beside it sharing its rows (both
 * numbered by y), the y-slice under it sharing its columns (both by x). Every one of the cell's 36
 * peers is on screen, which is the plan's fourth principle — no constraint left to memory — and a
 * coordinate keeps its height or its column from one plane to the next. The fourth corner of the L
 * holds the 3D overview, which is what the three planes are cut from.
 *
 * **The surface: the unfolded box.** Six faces in a cross, each turned so that wherever two touch
 * in the net their shared edge meets. Seven of the twelve edges are split by any net; those cells
 * are drawn twice, once on each face, which is what they are.
 */

export type NetSpec = PanelSpec & { col: number; row: number; name: string };

export function cubePanels(geo: Geometry, selected: number): PanelSpec[] {
  const [x, y, z] = coordsOf(geo, selected);
  return [
    { key: 'xy', slice: sliceFor(geo, 2, z)!.index, rowAxis: 1, rowFlip: false, colAxis: 0, colFlip: false },
    { key: 'zy', slice: sliceFor(geo, 0, x)!.index, rowAxis: 1, rowFlip: false, colAxis: 2, colFlip: false },
    { key: 'xz', slice: sliceFor(geo, 1, y)!.index, rowAxis: 2, rowFlip: false, colAxis: 0, colFlip: false },
  ];
}

/** Which plane shows the slices perpendicular to an axis. */
export const PLANE_FOR_AXIS: Record<Axis, string> = { 0: 'zy', 1: 'xz', 2: 'xy' };

export function netPanels(geo: Geometry): NetSpec[] {
  const face = (axis: Axis, at: number) => sliceFor(geo, axis, at)!.index;
  return [
    { key: 'top', name: 'Top', slice: face(1, 0), rowAxis: 2, rowFlip: true, colAxis: 0, colFlip: false, col: 1, row: 0 },
    { key: 'left', name: 'Left', slice: face(0, 0), rowAxis: 1, rowFlip: false, colAxis: 2, colFlip: true, col: 0, row: 1 },
    { key: 'front', name: 'Front', slice: face(2, 0), rowAxis: 1, rowFlip: false, colAxis: 0, colFlip: false, col: 1, row: 1 },
    { key: 'right', name: 'Right', slice: face(0, N - 1), rowAxis: 1, rowFlip: false, colAxis: 2, colFlip: false, col: 2, row: 1 },
    { key: 'back', name: 'Back', slice: face(2, N - 1), rowAxis: 1, rowFlip: false, colAxis: 0, colFlip: true, col: 3, row: 1 },
    { key: 'bottom', name: 'Bottom', slice: face(1, N - 1), rowAxis: 2, rowFlip: false, colAxis: 0, colFlip: false, col: 1, row: 2 },
  ];
}

/** Where a cell sits in a panel, or null when the panel does not show it. */
export function placeIn(geo: Geometry, spec: PanelSpec, cell: number): { r: number; c: number } | null {
  const slice = geo.slices[spec.slice]!;
  const p = coordsOf(geo, cell);
  if (p[slice.axis] !== slice.at) return null;
  const r = spec.rowFlip ? N - 1 - p[spec.rowAxis]! : p[spec.rowAxis]!;
  const c = spec.colFlip ? N - 1 - p[spec.colAxis]! : p[spec.colAxis]!;
  return { r, c };
}

export function cellIn(geo: Geometry, spec: PanelSpec, r: number, c: number): number {
  const slice = geo.slices[spec.slice]!;
  const p = [0, 0, 0];
  p[slice.axis] = slice.at;
  p[spec.rowAxis] = spec.rowFlip ? N - 1 - r : r;
  p[spec.colAxis] = spec.colFlip ? N - 1 - c : c;
  return cellAt(geo, p);
}

/**
 * The cell an arrow key leads to. Within a panel it is the next cell; off the edge of a net face it
 * is the next face over, one cell in — the edge cell itself is on both faces, so stepping onto it
 * again would be a key press that went nowhere.
 */
export function step(
  geo: Geometry,
  panels: readonly (PanelSpec & { col?: number; row?: number })[],
  active: string,
  selected: number,
  dr: number,
  dc: number,
): { cell: number; panel: string } {
  const spec = panels.find((p) => p.key === active) ?? panels[0]!;
  const at = placeIn(geo, spec, selected);
  if (!at) return { cell: selected, panel: spec.key };
  const r = at.r + dr;
  const c = at.c + dc;
  if (r >= 0 && r < N && c >= 0 && c < N) return { cell: cellIn(geo, spec, r, c), panel: spec.key };

  if (spec.col !== undefined && spec.row !== undefined) {
    const next = panels.find((p) => p.col === spec.col! + dc && p.row === spec.row! + dr);
    if (next) {
      const nr = dr === 0 ? r : dr > 0 ? 1 : N - 2;
      const nc = dc === 0 ? c : dc > 0 ? 1 : N - 2;
      return { cell: cellIn(geo, next, nr, nc), panel: next.key };
    }
  }
  return { cell: selected, panel: spec.key };
}

interface BoardProps {
  state: BoardState;
  active: string;
  onPick: (cell: number, panel: string) => void;
  onActivate: (panel: string) => void;
  /** What goes in the fourth corner of the cube's L, or beside the surface's net. */
  overview: ReactNode;
}

export const CubeBoard = memo(function CubeBoard({ state, active, onPick, onActivate, overview }: BoardProps) {
  const panels = cubePanels(state.geo, state.selected);
  const titles: Record<string, string> = { xy: 'rows y · columns x', zy: 'rows y · columns z', xz: 'rows z · columns x' };
  return (
    <div className="cube-board">
      {panels.map((spec) => (
        <div key={spec.key} className={`plane plane-${spec.key}`}>
          <PanelHead state={state} spec={spec} subtitle={titles[spec.key]!} active={active === spec.key} onActivate={onActivate} />
          <Glow state={state} spec={spec}>
            <Panel spec={spec} state={state} active={active === spec.key} onPick={onPick} />
          </Glow>
        </div>
      ))}
      <div className="plane plane-overview">{overview}</div>
    </div>
  );
});

export const SurfaceBoard = memo(function SurfaceBoard({ state, active, onPick, onActivate, overview }: BoardProps) {
  const panels = netPanels(state.geo);
  return (
    <div className="surface-board">
      {panels.map((spec) => (
        <div key={spec.key} className="face" style={{ gridColumn: spec.col + 1, gridRow: spec.row + 1 }}>
          <PanelHead state={state} spec={spec} subtitle={spec.name} active={active === spec.key} onActivate={onActivate} />
          <Glow state={state} spec={spec}>
            <Panel spec={spec} state={state} active={active === spec.key} onPick={onPick} />
          </Glow>
        </div>
      ))}
      <div className="face face-overview">{overview}</div>
    </div>
  );
});

/**
 * The cube's fourth corner: the 3D overview, for finding where to go, or the selected cell's
 * sub-cube close up, for working out the move once there.
 */
export function CubeCorner({
  view,
  onView,
  overview,
  subcube,
}: {
  view: 'overview' | 'subcube';
  onView: (view: 'overview' | 'subcube') => void;
  overview: ReactNode;
  subcube: ReactNode;
}) {
  return (
    <div className="corner">
      <div className="corner-tabs" role="tablist" aria-label="The fourth corner">
        <button type="button" role="tab" aria-selected={view === 'overview'} className={view === 'overview' ? 'on' : ''} onClick={() => onView('overview')}>
          3D cube
        </button>
        <button type="button" role="tab" aria-selected={view === 'subcube'} className={view === 'subcube' ? 'on' : ''} onClick={() => onView('subcube')}>
          Sub-cube <kbd>V</kbd>
        </button>
      </div>
      {/* both stay mounted, so the 3D cube keeps the angle it was turned to */}
      <div className="corner-view" hidden={view !== 'overview'}>
        {overview}
      </div>
      <div className="corner-view" hidden={view !== 'subcube'}>
        {subcube}
      </div>
    </div>
  );
}

function Glow({ state, spec, children }: { state: BoardState; spec: PanelSpec; children: ReactNode }) {
  const tone = frameTone(state.derived.slices[spec.slice]!, state.help);
  return <div className={`panel-wrap glow-${tone}`}>{children}</div>;
}

function PanelHead({
  state,
  spec,
  subtitle,
  active,
  onActivate,
}: {
  state: BoardState;
  spec: PanelSpec;
  subtitle: string;
  active: boolean;
  onActivate: (panel: string) => void;
}) {
  const slice = state.geo.slices[spec.slice]!;
  const info = state.derived.slices[spec.slice]!;
  const tier = state.help === 'off' ? null : info.tier;
  return (
    <button type="button" className={`panel-head ${active ? 'is-active' : ''}`} onClick={() => onActivate(spec.key)}>
      <span className={`axis-chip axis-${AXIS_NAMES[slice.axis]}`}>
        {AXIS_NAMES[slice.axis]} {slice.at + 1}
      </span>
      <span className="panel-sub">{subtitle}</span>
      <span className="panel-count">{info.complete ? '✓ complete' : `${info.filled}/81`}</span>
      {!info.complete && tier !== null && (
        <span className={`tier-dot tier-${tier}`} title={`Easiest move here: ${TIER_NAMES[tier]}`} />
      )}
    </button>
  );
}
