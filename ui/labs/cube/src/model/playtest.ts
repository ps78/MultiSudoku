import type { LogEvent } from './game';
import { TIER_COUNT, type Tier } from './moves';

/**
 * What the plan's C1 milestone asks a playtest to measure: time to the first placement, time per
 * placement, and where people get stuck — read off the game's log rather than watched for.
 *
 * With auto-fill on singles, placements stop being the measure: most cells are filled by the app,
 * and what the player does is find the next key move. So the record also counts those — a move of
 * the player's that the app's cascade followed — and the time between them.
 */

export interface Playtest {
  placements: number;
  /** Strikes the player made by hand, or in one go from a hint. */
  strikes: number;
  /** Cells auto-fill wrote in for the player: not placements, but help. */
  chained: number;
  /** Moves of the player's that set off a cascade. */
  keyMoves: number;
  /** Mean time between key moves, the first counted from the start. */
  meanMsPerKeyMove: number | null;
  firstPlacementMs: number | null;
  /** Mean time between placements, the first excluded. */
  meanMsPerPlacement: number | null;
  /** The longest time without a placement, and the clock reading when it ended. */
  longestWaitMs: number;
  longestWaitEndedAt: number | null;
  /** Placements by the colour of the easiest move behind them; the last is "none the board showed". */
  byTier: number[];
  mistakes: number;
  hints: number;
  undos: number;
}

const PLAYER_MOVES = new Set<LogEvent['kind']>(['place', 'strike', 'unstrike', 'erase', 'undo']);

export function summarise(log: readonly LogEvent[]): Playtest {
  const byTier = Array.from({ length: TIER_COUNT + 1 }, () => 0);
  let placements = 0;
  let strikes = 0;
  let chained = 0;
  let keyMoves = 0;
  let lastKeyAt = 0;
  let first: number | null = null;
  let previous = 0;
  let longest = 0;
  let longestAt: number | null = null;
  let mistakes = 0;
  let hints = 0;
  let undos = 0;
  // The player's last move, until it is either followed by a cascade (a key move) or by another move.
  let pending: LogEvent | null = null;

  for (const e of log) {
    if (e.kind === 'bounce') mistakes++;
    if (e.kind === 'hint') hints++;
    if (e.kind === 'undo') undos++;
    if (e.kind === 'strike') strikes++;
    if (e.kind === 'auto') {
      chained++;
      if (pending) {
        keyMoves++;
        lastKeyAt = pending.t;
        pending = null;
      }
    }
    if (PLAYER_MOVES.has(e.kind)) pending = e.kind === 'undo' || e.kind === 'erase' ? null : e;
    if (e.kind !== 'place') continue;

    placements++;
    first ??= e.t;
    const wait = e.t - previous;
    if (wait > longest) {
      longest = wait;
      longestAt = e.t;
    }
    previous = e.t;
    const tier = e.tier;
    byTier[tier === null || tier === undefined ? TIER_COUNT : (tier as Tier)]!++;
  }

  return {
    placements,
    strikes,
    chained,
    keyMoves,
    meanMsPerKeyMove: keyMoves > 0 ? lastKeyAt / keyMoves : null,
    firstPlacementMs: first,
    meanMsPerPlacement: placements > 1 && first !== null ? (previous - first) / (placements - 1) : null,
    longestWaitMs: longest,
    longestWaitEndedAt: longestAt,
    byTier,
    mistakes,
    hints,
    undos,
  };
}
