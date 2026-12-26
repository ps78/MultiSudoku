import { memo, useLayoutEffect, useRef } from 'react';
import { bit } from '../model/digits';

/**
 * A layer of board cells, kept as SVG nodes by hand rather than as React elements.
 *
 * Measured in the lab before this existed: a click on the board cost 0.2 s on a fast desktop and
 * 1.5 s with the CPU slowed four times, and most of it was React's development build *creating
 * element objects* — one per cell per panel per render, 243 for the three planes, each with an
 * owner stack and a performance-track entry — even for the cells that memoisation then left alone.
 * The lab only ever runs under the development server, so that was the cost of every move. Here the
 * nodes are made once and each render only writes what changed: a class, a digit, a candidate shown
 * or hidden. React still owns the layer's `<g>`; it just never has children to reconcile.
 *
 * The rest of the board stays ordinary React: the frame, the grid lines, the effects. Only the part
 * that is hundreds of near-identical nodes redrawn on every beat is done like this — the same
 * reasoning that made the 3D overview a canvas.
 */

/** Everything one cell shows. */
export interface CellLook {
  cell: number;
  /** Its class: role, selection, help tints, the lens hooks (`v5`, `k3`). */
  cls: string;
  v: number;
  /** Candidates to draw. */
  cand: number;
  /** Candidates struck by hand, drawn as struck. */
  struck: number;
  /** Candidates a hint is about to strike. */
  strike: number;
  /** A hint's digit, drawn faintly where it would go. */
  ghost: number;
}

interface CellLayerProps {
  /** One look per slot; the slot's place is `positions[2i]`, `positions[2i + 1]`. */
  looks: readonly CellLook[];
  positions: readonly number[];
  onPick: (cell: number) => void;
}

const SVG = 'http://www.w3.org/2000/svg';

interface Slot {
  g: SVGGElement;
  value: SVGTextElement;
  cands: SVGGElement;
  /** Candidate digits by digit, made the first time each is shown: most cells never show any. */
  digits: (SVGTextElement | null)[];
  last: CellLook | null;
}

function CellLayerImpl({ looks, positions, onPick }: CellLayerProps) {
  const ref = useRef<SVGGElement>(null);
  const slots = useRef<Slot[]>([]);
  const pick = useRef(onPick);
  pick.current = onPick;

  useLayoutEffect(() => {
    const layer = ref.current;
    if (!layer) return;
    const list = slots.current;

    // as many slots as looks: made once, kept for good
    while (list.length < looks.length) {
      const i = list.length;
      const g = document.createElementNS(SVG, 'g');
      g.setAttribute('transform', `translate(${positions[2 * i] ?? 0} ${positions[2 * i + 1] ?? 0})`);
      const bg = document.createElementNS(SVG, 'rect');
      bg.setAttribute('class', 'bg lensable');
      bg.setAttribute('width', '1');
      bg.setAttribute('height', '1');
      const value = document.createElementNS(SVG, 'text');
      value.setAttribute('x', '0.5');
      value.setAttribute('y', '0.53');
      const cands = document.createElementNS(SVG, 'g');
      cands.setAttribute('class', 'lensable');
      g.append(bg, value, cands);
      layer.appendChild(g);
      list.push({ g, value, cands, digits: [null, null, null, null, null, null, null, null, null], last: null });
    }

    looks.forEach((look, i) => {
      const slot = list[i]!;
      const was = slot.last;
      if (was === look) return;
      if (!was || was.cls !== look.cls) slot.g.setAttribute('class', look.cls);
      if (!was || was.cell !== look.cell) slot.g.setAttribute('data-cell', String(look.cell));
      if (!was || was.v !== look.v || was.ghost !== look.ghost) {
        const shown = look.v || look.ghost;
        slot.value.textContent = shown ? String(shown) : '';
        slot.value.setAttribute('class', look.v ? 'v lensable' : 'v ghost');
        slot.value.style.display = shown ? '' : 'none';
      }
      if (!was || was.cand !== look.cand || was.struck !== look.struck || was.strike !== look.strike || was.v !== look.v || was.ghost !== look.ghost) {
        const quiet = look.v !== 0 || look.ghost !== 0;
        for (let d = 1; d <= 9; d++) {
          const b = bit(d);
          const toStrike = (look.strike & b) !== 0;
          const struck = (look.struck & b) !== 0;
          const show = !quiet && ((look.cand & b) !== 0 || struck || toStrike);
          let t = slot.digits[d - 1]!;
          if (!t) {
            if (!show) continue;
            t = document.createElementNS(SVG, 'text');
            t.setAttribute('x', String(((d - 1) % 3 + 0.5) / 3));
            t.setAttribute('y', String((Math.floor((d - 1) / 3) + 0.5) / 3 + 0.01));
            t.textContent = String(d);
            slot.cands.appendChild(t);
            slot.digits[d - 1] = t;
          }
          t.style.display = show ? '' : 'none';
          if (show) t.setAttribute('class', `${toStrike ? 'cand to-strike' : struck ? 'cand struck' : 'cand'} d${d}`);
        }
      }
      slot.last = look;
    });
  });

  return (
    <g
      ref={ref}
      onPointerDown={(e) => {
        const g = (e.target as Element).closest('[data-cell]');
        if (!g) return;
        e.preventDefault();
        pick.current(Number(g.getAttribute('data-cell')));
      }}
    />
  );
}

export const CellLayer = memo(CellLayerImpl);

/** Slot `i` at column `i % 9`, row `i / 9`: a flat panel. */
export const PANEL_POSITIONS: readonly number[] = Array.from({ length: 162 }, (_, k) => (k % 2 === 0 ? (k / 2) % 9 : Math.floor(k / 2 / 9)));
