import type { Geometry, Subcube } from './geometry';
import { ALL, bit, count, digitsOf, first } from './digits';

/**
 * Every move a position offers, found the way the engine's beginner and intermediate techniques
 * find them.
 *
 * This is a stand-in, and the plan's first principle says so: the answers are meant to be the
 * engine's. But the engine has no cube kind yet (that is milestone C2), and the board needs more
 * than a hint — it needs *every* move, sorted by how hard it is to see, to light the slices they
 * are in. So the ten techniques of the engine's two lower bands are written again here, under the
 * same names, scored as the engine scores them, and with the same rule for each. Nothing of the
 * engine's above intermediate: the plan's second principle is that beginner and intermediate are the
 * product.
 *
 * Moves are pattern instances, not conclusions: one cell may be both the last of a line and the
 * only place for its digit in a box, and that is two moves. Callers that want the number of
 * distinct things to do count conclusions (`distinctPlacements`).
 *
 * **One technique is the lab's own: the sub-cube rule.** Each 3x3x3 sub-cube holds every digit three
 * times, no two copies sharing a layer in any direction, so a digit's copies sit in one of 36
 * arrangements. Cross off the arrangements the candidates rule out; a candidate no survivor uses
 * goes, and a cell every survivor uses holds the digit. It is the one technique here with no flat
 * counterpart — its pattern is nine boxes from slices of all three directions at once — and the
 * engine has nothing like it: on a cube dug for it, the ten techniques above can stall together
 * with hundreds of cells empty. It is what the key-move puzzles are made of (`dig.ts`). Its
 * simplest case is a third of a beginner cube's cross-hatches: two copies placed, and the third goes
 * where neither's layers reach.
 */

/**
 * The hardest band to look in. `keymoves` is everything the lab knows: the engine's two lower bands
 * and the sub-cube rule.
 */
export type Level = 'beginner' | 'intermediate' | 'keymoves';

const LEVEL_RANK: Record<Level, number> = { beginner: 0, intermediate: 1, keymoves: 2 };

export type TechniqueName =
  | 'Full house'
  | 'Cross-hatching'
  | 'Hidden single'
  | 'Naked single'
  | 'Block-line interaction'
  | 'Line-block interaction'
  | 'Naked pair'
  | 'Hidden pair'
  | 'Naked triple'
  | 'Hidden triple'
  | 'Sub-cube';

/**
 * How a move is coloured on the board: the bands a player can tell apart at a glance, easiest
 * first. Not the engine's levels, which put the first three in one band — but those three are not
 * equally easy to *find* in 729 cells: a house with one hole is visible from across the board, a
 * box with one place for a digit needs the lens, and a line needs it along nine cells. The sixth is
 * the sub-cube rule, which is a different kind of looking altogether.
 */
export type Tier = 0 | 1 | 2 | 3 | 4 | 5;

export const TIER_COUNT = 6;

/** The tiers a single fills: what auto-fill takes off the player's hands. */
export const SINGLE_TIERS = 4;

export const TIER_NAMES: readonly string[] = [
  'Full house',
  'Cross-hatching',
  'Hidden single',
  'Naked single',
  'Elimination',
  'Sub-cube',
];

export const TIER_BLURBS: readonly string[] = [
  'a house with one empty cell',
  'a digit with one place left in a box',
  'a digit with one place left in a line',
  'a cell with one candidate left',
  'candidates to strike: an interaction, a pair or a triple',
  'a digit’s three places in a 3×3×3 sub-cube',
];

export interface Technique {
  readonly name: TechniqueName;
  /** The engine's score: the `Priority` its strategy passes to `StrategyBase`. */
  readonly score: number;
  readonly level: Level;
  readonly tier: Tier;
}

