import type { Kind } from './model/geometry';
import type { Breadth } from './model/dig';
import type { Level } from './model/moves';

/**
 * A puzzle named in the address, for demos and screenshots:
 * `?make=cube&level=beginner&breadth=gentle&seed=7&fill=300` makes exactly that puzzle on the start
 * screen without being asked, and plays the first `fill` moves of its solve, so a board halfway
 * through can be shown — or a seed somebody had trouble with can be handed round.
 */
export interface Demo {
  kind: Kind;
  level: Level;
  breadth: Breadth;
  seed: number;
  fill: number;
}

export function demoFromUrl(search = typeof location === 'undefined' ? '' : location.search): Demo | null {
  const q = new URLSearchParams(search);
  const kind = q.get('make');
  if (kind !== 'cube' && kind !== 'surface') return null;
  const level = (['intermediate', 'keymoves'] as const).find((l) => l === q.get('level')) ?? 'beginner';
  const breadth = (['minimal', 'gentle', 'roomy'] as const).find((b) => b === q.get('breadth')) ?? 'gentle';
  const seed = Number(q.get('seed'));
  const fill = Number(q.get('fill'));
  return {
    kind,
    level,
    breadth,
    seed: Number.isFinite(seed) && seed > 0 ? Math.floor(seed) : 1,
    fill: Number.isFinite(fill) && fill > 0 ? Math.floor(fill) : 0,
  };
}
