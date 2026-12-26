import type { Geometry } from './geometry';
import { ALL, bit, first } from './digits';

/**
 * Chain reactions: the houses a move leaves with one empty cell, filled for the player, and the
 * houses *those* leave with one, and so on.
 *
 * A full house is the one deduction nobody has to look for — the last hole in a line or a box — and
 * on the cube it is about two placements in five: the experiment's solves fire it 260 to 280 times
 * out of 650 to 700. Making the player type every one of them is the busywork the plan calls
 * tedium. Filled by the app, they become the reward instead: a good move sets off a run of them,
 * each one completing a house and lighting it, one beat apart and climbing the scale.
 *
 * Only the chain a move sets off, never every full house on the board: a hole somebody has left
 * open on purpose elsewhere is theirs.
 */

export interface Link {
  cell: number;
  digit: number;
}

/** The chain a placement in `cell` sets off on `values`, in the order it unfolds. */
export function chainFrom(geo: Geometry, values: Uint8Array, cell: number): Link[] {
  const scratch = values.slice();
  const links: Link[] = [];
  const queue = [cell];
  while (queue.length > 0) {
    const from = queue.shift()!;
    for (const h of geo.cellHouses[from]!) {
      let used = 0;
      let hole = -1;
      let holes = 0;
      for (const c of geo.houses[h]!.cells) {
        if (scratch[c]) used |= bit(scratch[c]!);
        else {
          holes++;
          hole = c;
        }
      }
      if (holes !== 1) continue;
      const digit = first(ALL & ~used);
      // Only what the board allows: on a board with a mistake left standing, a forced digit can
      // clash with a peer, and a chain is not the place to find that out. Struck candidates are
      // the player's opinion rather than the rules', and a full house overrides them.
      if (!digit || !fits(geo, scratch, hole, digit)) continue;
      scratch[hole] = digit;
      links.push({ cell: hole, digit });
      queue.push(hole);
    }
  }
  return links;
}

function fits(geo: Geometry, values: Uint8Array, cell: number, digit: number): boolean {
  for (const p of geo.peers[cell]!) if (values[p] === digit) return false;
  return true;
}