export const TECHNIQUES: Readonly<Record<TechniqueName, Technique>> = {
  'Full house': { name: 'Full house', score: 4, level: 'beginner', tier: 0 },
  'Cross-hatching': { name: 'Cross-hatching', score: 5, level: 'beginner', tier: 1 },
  'Hidden single': { name: 'Hidden single', score: 14, level: 'beginner', tier: 2 },
  'Naked single': { name: 'Naked single', score: 49, level: 'intermediate', tier: 3 },
  'Block-line interaction': { name: 'Block-line interaction', score: 50, level: 'intermediate', tier: 4 },
  'Line-block interaction': { name: 'Line-block interaction', score: 51, level: 'intermediate', tier: 4 },
  'Naked pair': { name: 'Naked pair', score: 60, level: 'intermediate', tier: 4 },
  'Hidden pair': { name: 'Hidden pair', score: 70, level: 'intermediate', tier: 4 },
  'Naked triple': { name: 'Naked triple', score: 80, level: 'intermediate', tier: 4 },
  'Hidden triple': { name: 'Hidden triple', score: 100, level: 'intermediate', tier: 4 },
  // No engine score to copy: the engine has no such technique. After the intermediate band, so a
  // solver taking the cheapest move tries everything the engine knows first.
  'Sub-cube': { name: 'Sub-cube', score: 105, level: 'keymoves', tier: 5 },
};

export interface CellDigit {
  readonly cell: number;
  readonly digit: number;
}

export interface Move {
  readonly technique: TechniqueName;
  readonly tier: Tier;
  /** The houses the argument is made in; empty for a naked single, which is about one cell. */
  readonly houses: readonly number[];
  /** The cells the pattern is made of. */
  readonly cells: readonly number[];
  readonly digits: readonly number[];
  readonly place: CellDigit | null;
  readonly eliminate: readonly CellDigit[];
  /** The slices it lights. */
  readonly slices: readonly number[];
  /** For the sub-cube rule, the sub-cube the argument is made in. */
  readonly subcube?: number;
}

/** The groups of techniques a solver tries together, cheapest first. */
export type PassName = 'singles' | 'naked' | 'interactions' | 'pairs' | 'triples' | 'subcube';

export interface FindOptions {
  /** The hardest band to look in. */
  level: Level;
  /**
   * Stop at the first group of techniques that finds anything, the way a solver does. The board
   * wants everything; a solve only wants the cheapest thing to do next.
   */
  cheapestOnly?: boolean;
  /**
   * Look with these groups only, whatever the level says: the key-move digger's oracle is the
   * singles and the sub-cube rule and nothing else, so that what its puzzles need is that rule.
   */
  passes?: readonly PassName[];
}

type Pass = (geo: Geometry, values: Uint8Array, cand: Uint16Array, out: Move[]) => void;

const PASSES: readonly { name: PassName; level: Level; run: Pass }[] = [
  { name: 'singles', level: 'beginner', run: singles },
  { name: 'naked', level: 'intermediate', run: nakedSingles },
  { name: 'interactions', level: 'intermediate', run: interactions },
  { name: 'pairs', level: 'intermediate', run: (g, v, c, o) => (nakedSubsets(g, v, c, 2, o), hiddenSubsets(g, v, c, 2, o)) },
  { name: 'triples', level: 'intermediate', run: (g, v, c, o) => (nakedSubsets(g, v, c, 3, o), hiddenSubsets(g, v, c, 3, o)) },
  { name: 'subcube', level: 'keymoves', run: subcubeArrangements },
];

/**
 * The moves a position offers. `cand` is what may still go where: the values' consequences and
 * whatever the player has struck out, as the board shows it — a move found here is one the
 * player can see from what is on the screen.
 */
export function findMoves(geo: Geometry, values: Uint8Array, cand: Uint16Array, options: FindOptions): Move[] {
  const out: Move[] = [];
  for (const pass of PASSES) {
    if (options.passes ? !options.passes.includes(pass.name) : LEVEL_RANK[pass.level] > LEVEL_RANK[options.level]) continue;
    pass.run(geo, values, cand, out);
    if (options.cheapestOnly && out.length > 0) break;
  }
  return out;
}

/** Whether a level's board looks for moves of a technique. */
export function levelIncludes(level: Level, technique: TechniqueName): boolean {
  return LEVEL_RANK[TECHNIQUES[technique].level] <= LEVEL_RANK[level];
}

