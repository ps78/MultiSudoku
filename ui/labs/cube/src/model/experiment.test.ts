import { expect, it } from 'vitest';
import fixture from './fixtures/experiment-beginner-seed4.txt?raw';
import { geometryOf } from './geometry';
import { parseValues } from './game';
import { countSolutions, rate } from './solver';

/**
 * A cube the engine dug and rated: `dotnet bin/Release/net11.0/CubeExperiment.dll dig beginner
 * --count 1 --seed 4` in tools/cube-experiment, which printed
 *
 *   52 clues, Solved at Beginner, Cross-hatching 397, Full house 270, Hidden single 10
 *
 * Read here as a value string in the experiment's own cell order. That this solves at all is the
 * check that the two number the cells the same way; that it solves with the same techniques, as
 * often, is the check that `moves.ts` is the engine's rule and not a cousin of it.
 */
const text = fixture.trim();

it('plays a cube the engine dug: one solution, beginner, and the engine’s own counts', { timeout: 20_000 }, () => {
  const geo = geometryOf('cube');
  const givens = parseValues(text, geo.cellCount);
  expect(givens.filter((v) => v).length).toBe(52);
  expect(countSolutions(geo, givens, 2).count).toBe(1);

  const rating = rate(geo, givens, 'intermediate')!;
  expect(rating.level).toBe('beginner');
  expect(rating.counts).toEqual({ 'Cross-hatching': 397, 'Full house': 270, 'Hidden single': 10 });
});
