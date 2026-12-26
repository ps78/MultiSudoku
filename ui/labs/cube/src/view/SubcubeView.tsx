import { memo } from 'react';
import { AXIS_NAMES, B, cellAt, sliceAxes, slotOf, type Axis, type Geometry } from '../model/geometry';
import { bit, count } from '../model/digits';
import { subcubeDigit, type Move } from '../model/moves';
import { litMoves, type Derived, type HelpLevel } from './derive';
import { candidateClasses } from './Panel';
import { CellLayer, type CellLook } from './CellLayer';

/**
 * The selected cell's sub-cube, close up: its 27 cells as three 3x3 layers side by side.
 *
 * The layers are stacked along the axis of the plane being worked in, and each is drawn the way
 * that plane draws it, so the middle one is the box under the selection and the other two are the
 * same box one slice either side. Laid out like that the sub-cube rule is something to see rather
 * than to remember: a digit sits once in each layer, once in each row across the three, and once
 * in each column across the three — a 3x3 Latin square spread over three boards.
 *
 * Above them, the same 27 cells drawn in three dimensions — the layers as plates stacked one over
 * another — showing one digit only: where its copies are and where it can still go. That is the
 * picture the rule is about, three rooks in a cube, and the one a player good at seeing things in
 * space gets to use. Beside it, the nine digits: how many copies are in, and — unless help is off —
 * how many of the 36 arrangements are still possible; one arrangement left is a key move. With help
 * on cells, the lensed digit's arrangements are drawn too: a ring where every one of them puts it,
 * a cross where none does.
 */

interface SubcubeViewProps {
  geo: Geometry;
  values: Uint8Array;
  givens: Uint8Array;
  derived: Derived;
  selected: number;
  /** The axis the layers are stacked along: the active plane's. */
  axis: Axis;
  lens: number;
  help: HelpLevel;
  hint: Move | null;
  onPick: (cell: number) => void;
  onLens: (digit: number) => void;
}

const GAP = 0.7;
const TOP = 0.75;

// The isometric plates: half a cell's diamond across and down, and the drop from one plate to the next.
const HW = 0.8;
const HH = 0.36;
const PLATE = 2.5;

/** The middle of the cell at layer `l`, row `r`, column `c` of the close-up, in the isometric drawing. */
function iso(l: number, r: number, c: number): [number, number] {
  return [(c - r) * HW, (c + r) * HH + l * PLATE];
}

/** Where each of the 27 slots of the close-up sits: layer by layer, then row, then column. */
const POSITIONS: readonly number[] = (() => {
  const out: number[] = [];
  for (let l = 0; l < B; l++) for (let r = 0; r < B; r++) for (let c = 0; c < B; c++) out.push(l * (B + GAP) + c, TOP + r);
  return out;
})();