/** How many different cells the moves would fill: the number of things there are to do. */
export function distinctPlacements(moves: readonly Move[]): number {
  const cells = new Set<number>();
  for (const m of moves) if (m.place) cells.add(m.place.cell);
  return cells.size;
}

// ---- the techniques -----------------------------------------------------------------------------

/**
 * Full house, cross-hatching and hidden single in one sweep of the houses, since all three are the
 * question "where can this digit go in this house". A house with one hole is a full house and is
 * not also reported as a hidden single for its last digit; otherwise a digit with one place is
 * cross-hatching in a box and a hidden single in a line, which is the line the engine draws
 * between the two.
 */
function singles(geo: Geometry, values: Uint8Array, cand: Uint16Array, out: Move[]): void {
  for (const house of geo.houses) {
    let once = 0;
    let twice = 0;
    let used = 0;
    let empty = 0;
    let hole = -1;
    for (const c of house.cells) {
      const v = values[c]!;
      if (v) {
        used |= bit(v);
        continue;
      }
      empty++;
      hole = c;
      const m = cand[c]!;
      twice |= once & m;
      once |= m;
    }
    if (empty === 0) continue;

    if (empty === 1) {
      const digit = first(ALL & ~used);
      if (digit) out.push(placement('Full house', [house.index], hole, digit, house.slices));
      continue;
    }

    let unique = once & ~twice;
    while (unique) {
      const digit = first(unique);
      unique &= unique - 1;
      const m = bit(digit);
      for (const c of house.cells) {
        if (!values[c] && cand[c]! & m) {
          const name = house.kind === 'box' ? 'Cross-hatching' : 'Hidden single';
          out.push(placement(name, [house.index], c, digit, house.slices));
          break;
        }
      }
    }
  }
}

function nakedSingles(geo: Geometry, values: Uint8Array, cand: Uint16Array, out: Move[]): void {
  for (let c = 0; c < geo.cellCount; c++) {
    if (values[c] || count(cand[c]!) !== 1) continue;
    out.push(placement('Naked single', [], c, first(cand[c]!), geo.cellSlices[c]!));
  }
}

/**
 * Both interactions, over every box and each of the six lines through it. Where a digit's places in
 * the box all lie on the line, it goes from the rest of the line (block-line); where its places on
 * the line all lie in the box, it goes from the rest of the box (line-block). A digit with one place
 * is a single, not an interaction, and is left to the singles.
 */
function interactions(geo: Geometry, values: Uint8Array, cand: Uint16Array, out: Move[]): void {
  for (const { box, line, cells } of geo.intersections) {
    const shared = new Set(cells);
    let inside = 0;
    let twiceInside = 0;
    for (const c of cells) {
      if (values[c]) continue;
      twiceInside |= inside & cand[c]!;
      inside |= cand[c]!;
    }
    if (!twiceInside) continue;

    const boxCells = geo.houses[box]!.cells;
    const lineCells = geo.houses[line]!.cells;
    let boxRest = 0;
    for (const c of boxCells) if (!shared.has(c) && !values[c]) boxRest |= cand[c]!;
    let lineRest = 0;
    for (const c of lineCells) if (!shared.has(c) && !values[c]) lineRest |= cand[c]!;

    const report = (name: TechniqueName, digits: number, targets: Int16Array) => {
      for (const digit of digitsOf(digits)) {
        const m = bit(digit);
        const pattern = cells.filter((c) => !values[c] && cand[c]! & m);
        const eliminate = [...targets]
          .filter((c) => !shared.has(c) && !values[c] && cand[c]! & m)
          .map((cell) => ({ cell, digit }));
        out.push({
          technique: name,
          tier: TECHNIQUES[name].tier,
          houses: [box, line],
          cells: pattern,
          digits: [digit],
          place: null,
          eliminate,
          slices: geo.houses[box]!.slices,
        });
      }
    };

    report('Block-line interaction', twiceInside & ~boxRest & lineRest, lineCells);
    report('Line-block interaction', twiceInside & ~lineRest & boxRest, boxCells);
  }
}

