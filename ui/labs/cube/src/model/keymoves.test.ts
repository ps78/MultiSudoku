import { describe, expect, it } from 'vitest';
import { cellAt, geometryOf } from './geometry';
import { bit, seeded } from './digits';
import { KEY_MOVE_PASSES, makePuzzle } from './dig';
import { cellsOfSlots, findMoves, subcubeDigit, type Move } from './moves';
import { candidatesOf, filledCount, keyMoveOptions, rateKeyMoves, solve } from './solver';
import { onto, randomCube } from './solutions';
import { nextWave } from './autofill';
import { autoPlaceAll, formatValues, newGame, type Puzzle } from './game';
import { derive } from '../view/derive';

const geo = geometryOf('cube');

describe('the sub-cubes', () => {
  it('are 27 blocks of 27 cells, every cell in exactly one', () => {
    expect(geo.subcubes).toHaveLength(27);
    const seen = new Set<number>();
    for (const sc of geo.subcubes) {
      expect(sc.cells).toHaveLength(27);
      for (const c of sc.cells) {
        expect(seen.has(c)).toBe(false);
        seen.add(c);
        expect(geo.cellSubcube[c]).toBe(sc.index);
      }
    }
    expect(seen.size).toBe(729);
  });

  it('allow 36 arrangements of a digit, each three cells sharing no layer in any direction', () => {
    const sc = geo.subcubes[13]!;
    expect(new Set(sc.arrangements).size).toBe(36);
    for (const a of sc.arrangements) {
      const cells = cellsOfSlots(sc, a);
      expect(cells).toHaveLength(3);
      for (let axis = 0; axis < 3; axis++) {
        const along = new Set(cells.map((c) => geo.coords[c * 3 + axis]));
        expect(along.size).toBe(3);
      }
    }
  });

  it('hold every digit of a solution in one of the arrangements', () => {
    const solution = onto(geo, randomCube(seeded(21)));
    for (const sc of geo.subcubes)
      for (let d = 1; d <= 9; d++) {
        let mask = 0;
        sc.cells.forEach((c, slot) => {
          if (solution[c] === d) mask |= 1 << slot;
        });
        expect(sc.arrangements).toContain(mask);
      }
  });

  it('are not on the surface, which has no inside', () => {
    const surface = geometryOf('surface');
    expect(surface.subcubes).toHaveLength(0);
    expect(surface.cellSubcube.every((s) => s === -1)).toBe(true);
  });
});

describe('the sub-cube rule', () => {
  const solution = onto(geo, randomCube(seeded(8)));

  it('puts the third copy where neither of the other two copies’ layers reach', () => {
    // a sub-cube with every cell empty but two copies of one digit, the rest of the cube full
    const sc = geo.subcubes[4]!;
    const d = solution[sc.cells[0]!]!;
    const values = solution.slice();
    const copies = [...sc.cells].filter((c) => solution[c] === d);
    for (const c of sc.cells) if (c !== copies[0] && c !== copies[1]) values[c] = 0;

    const moves = findMoves(geo, values, candidatesOf(geo, values), { level: 'keymoves', passes: ['subcube'] });
    const third = moves.find((m) => m.place && m.digits[0] === d && m.subcube === sc.index);
    expect(third?.place).toEqual({ cell: copies[2], digit: d });
  });

  it('reads what is left of a digit: placed copies, open cells and surviving arrangements', () => {
    const sc = geo.subcubes[0]!;
    const values = solution.slice();
    for (const c of sc.cells) values[c] = 0;
    const d = solution[sc.cells[0]!]!;
    const s = subcubeDigit(sc, values, candidatesOf(geo, values), d);
    let answer = 0;
    sc.cells.forEach((c, slot) => {
      if (solution[c] === d) answer |= 1 << slot;
    });
    expect(s.placed).toBe(0);
    expect(s.survivors).toBeGreaterThanOrEqual(1);
    // the answer's arrangement is always one of the survivors
    expect(s.every & ~answer).toBe(0);
    expect(answer & ~s.union).toBe(0);
  });

  it('only ever offers moves the answer agrees with, all the way through a key-move cube', () => {
    const made = makePuzzle(geo, { level: 'keymoves', breadth: 'minimal', seed: 2 });
    const values = made.givens.slice();
    const struck = new Uint16Array(geo.cellCount);
    let subcube = 0;
    for (let step = 0; filledCount(values) < geo.cellCount && step < 2000; step++) {
      const cand = candidatesOf(geo, values, struck);
      const moves = findMoves(geo, values, cand, { level: 'keymoves' });
      for (const m of moves) {
        if (m.place) expect(made.solution[m.place.cell], m.technique).toBe(m.place.digit);
        for (const e of m.eliminate) expect(made.solution[e.cell], m.technique).not.toBe(e.digit);
        if (m.technique === 'Sub-cube') subcube++;
      }
      const next: Move = moves.find((m) => m.place) ?? moves[0]!;
      if (next.place) values[next.place.cell] = next.place.digit;
      for (const e of next.eliminate) struck[e.cell]! |= bit(e.digit);
    }
    expect(filledCount(values)).toBe(geo.cellCount);
    expect(subcube).toBeGreaterThan(0);
  }, 60_000);
});

