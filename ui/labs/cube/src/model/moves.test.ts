import { describe, expect, it } from 'vitest';
import { cellAt, geometryOf, type Geometry } from './geometry';
import { makePuzzle } from './dig';
import { candidatesOf, countSolutions, filledCount, solve, walk } from './solver';
import { findMoves, TECHNIQUES, type Move } from './moves';
import { onto, randomCube } from './solutions';
import { seeded } from './digits';

/**
 * Every move the board can light must be true of the answer: a placement puts in the solution's
 * digit, an elimination never strikes it. The net `TestForInconsistencies` is in the engine, cast
 * over the positions a real solve passes through rather than over hand-made ones.
 */
function assertSound(moves: readonly Move[], solution: Uint8Array) {
  for (const m of moves) {
    if (m.place) expect(solution[m.place.cell], m.technique).toBe(m.place.digit);
    for (const e of m.eliminate) expect(solution[e.cell], m.technique).not.toBe(e.digit);
  }
}

function soundAlongTheSolve(geo: Geometry, givens: Uint8Array, solution: Uint8Array, every: number) {
  const values = givens.slice();
  const struck = new Uint16Array(geo.cellCount);
  const seen = new Set<string>();
  for (let step = 0; filledCount(values) < geo.cellCount; step++) {
    const cand = candidatesOf(geo, values, struck);
    // everything on offer every so often, the cheapest group in between to move on
    const all = step % every === 0;
    const moves = findMoves(geo, values, cand, { level: 'intermediate', cheapestOnly: !all });
    assertSound(moves, solution);
    for (const m of moves) seen.add(m.technique);

    const cheapest = moves.reduce((a, b) => (TECHNIQUES[b.technique].score < TECHNIQUES[a.technique].score ? b : a));
    if (cheapest.place) values[cheapest.place.cell] = cheapest.place.digit;
    for (const e of cheapest.eliminate) struck[e.cell]! |= 1 << (e.digit - 1);
  }
  return seen;
}

describe('the move finder', () => {
  it('only ever offers moves the answer agrees with, on the surface', () => {
    const geo = geometryOf('surface');
    const made = makePuzzle(geo, { level: 'intermediate', breadth: 'minimal', seed: 11 });
    const seen = soundAlongTheSolve(geo, made.givens, made.solution, 1);
    expect(seen).toContain('Block-line interaction');
  });

  it('only ever offers moves the answer agrees with, on the cube', () => {
    const geo = geometryOf('cube');
    const made = makePuzzle(geo, { level: 'intermediate', breadth: 'minimal', seed: 5 });
    soundAlongTheSolve(geo, made.givens, made.solution, 10);
  }, 30_000);

  it('calls a house with one hole a full house, and nothing else', () => {
    const geo = geometryOf('cube');
    const values = onto(geo, randomCube(seeded(1)));
    const solution = values.slice();
    const hole = cellAt(geo, [4, 4, 4]);
    values[hole] = 0;

    const moves = findMoves(geo, values, candidatesOf(geo, values), { level: 'intermediate' });
    // six houses through the cell, each with one hole, and the cell itself down to one candidate
    expect(moves.filter((m) => m.technique === 'Full house')).toHaveLength(6);
    expect(moves.filter((m) => m.technique === 'Naked single')).toHaveLength(1);
    expect(moves.every((m) => m.place?.cell === hole && m.place.digit === solution[hole])).toBe(true);
  });

  it('lights the slices a house lies in: a box one, a line two', () => {
    const geo = geometryOf('cube');
    const values = onto(geo, randomCube(seeded(2)));
    const line = geo.houses.find((h) => h.kind === 'line')!;
    for (const c of line.cells.slice(0, 2)) values[c] = 0;

    const moves = findMoves(geo, values, candidatesOf(geo, values), { level: 'beginner' });
    const lit = moves.filter((m) => m.houses.includes(line.index));
    expect(lit.length).toBeGreaterThan(0);
    for (const m of lit) expect(m.slices).toEqual(line.slices);
  });

  it('stops at the cheapest technique when asked to', () => {
    const geo = geometryOf('surface');
    const made = makePuzzle(geo, { level: 'beginner', breadth: 'minimal', seed: 4 });
    const moves = findMoves(geo, made.givens, candidatesOf(geo, made.givens), { level: 'intermediate', cheapestOnly: true });
    expect(moves.length).toBeGreaterThan(0);
    expect(moves.every((m) => TECHNIQUES[m.technique].level === 'beginner')).toBe(true);
  });
});

describe('making a puzzle', () => {
  it('digs a surface puzzle with exactly one solution, the one it was dug from', () => {
    const geo = geometryOf('surface');
    for (const seed of [1, 2, 3]) {
      const made = makePuzzle(geo, { level: 'beginner', breadth: 'minimal', seed });
      const { count, solution } = countSolutions(geo, made.givens, 2);
      expect(count).toBe(1);
      expect(solution).toEqual(made.solution);
    }
  });

  it('digs a cube the beginner oracle finishes, and rates it beginner', () => {
    const geo = geometryOf('cube');
    const made = makePuzzle(geo, { level: 'beginner', breadth: 'minimal', seed: 9 });
    expect(solve(geo, made.givens, 'beginner').solved).toBe(true);
    expect(made.rating.level).toBe('beginner');
    // the plan measured 49-52 clues for a minimal beginner cube
    expect(filledCount(made.givens)).toBeLessThan(70);
  });

  it('keeps an intermediate puzzle out of the beginner oracle’s reach', () => {
    const geo = geometryOf('surface');
    const made = makePuzzle(geo, { level: 'intermediate', breadth: 'gentle', seed: 2 });
    expect(solve(geo, made.givens, 'beginner').solved).toBe(false);
    expect(solve(geo, made.givens, 'intermediate').solved).toBe(true);
  });

  it('makes room by handing clues back: a gentle cube never comes down to one move', () => {
    const geo = geometryOf('cube');
    const minimal = makePuzzle(geo, { level: 'beginner', breadth: 'minimal', seed: 1 });
    const gentle = makePuzzle(geo, { level: 'beginner', breadth: 'gentle', seed: 1 });

    expect(filledCount(gentle.givens)).toBeGreaterThan(filledCount(minimal.givens));
    expect(gentle.rating.forced).toBeLessThanOrEqual(minimal.rating.forced);
    const narrow = walk(geo, gentle.givens, 'beginner').steps.filter((s) => s.options < Math.min(3, s.remaining));
    expect(narrow).toHaveLength(0);
  });

  it('is the same puzzle from the same seed', () => {
    const geo = geometryOf('surface');
    const a = makePuzzle(geo, { level: 'beginner', breadth: 'gentle', seed: 77 });
    const b = makePuzzle(geo, { level: 'beginner', breadth: 'gentle', seed: 77 });
    expect(a.givens).toEqual(b.givens);
  });
});