/**
 * k cells of a house with only k digits between them. Those digits go from every other cell of
 * every house that holds all k cells — the engine's rule, which on the cube can be a line and a box
 * at once. Found from each house the cells share, and reported once.
 */
function nakedSubsets(
  geo: Geometry,
  values: Uint8Array,
  cand: Uint16Array,
  k: 2 | 3,
  out: Move[],
): void {
  const seen = new Set<string>();
  const name: TechniqueName = k === 2 ? 'Naked pair' : 'Naked triple';

  for (const house of geo.houses) {
    const empties = [...house.cells].filter((c) => !values[c]);
    if (empties.length <= k) continue;
    const small = empties.filter((c) => {
      const n = count(cand[c]!);
      return n >= 2 && n <= k;
    });

    for (const combo of combinations(small, k)) {
      let union = 0;
      for (const c of combo) union |= cand[c]!;
      if (count(union) !== k) continue;

      const id = combo.join(',');
      if (seen.has(id)) continue;
      seen.add(id);

      const common = commonHouses(geo, combo);
      const eliminate: CellDigit[] = [];
      const lit = new Set<number>();
      for (const h of common) {
        let any = false;
        for (const c of geo.houses[h]!.cells) {
          if (values[c] || combo.includes(c)) continue;
          for (const digit of digitsOf(cand[c]! & union)) {
            if (!eliminate.some((e) => e.cell === c && e.digit === digit)) eliminate.push({ cell: c, digit });
            any = true;
          }
        }
        if (any) for (const s of geo.houses[h]!.slices) lit.add(s);
      }
      if (eliminate.length === 0) continue;

      out.push({
        technique: name,
        tier: TECHNIQUES[name].tier,
        houses: common,
        cells: combo,
        digits: digitsOf(union),
        place: null,
        eliminate,
        slices: [...lit],
      });
    }
  }
}

/**
 * k digits that between them have only k places in a house. Those cells hold those digits, so
 * every other candidate in them goes. A digit with one place is a single and is left out.
 */
function hiddenSubsets(
  geo: Geometry,
  values: Uint8Array,
  cand: Uint16Array,
  k: 2 | 3,
  out: Move[],
): void {
  const seen = new Set<string>();
  const name: TechniqueName = k === 2 ? 'Hidden pair' : 'Hidden triple';

  for (const house of geo.houses) {
    const places: number[] = [];
    const digits: number[] = [];
    for (let d = 1; d <= 9; d++) {
      let where = 0;
      house.cells.forEach((c, slot) => {
        if (!values[c] && cand[c]! & bit(d)) where |= 1 << slot;
      });
      const n = count(where);
      if (n >= 2 && n <= k) {
        digits.push(d);
        places.push(where);
      }
    }
    if (digits.length < k) continue;

    for (const combo of combinations([...digits.keys()], k)) {
      let where = 0;
      let mask = 0;
      for (const i of combo) {
        where |= places[i]!;
        mask |= bit(digits[i]!);
      }
      if (count(where) !== k) continue;

      const cells = [...house.cells].filter((_, slot) => where & (1 << slot));
      const eliminate: CellDigit[] = [];
      for (const c of cells) for (const digit of digitsOf(cand[c]! & ~mask)) eliminate.push({ cell: c, digit });
      if (eliminate.length === 0) continue;

      const id = `${cells.join(',')}:${mask}`;
      if (seen.has(id)) continue;
      seen.add(id);

      out.push({
        technique: name,
        tier: TECHNIQUES[name].tier,
        houses: [house.index],
        cells,
        digits: digitsOf(mask),
        place: null,
        eliminate,
        slices: house.slices,
      });
    }
  }
}

/** What the sub-cube rule sees of one digit in one sub-cube, as masks of slots. */
export interface SubcubeDigit {
  /** Slots where the digit is placed. */
  placed: number;
  /** Empty slots where it may still go. */
  open: number;
  /** How many of the 36 arrangements are still possible. */
  survivors: number;
  /** Slots some surviving arrangement uses, and slots every one of them does. */
  union: number;
  every: number;
}

