import { beforeAll, describe, expect, it } from 'vitest';
import { cellAt, coordsOf, geometryOf } from '../model/geometry';
import { bit } from '../model/digits';
import { makePuzzle } from '../model/dig';
import { candidatesOf, filledCount } from '../model/solver';
import { multiply, orbitCamera, project, type Projected } from './camera';
import { analyseStall, digitOf, keyMovesOf, pickHint, singlesWave, subcubeOf, targetOf } from './analysis';
import { newAnim, track } from './anim';
import { Scene, SPHERE_STRIDE, STYLE, buildCube, buildSubcube, pick, pickHidden, seenBy, type Palette, type SceneState } from './scene';

const geo = geometryOf('cube');

const grey = [0.5, 0.5, 0.5] as const;
const pal: Palette = {
  digits: Array.from({ length: 9 }, (_, i) => [i / 9, 0.5, 0.5] as const),
  bg: [0, 0, 0],
  text: [1, 1, 1],
  muted: grey,
  accent: [0, 0, 1],
  gold: [1, 0.8, 0],
  bad: [1, 0, 0],
  lime: [0.7, 1, 0],
  axis: [
    [1, 0, 0],
    [0, 1, 0],
    [0, 0, 1],
  ],
  line: grey,
};

/** A key-move cube with every single the clues set off filled in: the first board a player sees. */
let opening: { values: Uint8Array; struck: Uint16Array; solution: Uint8Array; givens: Uint8Array };

beforeAll(() => {
  const made = makePuzzle(geo, { level: 'keymoves', breadth: 'minimal', seed: 2 });
  const values = made.givens.slice();
  const struck = new Uint16Array(geo.cellCount);
  for (let wave = singlesWave(geo, values, candidatesOf(geo, values, struck)); wave.length > 0; ) {
    for (const { cell, digit } of wave) values[cell] = digit;
    wave = singlesWave(geo, values, candidatesOf(geo, values, struck));
  }
  opening = { values, struck, solution: made.solution, givens: made.givens };
}, 60_000);

function stateOf(values: Uint8Array, digit: number, extra: Partial<SceneState> = {}): SceneState {
  return {
    geo,
    values,
    givens: opening.givens,
    cand: candidatesOf(geo, values, opening.struck),
    digit,
    selected: cellAt(geo, [4, 4, 4]),
    help: 'subcubes',
    lit: [],
    hint: null,
    anim: newAnim(geo),
    focus: -1,
    ...extra,
  };
}

const frame = { now: 1000, hover: -1, spread: 1, pal };

describe('the camera', () => {
  it('projects the way the GPU does', () => {
    const cam = orbitCamera(0.7, 0.4, 30, 800, 600);
    const clip = multiply(cam.proj, cam.view);
    const out: Projected = { x: 0, y: 0, depth: 0, scale: 0 };
    for (const [x, y, z] of [
      [0, 0, 0],
      [3, -2, 4],
      [-5, 5, -5],
    ] as const) {
      const w = clip[3]! * x + clip[7]! * y + clip[11]! * z + clip[15]!;
      const nx = (clip[0]! * x + clip[4]! * y + clip[8]! * z + clip[12]!) / w;
      const ny = (clip[1]! * x + clip[5]! * y + clip[9]! * z + clip[13]!) / w;
      project(cam, x, y, z, out);
      expect(out.x).toBeCloseTo(((nx + 1) / 2) * 800, 3);
      expect(out.y).toBeCloseTo(((1 - ny) / 2) * 600, 3);
    }
  });

  it('looks at the centre with x to the right and y up, unturned', () => {
    const cam = orbitCamera(0, 0, 20, 400, 400);
    const p: Projected = { x: 0, y: 0, depth: 0, scale: 0 };
    expect(project(cam, 0, 0, 0, p)).toMatchObject({ x: 200, y: 200 });
    expect(project(cam, 1, 0, 0, p).x).toBeGreaterThan(200);
    expect(project(cam, 0, 1, 0, p).y).toBeLessThan(200);
    // nearer the camera is larger
    const near = project(cam, 0, 0, 5, p).scale;
    expect(near).toBeGreaterThan(project(cam, 0, 0, -5, p).scale);
  });
});