describe('a key-move cube', () => {
  const made = makePuzzle(geo, { level: 'keymoves', breadth: 'minimal', seed: 2 });

  it('is proper: the singles and the sub-cube rule, guessing nothing, finish it', () => {
    expect(solve(geo, made.givens, 'keymoves', KEY_MOVE_PASSES).solved).toBe(true);
  });

  it('needs the sub-cube rule: the engine’s ten techniques alone stall on it', () => {
    expect(solve(geo, made.givens, 'intermediate').solved).toBe(false);
  });

  it('is a game of several key moves, each one move away, and nothing asked for blind', () => {
    const k = made.rating.keyMoves!;
    expect(k.keyMoves).toBeGreaterThanOrEqual(4);
    expect(k.blind).toBe(0);
    expect(k.bursts).toHaveLength(k.keyMoves);
    expect(k.opening + k.bursts.reduce((a, b) => a + b, 0)).toBe(geo.cellCount - filledCount(made.givens));
  });

  it('is the same puzzle from the same seed', () => {
    const again = makePuzzle(geo, { level: 'keymoves', breadth: 'minimal', seed: 2 });
    expect(again.givens).toEqual(made.givens);
  });

  it('lights only the moves that set the singles off again, once they have stopped', () => {
    // the board as the opening cascade leaves it
    const values = made.givens.slice();
    const struck = new Uint16Array(geo.cellCount);
    for (let wave = nextWave(derive(geo, values, struck, 'keymoves').moves); wave.length > 0; ) {
      for (const p of wave) values[p.cell] = p.digit;
      wave = nextWave(derive(geo, values, struck, 'keymoves').moves);
    }
    const lit = derive(geo, values, struck, 'keymoves', true);
    expect(lit.keys).not.toBeNull();
    expect(lit.keys!.length).toBeGreaterThan(0);
    expect(lit.keys!.length).toBeLessThan(lit.moves.length);
    const gains = keyMoveOptions(geo, values, lit.cand, lit.keys!);
    expect(gains.every((o) => o.gain > 0)).toBe(true);
  }, 30_000);
});

describe('auto-fill', () => {
  it('fills a beginner cube to its answer in waves of singles, with nothing for the player to do', () => {
    const made = makePuzzle(geo, { level: 'beginner', breadth: 'minimal', seed: 3 });
    const values = made.givens.slice();
    const struck = new Uint16Array(geo.cellCount);
    let waves = 0;
    for (let wave = nextWave(derive(geo, values, struck, 'beginner').moves); wave.length > 0; waves++) {
      expect(new Set(wave.map((p) => p.cell)).size).toBe(wave.length);
      for (const p of wave) values[p.cell] = p.digit;
      wave = nextWave(derive(geo, values, struck, 'beginner').moves);
    }
    expect(values).toEqual(made.solution);
    expect(waves).toBeGreaterThan(5);
    // and the rating agrees: no key move at all, everything in the opening cascade
    const k = rateKeyMoves(geo, made.givens)!;
    expect(k.keyMoves).toBe(0);
    expect(k.opening).toBe(geo.cellCount - filledCount(made.givens));
  }, 30_000);

  it('writes a wave in as one change, skipping filled cells and digits a peer already holds', () => {
    const solution = onto(geo, randomCube(seeded(5)));
    const a = cellAt(geo, [0, 0, 0]);
    const b = cellAt(geo, [0, 0, 1]);
    const c = cellAt(geo, [4, 4, 4]);
    const givens = solution.slice();
    for (const cell of [a, b, c]) givens[cell] = 0;
    const puzzle: Puzzle = {
      kind: 'cube',
      level: 'keymoves',
      breadth: 'minimal',
      seed: 5,
      givens: formatValues(givens),
      solution: formatValues(solution),
      rating: null,
    };
    const game = newGame(puzzle, geo.cellCount);
    // a's digit offered for b as well: b shares a line with a, so the second is a clash
    const next = autoPlaceAll(game, [{ cell: a, digit: solution[a]! }, { cell: b, digit: solution[a]! }, { cell: c, digit: solution[c]! }], 7, geo);
    expect(next.board.values[a]).toBe(solution[a]);
    expect(next.board.values[b]).toBe(0);
    expect(next.board.values[c]).toBe(solution[c]);
    expect(next.log.map((e) => e.kind)).toEqual(['auto', 'auto']);
    expect(next.history).toHaveLength(0);
  });
});
