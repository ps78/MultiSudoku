import { coordsOf, type Axis, type Geometry } from '../model/geometry';
import { SINGLE_TIERS, findMoves, type Level, type Move, type Tier } from '../model/moves';
import { candidatesOf, keyMoveOptions } from '../model/solver';

/**
 * Everything the board shows that follows from the values and the struck candidates, worked out
 * once per change rather than once per panel: the candidates, every move on offer, and from those
 * the colour each slice glows in.
 */

export type HelpLevel = 'off' | 'slices' | 'houses' | 'cells';

export interface SliceInfo {
  /** The easiest move in the slice, or null when there is none. */
  tier: Tier | null;
  /** Cells in the slice ready to fill. */
  ready: number;
  /** Moves in the slice, eliminations included. */
  moves: number;
  filled: number;
  complete: boolean;
}

export interface Derived {
  cand: Uint16Array;
  moves: Move[];
  /**
   * With the singles filling themselves, the moves that would set them off again — what the board
   * lights instead of everything. Null while singles are on offer, or when singles are the player's.
   */
  keys: Move[] | null;
  slices: SliceInfo[];
  /** Cells ready to fill anywhere. */
  ready: number;
  /** Per cell, the easiest move whose house holds it; -1 for none. */
  houseTier: Int8Array;
  /** Per cell, the easiest move that would write in it or strike from it; -1 for none. */
  targetTier: Int8Array;
}

/**
 * The moves are looked for up to the puzzle's own level. A beginner puzzle is a promise that singles
 * will do — the engine's beginner band is what can be solved with no candidates written down — so
 * its board never lights an elimination, which would send a beginner looking for a technique the
 * puzzle does not need.
 */
export function derive(geo: Geometry, values: Uint8Array, struck: Uint16Array, level: Level, keysOnly = false): Derived {
  const cand = candidatesOf(geo, values, struck);
  const moves = findMoves(geo, values, cand, { level });

  // When the singles fill themselves, lighting every elimination on offer lights every slice — a
  // stall on a key-move cube has a hundred deductions and a handful that lead anywhere. So at a
  // stall the board plays each one forward and lights only those that set the singles off again.
  // Only at a stall: in the middle of a cascade the next wave is coming anyway.
  let keys: Move[] | null = null;
  if (keysOnly && !moves.some((m) => m.place && m.tier < SINGLE_TIERS)) {
    keys = keyMoveOptions(geo, values, cand, moves)
      .filter((o) => o.gain > 0)
      .map((o) => o.move);
  }
  const lit = keys && keys.length > 0 ? keys : moves;

  const slices: SliceInfo[] = geo.slices.map((s) => {
    let filled = 0;
    for (const c of s.cells) if (values[c]) filled++;
    return { tier: null, ready: 0, moves: 0, filled, complete: filled === s.cells.length };
  });

  const houseTier = new Int8Array(geo.cellCount).fill(-1);
  const targetTier = new Int8Array(geo.cellCount).fill(-1);
  const lower = (arr: Int8Array, cell: number, tier: Tier) => {
    if (arr[cell]! < 0 || tier < arr[cell]!) arr[cell] = tier;
  };

  const readyIn = geo.slices.map(() => new Set<number>());
  const readyAll = new Set<number>();
  for (const m of lit) {
    for (const s of m.slices) {
      const info = slices[s]!;
      info.moves++;
      if (info.tier === null || m.tier < info.tier) info.tier = m.tier;
      if (m.place) readyIn[s]!.add(m.place.cell);
    }
    if (m.place) {
      readyAll.add(m.place.cell);
      lower(targetTier, m.place.cell, m.tier);
    }
    for (const e of m.eliminate) lower(targetTier, e.cell, m.tier);
    for (const h of m.houses) for (const c of geo.houses[h]!.cells) lower(houseTier, c, m.tier);
    if (m.houses.length === 0) for (const c of m.cells) lower(houseTier, c, m.tier);
  }
  slices.forEach((info, i) => (info.ready = readyIn[i]!.size));

  return { cand, moves, keys, slices, ready: readyAll.size, houseTier, targetTier };
}

/** The colour of the easiest move that would write this digit in this cell, or null. */
export function tierOfPlacement(moves: readonly Move[], cell: number, digit: number): Tier | null {
  let best: Tier | null = null;
  for (const m of moves) {
    if (m.place?.cell === cell && m.place.digit === digit && (best === null || m.tier < best)) best = m.tier;
  }
  return best;
}

/** The single move a hint shows: the easiest, and among equals the one nearest the selected cell. */
export function pickHint(geo: Geometry, moves: readonly Move[], selected: number): Move | null {
  if (moves.length === 0) return null;
  const [sx, sy, sz] = coordsOf(geo, selected);
  const distance = (m: Move) => {
    const c = m.place?.cell ?? m.eliminate[0]?.cell ?? m.cells[0]!;
    const [x, y, z] = coordsOf(geo, c);
    return Math.abs(x - sx) + Math.abs(y - sy) + Math.abs(z - sz);
  };
  return [...moves].sort((a, b) => a.tier - b.tier || distance(a) - distance(b))[0]!;
}

/**
 * The hint when the singles fill themselves: a move that sets the board going again, the easiest
 * such and the nearest among equals. Only when no one move sets anything off does it fall back to
 * the plain hint, which is then an honest blind strike. Plays each candidate move forward to find
 * out, which is a few dozen milliseconds on a cube: once a stall, not once a render.
 */
export function pickKeyMove(geo: Geometry, values: Uint8Array, derived: Derived, selected: number): Move | null {
  const keys = derived.keys ?? keyMoveOptions(geo, values, derived.cand, derived.moves).filter((o) => o.gain > 0).map((o) => o.move);
  return pickHint(geo, keys.length > 0 ? keys : derived.moves, selected);
}

/** What the board lights: the key moves when it has worked them out, otherwise every move. */
export function litMoves(derived: Derived): readonly Move[] {
  return derived.keys && derived.keys.length > 0 ? derived.keys : derived.moves;
}

export interface Focus {
  /** Per cell, the axis of the selected cell's line it lies on, or -1. */
  lineOf: Int8Array;
  /** Per cell, 1 when it is one of the selected cell's peers. */
  peer: Uint8Array;
}

/** The selected cell's lines and peers, which every panel tints. */
export function focusOf(geo: Geometry, selected: number): Focus {
  const lineOf = new Int8Array(geo.cellCount).fill(-1);
  const peer = new Uint8Array(geo.cellCount);
  for (const c of geo.peers[selected]!) peer[c] = 1;
  for (const h of geo.cellHouses[selected]!) {
    const house = geo.houses[h]!;
    if (house.kind !== 'line') continue;
    for (const c of house.cells) lineOf[c] = house.axis as Axis;
  }
  return { lineOf, peer };
}