describe('the scene shows one digit', () => {
  it('as a ball for every copy, a bead for every place it can go, and a speck for the rest', () => {
    const digit = 4;
    const s = stateOf(opening.values, digit);
    const scene = new Scene();
    buildCube(scene, s, frame);
    expect(scene.spheres.count).toBe(729);

    let balls = 0;
    let beads = 0;
    for (let i = 0; i < scene.spheres.count; i++) {
      const style = scene.spheres.data[i * SPHERE_STRIDE + 8];
      if (style === STYLE.solid || style === STYLE.given) {
        if (scene.spheres.data[i * SPHERE_STRIDE + 3]! > 0.2) balls++;
      } else if (style === STYLE.ghost) beads++;
    }
    const copies = opening.values.filter((v) => v === digit).length;
    const places = [...s.cand].filter((m, c) => !opening.values[c] && m & bit(digit)).length;
    expect(balls).toBe(copies);
    expect(beads).toBe(places);
    // and only in the digit's own colour: nothing else is coloured
    const colours = new Set<string>();
    for (let i = 0; i < scene.spheres.count; i++) {
      const at = i * SPHERE_STRIDE;
      if (scene.spheres.data[at + 3]! > 0.1) colours.add(Array.from(scene.spheres.data.subarray(at + 4, at + 7)).join());
    }
    expect([...colours]).toEqual([pal.digits[digit - 1]!.map(Math.fround).join()]);
  });

  it('close up, as the selected cell’s 27', () => {
    const s = stateOf(opening.values, 2);
    const scene = new Scene();
    buildSubcube(scene, s, frame);
    expect(scene.pickCount).toBe(27);
    const own = new Set(geo.subcubes[geo.cellSubcube[s.selected]!]!.cells);
    for (let k = 0; k < scene.pickCount; k++) expect(own.has(scene.pickCell[k]!)).toBe(true);
  });

  it('picks the cell drawn under the pointer, the nearest of any in line', () => {
    const s = stateOf(opening.values, 1);
    const scene = new Scene();
    buildCube(scene, s, frame);
    const cam = orbitCamera(0.68, 0.42, 30, 900, 700);
    const p: Projected = { x: 0, y: 0, depth: 0, scale: 0 };
    for (const cell of [0, 364, 728, cellAt(geo, [8, 0, 8])]) {
      const i = cell * 3;
      project(cam, scene.where[i]!, scene.where[i + 1]!, scene.where[i + 2]!, p);
      const hit = pick(scene, cam, p.x, p.y);
      // the cell itself, or one drawn in front of it at the same spot
      const q: Projected = { x: 0, y: 0, depth: 0, scale: 0 };
      project(cam, scene.where[hit * 3]!, scene.where[hit * 3 + 1]!, scene.where[hit * 3 + 2]!, q);
      expect(q.depth).toBeLessThanOrEqual(p.depth + 1e-6);
    }
    expect(pick(scene, cam, -500, -500)).toBe(-1);
  });

  it('boxes the sub-cubes a key move is in only while help is on', () => {
    const options = analyseStall(geo, opening.values, opening.struck);
    const { moves } = keyMovesOf(options);
    const digit = digitOf(moves[0]!);
    const lit = moves.filter((m) => digitOf(m) === digit);
    const limeSegments = (help: SceneState['help']) => {
      const scene = new Scene();
      buildCube(scene, stateOf(opening.values, digit, { help, lit: help === 'off' ? [] : lit }), frame);
      let n = 0;
      const [r, g] = pal.lime.map(Math.fround);
      for (let i = 0; i < scene.segments.count; i++) if (scene.segments.data[i * 11 + 6] === r && scene.segments.data[i * 11 + 7] === g) n++;
      return n;
    };
    expect(limeSegments('off')).toBe(0);
    expect(limeSegments('subcubes')).toBe(12 * new Set(lit.map((m) => subcubeOf(geo, m))).size);
  });
});

