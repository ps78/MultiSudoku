import { SINGLE_TIERS, type CellDigit, type Move } from './moves';

/**
 * What the board fills by itself.
 *
 * - **off**: nothing; every cell is the player's.
 * - **chains**: the chain a move sets off — the houses it leaves with one hole, and the ones those
 *   leave (`chain.ts`). Full houses are two placements in five and nobody has to look for one.
 * - **singles**: every single of every kind, everywhere, in waves, until none is left. The player
 *   only makes the moves that set the board going again — the key moves. On a beginner cube that
 *   is the whole cube falling at once, which is why the key-move puzzles exist (`dig.ts`): dug so
 *   that the singles keep stalling, and each stall is one move away from the next cascade.
 */
export type AutoFill = 'off' | 'chains' | 'singles';

/**
 * The next wave of a singles auto-fill: every cell a single fills on this board right now, once
 * each. `moves` is what the board found for it, so a wave is exactly what the board was lighting.
 * A wave is all of them at once rather than one at a time because a cube's collapse is hundreds of
 * cells — one beat a cell would be minutes of watching.
 */
export function nextWave(moves: readonly Move[]): CellDigit[] {
  const seen = new Set<number>();
  const out: CellDigit[] = [];
  for (const m of moves) {
    if (!m.place || m.tier >= SINGLE_TIERS || seen.has(m.place.cell)) continue;
    seen.add(m.place.cell);
    out.push(m.place);
  }
  return out;
}

/** The beat before wave `n` of a cascade: unhurried at first, quickening as it goes. */
export function waveBeat(n: number): number {
  return Math.max(55, 190 - 14 * n);
}
