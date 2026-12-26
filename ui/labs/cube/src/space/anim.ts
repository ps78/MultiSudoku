import type { Geometry } from '../model/geometry';

/**
 * What has just happened on the board, by the clock, for the 3D views to draw as it fades.
 *
 * Kept as a diff of successive boards rather than as events the game raises, so that everything
 * that changes the board — a move, a wave of singles, an undo — is seen the same way: a digit that
 * went in pops, a candidate that went out shrinks away. In a view that shows one digit, that is how
 * a cascade is seen at all: the shown digit's copies arrive and its candidates evaporate, wave after
 * wave, while the other eight digits fill in out of sight.
 *
 * An undo only ever gives back, so it draws nothing.
 */

export const POP_MS = 560;
export const LOST_MS = 460;
export const PULSE_MS = 760;
export const COMPLETE_MS = 1500;
export const BURST_MS = 5200;

export type PulseTone = 'bad' | 'accent' | 'gold';

export interface Pulse {
  cell: number;
  at: number;
  tone: PulseTone;
}

export interface Anim {
  /** Per cell, when its value went in; 0 for not lately. */
  placedAt: Float64Array;
  /** Per cell, when it last lost candidates, and which. */
  lostAt: Float64Array;
  lostBits: Uint16Array;
  /** Per sub-cube, when its last cell went in. */
  completedAt: Float64Array;
  pulses: Pulse[];
  /** When the finale threw the cube apart; 0 for not. */
  burstAt: number;
  /** Bumped on every change, so a view knows to draw. */
  version: number;
  last: { values: Uint8Array; cand: Uint16Array } | null;
}

export function newAnim(geo: Geometry): Anim {
  return {
    placedAt: new Float64Array(geo.cellCount),
    lostAt: new Float64Array(geo.cellCount),
    lostBits: new Uint16Array(geo.cellCount),
    completedAt: new Float64Array(geo.subcubes.length),
    pulses: [],
    burstAt: 0,
    version: 0,
    last: null,
  };
}

/**
 * Notes what changed between the board last seen and this one. The first board after `reset` is a
 * starting point and draws nothing: a game opened or begun has nothing that "just" happened.
 */
export function track(anim: Anim, geo: Geometry, values: Uint8Array, cand: Uint16Array, now: number): void {
  const last = anim.last;
  anim.last = { values, cand };
  if (!last || last.values.length !== values.length) return;
  if (last.values === values && last.cand === cand) return;

  const touched = new Set<number>();
  for (let c = 0; c < values.length; c++) {
    if (values[c] && !last.values[c]) {
      anim.placedAt[c] = now;
      const sc = geo.cellSubcube[c]!;
      if (sc >= 0) touched.add(sc);
    }
    const lost = last.cand[c]! & ~cand[c]!;
    if (lost) {
      anim.lostAt[c] = now;
      anim.lostBits[c] = lost;
    }
  }
  for (const sc of touched) {
    if (geo.subcubes[sc]!.cells.every((c) => values[c])) anim.completedAt[sc] = now;
  }
  anim.version++;
}

/** Forgets everything: a new game, or one loaded, starts with nothing in flight. */
export function reset(anim: Anim): void {
  anim.placedAt.fill(0);
  anim.lostAt.fill(0);
  anim.lostBits.fill(0);
  anim.completedAt.fill(0);
  anim.pulses = [];
  anim.burstAt = 0;
  anim.last = null;
  anim.version++;
}

export function pulse(anim: Anim, cell: number, tone: PulseTone, now: number): void {
  anim.pulses = [...anim.pulses.filter((p) => now - p.at < PULSE_MS), { cell, at: now, tone }];
  anim.version++;
}

/** How far the finale has thrown the cube apart, 0 to about 1. */
export function burstAmount(anim: Anim, now: number): number {
  if (!anim.burstAt) return 0;
  const t = (now - anim.burstAt) / BURST_MS;
  if (t <= 0 || t >= 1) return 0;
  return Math.sin(Math.PI * Math.min(1, t * 1.4)) * (1 - t * 0.3);
}