describe('a sub-cube up close', () => {
  it('sees 189 cells: itself and the three rods of 3x3x9 through it, which is every peer of its 27', () => {
    for (const sc of geo.subcubes) {
      const mask = seenBy(geo, sc.index);
      const peers = new Set<number>(sc.cells);
      for (const c of sc.cells) for (const p of geo.peers[c]!) peers.add(p);
      expect(mask.reduce((n, v) => n + v, 0)).toBe(189);
      expect([...peers].sort((a, b) => a - b)).toEqual([...mask.keys()].filter((c) => mask[c]));
    }
  });

  it('narrows the cube to what it sees, and a click in a hidden box lands on that sub-cube', () => {
    const selected = cellAt(geo, [4, 4, 4]);
    const focus = geo.cellSubcube[selected]!;
    const scene = new Scene();
    buildCube(scene, stateOf(opening.values, 3, { selected, focus }), frame);
    expect(scene.spheres.count).toBe(189);
    expect(scene.pickCount).toBe(189);
    expect(scene.hiddenCount).toBe(540);
    for (let k = 0; k < scene.pickCount; k++) expect(seenBy(geo, focus)[scene.pickCell[k]!]).toBe(1);

    const cam = orbitCamera(0.68, 0.42, 30, 900, 700);
    const p: Projected = { x: 0, y: 0, depth: 0, scale: 0 };
    // the cube's corner sub-cube shares no rod with the middle one
    const corner = cellAt(geo, [0, 0, 0]);
    expect(seenBy(geo, focus)[corner]).toBe(0);
    const at = [...scene.hiddenCell.subarray(0, scene.hiddenCount)].indexOf(corner);
    project(cam, scene.hiddenPos[at * 3]!, scene.hiddenPos[at * 3 + 1]!, scene.hiddenPos[at * 3 + 2]!, p);
    expect(pick(scene, cam, p.x, p.y)).not.toBe(corner);
    expect(geo.subcubes[pickHidden(scene, cam, geo, p.x, p.y)]!.cells).toContain(corner);
    // off the cube is nothing at all
    expect(pickHidden(scene, cam, geo, 2, 2)).toBe(-1);
  });

  it('is nothing with no selection: every cell drawn, no ring, and an empty close-up', () => {
    const s = stateOf(opening.values, 3, { selected: -1, focus: -1 });
    const scene = new Scene();
    buildCube(scene, s, frame);
    expect(scene.spheres.count).toBe(729);
    expect(scene.hiddenCount).toBe(0);
    const accent = pal.accent.map(Math.fround).join();
    for (let i = 0; i < scene.overlays.count; i++) expect(Array.from(scene.overlays.data.subarray(i * SPHERE_STRIDE + 4, i * SPHERE_STRIDE + 7)).join()).not.toBe(accent);
    const close = new Scene();
    buildSubcube(close, s, frame);
    expect(close.pickCount).toBe(0);
  });

  it('fades cells between two focuses rather than cutting', () => {
    const selected = cellAt(geo, [4, 4, 4]);
    const scene = new Scene();
    buildCube(scene, stateOf(opening.values, 3, { selected, focus: geo.cellSubcube[selected]! }), { ...frame, focusFrom: -1, focusT: 0.5 });
    // all 729 still drawn, the leaving ones smaller and out of reach of the pointer
    expect(scene.spheres.count).toBe(729);
    expect(scene.pickCount).toBe(189);
  });
});