export function subcubeDigit(sc: Subcube, values: Uint8Array, cand: Uint16Array, digit: number): SubcubeDigit {
  const m = bit(digit);
  let placed = 0;
  let open = 0;
  for (let slot = 0; slot < sc.cells.length; slot++) {
    const c = sc.cells[slot]!;
    const v = values[c]!;
    if (v === digit) placed |= 1 << slot;
    else if (!v && cand[c]! & m) open |= 1 << slot;
  }
  const possible = placed | open;
  let survivors = 0;
  let union = 0;
  let every = -1;
  for (const a of sc.arrangements) {
    if ((a & ~possible) !== 0) continue;
    survivors++;
    union |= a;
    every &= a;
  }
  return { placed, open, survivors, union, every: survivors ? every : 0 };
}

/**
 * The sub-cube rule, over every sub-cube and digit: a placement for each cell every surviving
 * arrangement puts the digit in, and otherwise one elimination of the candidates none of them use.
 * A placement the singles already offer is left to them — the rule would be the long way round to
 * it — and a sub-cube with no arrangement left is a contradiction on the board, not a move.
 */
function subcubeArrangements(geo: Geometry, values: Uint8Array, cand: Uint16Array, out: Move[]): void {
  if (geo.subcubes.length === 0) return;
  const taken = new Set<number>();
  for (const m of out) if (m.place) taken.add(m.place.cell);

  for (const sc of geo.subcubes) {
    for (let digit = 1; digit <= 9; digit++) {
      const s = subcubeDigit(sc, values, cand, digit);
      if (!s.open || !s.survivors) continue;
      const place = s.every & s.open;
      const strike = s.open & ~s.union;
      if (!place && !strike) continue;
      const pattern = cellsOfSlots(sc, s.placed | s.open);

      if (place) {
        for (const cell of cellsOfSlots(sc, place)) {
          if (taken.has(cell)) continue;
          out.push({
            technique: 'Sub-cube',
            tier: 5,
            houses: [],
            cells: pattern,
            digits: [digit],
            place: { cell, digit },
            eliminate: [],
            slices: geo.cellSlices[cell]!,
            subcube: sc.index,
          });
        }
        continue;
      }

      const targets = cellsOfSlots(sc, strike);
      const lit = new Set<number>();
      for (const c of targets) for (const sl of geo.cellSlices[c]!) lit.add(sl);
      out.push({
        technique: 'Sub-cube',
        tier: 5,
        houses: [],
        cells: pattern,
        digits: [digit],
        place: null,
        eliminate: targets.map((cell) => ({ cell, digit })),
        slices: [...lit],
        subcube: sc.index,
      });
    }
  }
}

export function cellsOfSlots(sc: Subcube, mask: number): number[] {
  const out: number[] = [];
  for (let slot = 0; slot < sc.cells.length; slot++) if (mask & (1 << slot)) out.push(sc.cells[slot]!);
  return out;
}

// ---- helpers ------------------------------------------------------------------------------------

function placement(
  name: TechniqueName,
  houses: number[],
  cell: number,
  digit: number,
  slices: readonly number[],
): Move {
  return {
    technique: name,
    tier: TECHNIQUES[name].tier,
    houses,
    cells: [cell],
    digits: [digit],
    place: { cell, digit },
    eliminate: [],
    slices,
  };
}

/** The houses every one of these cells is in. */
export function commonHouses(geo: Geometry, cells: readonly number[]): number[] {
  const [head, ...rest] = cells;
  if (head === undefined) return [];
  return [...geo.cellHouses[head]!].filter((h) => rest.every((c) => geo.cellHouses[c]!.includes(h)));
}

function* combinations<T>(items: readonly T[], k: number, from = 0, picked: T[] = []): Generator<T[]> {
  if (picked.length === k) {
    yield [...picked];
    return;
  }
  for (let i = from; i <= items.length - (k - picked.length); i++) {
    picked.push(items[i]!);
    yield* combinations(items, k, i + 1, picked);
    picked.pop();
  }
}