function SubcubeViewImpl({ geo, values, givens, derived, selected, axis, lens, help, hint, onPick, onLens }: SubcubeViewProps) {
  const index = geo.cellSubcube[selected]!;
  const sc = geo.subcubes[index];
  if (!sc) return null;

  const [rowAxis, colAxis] = sliceAxes(axis);
  const base = sc.at.map((b) => b * B);
  const selectedAt = [geo.coords[selected * 3]!, geo.coords[selected * 3 + 1]!, geo.coords[selected * 3 + 2]!];
  const here = litMoves(derived).filter((m) => m.subcube === index);
  const lensed = lens ? subcubeDigit(sc, values, derived.cand, lens) : null;
  const marks = help === 'cells' && lensed;
  const hinted = hint?.subcube === index ? hint : null;

  const range = (a: Axis) => `${AXIS_NAMES[a]} ${base[a]! + 1}–${base[a]! + B}`;

  const looks: CellLook[] = [];
  const dots: { l: number; r: number; c: number; cell: number; v: number; can: boolean; every: boolean; none: boolean }[] = [];
  for (let l = 0; l < B; l++)
    for (let r = 0; r < B; r++)
      for (let c = 0; c < B; c++) {
        const p = [0, 0, 0];
        p[axis] = base[axis]! + l;
        p[rowAxis] = base[rowAxis]! + r;
        p[colAxis] = base[colAxis]! + c;
        const cell = cellAt(geo, p);
        const slot = slotOf(p[0]! - base[0]!, p[1]! - base[1]!, p[2]! - base[2]!);
        const v = values[cell]!;
        let cls = 'cell';
        if (givens[cell]) cls += ' given';
        else if (v) cls += ' entered';
        if (cell === selected) cls += ' sel';
        cls += v ? ` v${v}` : candidateClasses(derived.cand[cell]!);
        const every = !!marks && (lensed.every & lensed.open & (1 << slot)) !== 0;
        const none = !!marks && (lensed.open & ~lensed.union & (1 << slot)) !== 0;
        if (every) cls += ' arr-every';
        if (none) cls += ' arr-none';
        dots.push({ l, r, c, cell, v, can: !v && lens > 0 && (derived.cand[cell]! & bit(lens)) !== 0, every, none });
        if (hinted?.cells.includes(cell)) cls += ` hint-cell hint-t${hinted.tier}`;
        if (hinted?.place?.cell === cell) cls += ' hint-target';
        looks.push({
          cell,
          cls,
          v,
          // a close-up is for working the move out, so its candidates always show
          cand: v ? 0 : derived.cand[cell]!,
          struck: 0,
          strike: hinted?.eliminate.filter((e) => e.cell === cell).reduce((m, e) => m | bit(e.digit), 0) ?? 0,
          ghost: hinted?.place?.cell === cell ? hinted.place.digit : 0,
        });
      }

  const width = B * B + 2 * GAP;
  return (
    <div className="subcube">
      <div className="subcube-head">
        <strong>Sub-cube</strong>
        <span>
          {range(0)} · {range(1)} · {range(2)}
        </span>
        {help !== 'off' && here.length > 0 && <span className="tier-dot tier-5" title="The sub-cube rule has a move here" />}
      </div>
      <div className="subcube-top">
        <svg className="subcube-iso" viewBox="-3.9 -0.75 6.7 7.9" aria-label={lens ? `Where ${lens} is and can go in this sub-cube` : 'This sub-cube in three dimensions'}>
          {[0, 1, 2].map((l) => {
            const corner = (r: number, c: number) => iso(l, r, c).join(' ');
            const lines = [0.5, 1.5].flatMap((t) => [`M${corner(t, -0.5)} L${corner(t, 2.5)}`, `M${corner(-0.5, t)} L${corner(2.5, t)}`]);
            const at = base[axis]! + l;
            const [lx, ly] = iso(l, 2.5, -0.5);
            return (
              <g key={l}>
                <path className="iso-plate" d={`M${corner(-0.5, -0.5)} L${corner(-0.5, 2.5)} L${corner(2.5, 2.5)} L${corner(2.5, -0.5)} Z`} />
                <path className="iso-grid" d={lines.join(' ')} />
                <text className={`iso-layer ${at === selectedAt[axis] ? 'is-here' : ''}`} x={lx - 0.2} y={ly + 0.1}>
                  {AXIS_NAMES[axis]} {at + 1}
                </text>
              </g>
            );
          })}
          {/* the four upright edges, so the plates read as one block pulled apart */}
          <path
            className="iso-edge"
            d={(
              [
                [-0.5, -0.5],
                [-0.5, 2.5],
                [2.5, 2.5],
                [2.5, -0.5],
              ] as const
            )
              .map(([r, c]) => `M${iso(0, r, c).join(' ')} L${iso(2, r, c).join(' ')}`)
              .join(' ')}
          />
          {dots.map(({ l, r, c, cell, v, can, every, none }) => {
            const [x, y] = iso(l, r, c);
            const lensedHere = lens > 0 && v === lens;
            return (
              <g
                key={cell}
                className="iso-cell"
                onPointerDown={(e) => {
                  e.preventDefault();
                  onPick(cell);
                }}
              >
                <circle className="iso-hit" cx={x} cy={y} r={0.42} />
                {v ? (
                  <circle
                    className={`iso-dot ${lensedHere ? 'is-lensed' : ''}`}
                    cx={x}
                    cy={y}
                    r={lensedHere ? 0.34 : 0.22}
                    style={{ fill: `var(--symbol-${v})`, opacity: lens && !lensedHere ? 0.22 : 1 }}
                  />
                ) : can ? (
                  <circle className="iso-can" cx={x} cy={y} r={0.2} style={{ stroke: `var(--symbol-${lens})` }} />
                ) : (
                  <circle className="iso-empty" cx={x} cy={y} r={0.05} />
                )}
                {every && <circle className="iso-every" cx={x} cy={y} r={0.4} />}
                {none && <path className="iso-none" d={`M${x - 0.18} ${y - 0.18} L${x + 0.18} ${y + 0.18} M${x + 0.18} ${y - 0.18} L${x - 0.18} ${y + 0.18}`} />}
                {cell === selected && <circle className="iso-sel" cx={x} cy={y} r={0.46} />}
              </g>
            );
          })}
        </svg>
        <div className="subcube-side">
          <div className="subcube-digits" role="group" aria-label="Digits in this sub-cube">
            {[1, 2, 3, 4, 5, 6, 7, 8, 9].map((d) => {
              const s = subcubeDigit(sc, values, derived.cand, d);
              const placed = count(s.placed);
              const move = help !== 'off' && here.some((m) => m.digits[0] === d);
              return (
                <button
                  key={d}
                  type="button"
                  className={`subcube-digit ${lens === d ? 'on' : ''} ${placed === B ? 'done' : ''} ${move ? 'move' : ''}`}
                  style={{ ['--digit' as string]: `var(--symbol-${d})` }}
                  aria-pressed={lens === d}
                  title={`${d}: ${placed} of 3 in${help !== 'off' && placed < B ? `, ${s.survivors} of 36 arrangements left` : ''}`}
                  onClick={() => onLens(lens === d ? 0 : d)}
                >
                  <span className="sd-digit">{d}</span>
                  <span className="sd-copies" aria-hidden="true">
                    {[0, 1, 2].map((k) => (
                      <i key={k} className={k < placed ? 'in' : ''} />
                    ))}
                  </span>
                  {help !== 'off' && placed < B && <span className="sd-ways">{s.survivors}</span>}
                </button>
              );
            })}
          </div>
          <p className="subcube-rule">
            {lensed
              ? `${lens}: ${count(lensed.placed)} of 3 in${help !== 'off' && count(lensed.placed) < B ? ` · ${lensed.survivors} way${lensed.survivors === 1 ? '' : 's'} left to place the rest` : ''}`
              : 'Each digit sits here three times: once in every layer along each axis. Pick one to see where it can go.'}
          </p>
        </div>
      </div>
      <svg className="panel subcube-board" viewBox={`-0.15 -0.05 ${width + 0.3} ${TOP + B + 0.2}`} role="grid" aria-label="The selected cell's sub-cube">
        {[0, 1, 2].map((l) => {
          const at = base[axis]! + l;
          return (
            <g key={l}>
              <text className={`subcube-layer ${at === selectedAt[axis] ? 'is-here' : ''}`} x={l * (B + GAP) + B / 2} y={0.42}>
                {AXIS_NAMES[axis]} {at + 1}
              </text>
              <rect className="subcube-frame" x={l * (B + GAP)} y={TOP} width={B} height={B} />
            </g>
          );
        })}
        <CellLayer looks={looks} positions={POSITIONS} onPick={onPick} />
      </svg>
    </div>
  );
}

export const SubcubeView = memo(SubcubeViewImpl);