describe('what the board asks', () => {
  it('has no singles left once the opening cascade is over, and a key move about one digit', () => {
    expect(singlesWave(geo, opening.values, candidatesOf(geo, opening.values, opening.struck))).toEqual([]);
    const options = analyseStall(geo, opening.values, opening.struck);
    expect(options.length).toBeGreaterThan(0);
    for (const o of options) {
      expect(['Block-line interaction', 'Line-block interaction', 'Sub-cube']).toContain(o.move.technique);
      expect(o.move.digits).toHaveLength(1);
    }
    expect(keyMovesOf(options).blind).toBe(false);
  });

  it('is a game that finishes: key moves and waves of singles fill the cube, every value right', () => {
    const values = opening.values.slice();
    const struck = opening.struck.slice();
    let keyMoves = 0;
    for (let guard = 0; guard < 200 && filledCount(values) < 729; guard++) {
      const wave = singlesWave(geo, values, candidatesOf(geo, values, struck));
      if (wave.length > 0) {
        for (const { cell, digit } of wave) values[cell] = digit;
        continue;
      }
      const move = pickHint(geo, analyseStall(geo, values, struck), 1, 0)!;
      expect(move).not.toBeNull();
      if (move.place) values[move.place.cell] = move.place.digit;
      for (const e of move.eliminate) struck[e.cell]! |= bit(e.digit);
      keyMoves++;
    }
    expect(filledCount(values)).toBe(729);
    expect([...values]).toEqual([...opening.solution]);
    expect(keyMoves).toBeGreaterThan(3);
  });

  it('hints at a key move of the digit on show when there is one, and points at it', () => {
    const options = analyseStall(geo, opening.values, opening.struck);
    // a move that sets something off comes before the colour: a hint that leads nowhere is no hint
    for (const d of new Set(options.filter((o) => o.gain > 0).map((o) => digitOf(o.move)))) {
      const move = pickHint(geo, options, d, 0)!;
      expect(digitOf(move)).toBe(d);
      const target = targetOf(move);
      expect(move.place?.cell === target || move.eliminate.some((e) => e.cell === target)).toBe(true);
    }
  });
});

describe('the moments', () => {
  it('draw nothing for the first board, and a pop and a fading candidate after a placement', () => {
    const anim = newAnim(geo);
    const values = opening.values.slice();
    track(anim, geo, values, candidatesOf(geo, values, opening.struck), 100);
    expect(anim.placedAt.some((t) => t > 0)).toBe(false);

    const cell = values.findIndex((v) => !v);
    const digit = opening.solution[cell]!;
    const after = values.slice();
    after[cell] = digit;
    track(anim, geo, after, candidatesOf(geo, after, opening.struck), 200);
    expect(anim.placedAt[cell]).toBe(200);
    // its peers that could have held the digit have lost it
    const peer = [...geo.peers[cell]!].find((p) => !values[p] && candidatesOf(geo, values, opening.struck)[p]! & bit(digit));
    if (peer !== undefined) expect(anim.lostBits[peer]! & bit(digit)).toBeTruthy();

    // and undoing it draws nothing new
    const version = anim.version;
    track(anim, geo, values, candidatesOf(geo, values, opening.struck), 300);
    expect(anim.version).toBe(version + 1);
    expect(anim.placedAt.filter((t) => t === 300)).toHaveLength(0);
    expect(anim.lostAt.filter((t) => t === 300)).toHaveLength(0);
  });

  it('mark a sub-cube finished when its last cell goes in', () => {
    const anim = newAnim(geo);
    const sc = geo.subcubes[0]!;
    const before = opening.solution.slice();
    const last = sc.cells[13]!;
    before[last] = 0;
    track(anim, geo, before, candidatesOf(geo, before), 10);
    const after = opening.solution.slice();
    track(anim, geo, after, candidatesOf(geo, after), 20);
    expect(anim.completedAt[0]).toBe(20);
    expect(coordsOf(geo, last).every((v) => v < 3)).toBe(true);
  });
});
