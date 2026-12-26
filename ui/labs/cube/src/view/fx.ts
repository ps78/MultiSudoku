import { useCallback, useEffect, useRef, useState } from 'react';

/**
 * The board's moments: a digit going in, the candidates it takes from its peers, a house or a slice
 * filling up, a mistake bouncing off. Each is a short-lived record that every view draws in its own
 * way — the panels with CSS animations, the 3D overview by the clock — and that goes away by itself.
 *
 * The cells an effect touches carry a delay each, which is what turns a flash into a wave: the
 * cascade spreads out from the placed cell through its 36 peers, a line lights up from the cell
 * outwards, a slice in rings.
 */

export type FxKind = 'place' | 'cascade' | 'house' | 'slice' | 'bounce' | 'unlock' | 'digit' | 'solved';

export interface Fx {
  id: number;
  kind: FxKind;
  /** `performance.now()` when it started. */
  at: number;
  cells: number[];
  /** Milliseconds after `at` that each cell's part starts, matching `cells`. */
  delays: number[];
  digit: number;
  /** The slices it is about: the one completed, or the ones a move opened up. */
  slices: number[];
}

/** How long each kind lasts once its last cell has started. */
export const FX_MS: Record<FxKind, number> = {
  place: 650,
  cascade: 700,
  house: 900,
  slice: 1600,
  bounce: 500,
  unlock: 1300,
  digit: 1800,
  solved: 6000,
};

export function fxEnd(fx: Fx): number {
  return fx.at + Math.max(0, ...fx.delays) + FX_MS[fx.kind];
}

export function useFx() {
  const [fx, setFx] = useState<Fx[]>([]);
  const next = useRef(1);

  const add = useCallback((effect: Omit<Fx, 'id' | 'at'>) => {
    const made: Fx = { ...effect, id: next.current++, at: performance.now() };
    setFx((list) => [...list, made]);
    return made;
  }, []);

  // One timer for whichever ends first, rather than one per effect.
  useEffect(() => {
    if (fx.length === 0) return;
    const soonest = Math.min(...fx.map(fxEnd));
    const timer = window.setTimeout(() => {
      const now = performance.now();
      setFx((list) => list.filter((f) => fxEnd(f) > now));
    }, Math.max(16, soonest - performance.now() + 20));
    return () => window.clearTimeout(timer);
  }, [fx]);

  return { fx, add };
}
