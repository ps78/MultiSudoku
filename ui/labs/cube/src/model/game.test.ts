import { describe, expect, it } from 'vitest';
import { cellAt, geometryOf } from './geometry';
import { completedBy, erase, formatValues, isSolved, newGame, place, remaining, toggleStrike, undo, type Puzzle } from './game';
import { onto, randomCube } from './solutions';
import { seeded } from './digits';

const geo = geometryOf('cube');
const solution = onto(geo, randomCube(seeded(3)));

/** A puzzle with a handful of holes: the cells of one line and one more. */
function puzzleWithHoles(holes: number[]): Puzzle {
  const givens = solution.slice();
  for (const c of holes) givens[c] = 0;
  return {
    kind: 'cube',
    level: 'beginner',
    breadth: 'minimal',
    seed: 3,
    givens: formatValues(givens),
    solution: formatValues(solution),
    rating: null,
  };
}

describe('a game', () => {
  const a = cellAt(geo, [0, 0, 0]);
  const b = cellAt(geo, [1, 0, 0]);
  const start = () => newGame(puzzleWithHoles([a, b]), geo.cellCount);

  it('bounces a wrong digit, counts it, and leaves the board alone', () => {
    const wrong = (solution[a]! % 9) + 1;
    const { game, outcome } = place(start(), a, wrong, 'bounce', { t: 10 });
    expect(outcome).toBe('bounced');
    expect(game.mistakes).toBe(1);
    expect(game.board.values[a]).toBe(0);
    expect(game.history).toHaveLength(0);
  });

  it('lets a wrong digit stand when mistakes are allowed', () => {
    const wrong = (solution[a]! % 9) + 1;
    const { game, outcome } = place(start(), a, wrong, 'allow', { t: 10 });
    expect(outcome).toBe('placed');
    expect(game.board.values[a]).toBe(wrong);
  });

  it('refuses to strike out the answer on bounce, as the same mistake one step removed', () => {
    const { outcome, game } = toggleStrike(start(), a, solution[a]!, 'bounce', 0);
    expect(outcome).toBe('bounced');
    expect(game.board.struck[a]).toBe(0);
  });

  it('never writes over a clue', () => {
    const clue = cellAt(geo, [5, 5, 5]);
    expect(place(start(), clue, 1, 'allow', { t: 0 }).outcome).toBe('nothing');
    expect(erase(start(), clue, 0).outcome).toBe('nothing');
  });

  it('undoes values and struck candidates together', () => {
    let game = start();
    const other = (solution[a]! % 9) + 1;
    game = toggleStrike(game, a, other, 'bounce', 1).game;
    game = place(game, a, solution[a]!, 'bounce', { t: 2 }).game;
    expect(game.board.struck[a]).toBe(0);

    game = undo(game, 3);
    expect(game.board.values[a]).toBe(0);
    expect(game.board.struck[a]).toBe(1 << (other - 1));
    game = undo(game, 4);
    expect(game.board.struck[a]).toBe(0);
  });

  it('is solved when the last hole is filled with the answer', () => {
    let game = start();
    game = place(game, a, solution[a]!, 'bounce', { t: 0 }).game;
    expect(isSolved(game)).toBe(false);
    game = place(game, b, solution[b]!, 'bounce', { t: 0 }).game;
    expect(isSolved(game)).toBe(true);
  });

  it('says which houses and slices a placement completed', () => {
    let game = start();
    game = place(game, a, solution[a]!, 'bounce', { t: 0 }).game;
    // b is still open, and shares with a the line along x and the boxes of slices z 1 and y 1
    const first = completedBy(geo, game.board.values, game.solution, a);
    expect(first.houses).toHaveLength(3);
    expect(first.slices).toHaveLength(1);

    game = place(game, b, solution[b]!, 'bounce', { t: 0 }).game;
    const last = completedBy(geo, game.board.values, game.solution, b);
    expect(last.houses).toHaveLength(6);
    expect(last.slices).toHaveLength(3);
    expect(last.digit).toBe(remaining(game.board.values, game.solution, solution[b]!) === 0 ? solution[b] : null);
  });
});

describe('a chain reaction', () => {
  it('fills every house a move leaves with one hole, and the ones those leave, and nothing else', async () => {
    const { chainFrom } = await import('./chain');
    // a and b share a line along x, b and d a line along y; c is somewhere else entirely
    const a = cellAt(geo, [0, 0, 0]);
    const b = cellAt(geo, [1, 0, 0]);
    const d = cellAt(geo, [1, 1, 0]);
    const c = cellAt(geo, [4, 4, 4]);
    const values = solution.slice();
    for (const cell of [b, d, c]) values[cell] = 0;

    // a goes in: its line is down to b, and b's line is then down to d
    const links = chainFrom(geo, values, a);
    expect(links).toEqual([
      { cell: b, digit: solution[b] },
      { cell: d, digit: solution[d] },
    ]);
  });

  it('is part of the move that set it off: Undo takes it back with that move', async () => {
    const { autoPlace } = await import('./game');
    const a = cellAt(geo, [0, 0, 0]);
    const b = cellAt(geo, [1, 0, 0]);
    let game = newGame(puzzleWithHoles([a, b]), geo.cellCount);
    game = place(game, a, solution[a]!, 'bounce', { t: 0 }).game;
    game = autoPlace(game, b, solution[b]!, 1);
    expect(isSolved(game)).toBe(true);
    expect(game.log.map((e) => e.kind)).toEqual(['place', 'auto']);
    game = undo(game, 2);
    expect(game.board.values[a]).toBe(0);
    expect(game.board.values[b]).toBe(0);
  });
});
