import type {
  AnnotationSet,
  CellChange,
  EvidenceRole,
  GridBand,
  GridLink,
} from '@multisudoku/shared';

/**
 * A pattern as the stages draw it: a position, the premise found in it, and what it proves.
 *
 * A worked example is one of these, and so is a firing on a practice board once the player has
 * found it — which is why this is its own shape rather than the example type. One definition of
 * what a pattern looks like, shared by the technique page and the practice board.
 */
export interface PatternView {
  values: string;
  annotations: AnnotationSet;
  eliminations: CellChange[];
  placements: CellChange[];
  note?: string;
}

export interface Stage {
  title: string;
  text: string;
  cellRoles: Map<number, EvidenceRole>;
  candidateRoles: Map<number, Map<string, EvidenceRole>>;
  bands: GridBand[];
  links: GridLink[];
  dimmed: Set<number>;
}

/**
 * The three passes, built from the roles.
 *
 * `Pattern`, `SetA`, `SetB`, `Pivot` and `Pincer` are the shape — what to look at. `Fin`, `Extra`
 * and `Witness`, together with the houses and the chain links, are why the shape means anything.
 * The eliminations and placements are what it proves. Splitting on that is what makes the reveal
 * work for every technique without any of them being special-cased.
 */
export function buildStages(example: PatternView): Stage[] {
  const { annotations } = example;

  const SHAPE: EvidenceRole[] = ['Pattern', 'SetA', 'SetB', 'Pivot', 'Pincer', 'Placed'];
  const isShape = (role: EvidenceRole) => SHAPE.includes(role);

  const everything = new Set<number>();
  for (let id = 0; id < example.values.length; id++) everything.add(id);

  // dimming everything would say "look nowhere"; a technique that annotates no cells at this
  // stage is better served by an undimmed board than by a uniformly faded one
  const dimOutside = (keep: Set<number>) => {
    if (keep.size === 0) return new Set<number>();

    const dimmed = new Set<number>();
    for (const id of everything) if (!keep.has(id)) dimmed.add(id);
    return dimmed;
  };

  const cellRoles = (filter: (role: EvidenceRole) => boolean) => {
    const map = new Map<number, EvidenceRole>();
    for (const note of annotations.cells) if (filter(note.role)) map.set(note.cellId, note.role);
    return map;
  };

  const candidateRoles = (filter: (role: EvidenceRole) => boolean) => {
    const map = new Map<number, Map<string, EvidenceRole>>();
    for (const note of annotations.candidates) {
      if (!filter(note.role)) continue;
      let inner = map.get(note.cellId);
      if (!inner) map.set(note.cellId, (inner = new Map()));
      inner.set(note.symbol, note.role);
    }
    return map;
  };

  const shapeCells = new Set(
    annotations.cells.filter((c) => isShape(c.role)).map((c) => c.cellId),
  );
  for (const note of annotations.candidates) if (isShape(note.role)) shapeCells.add(note.cellId);

  const houses = annotations.partitions;
  const bands: GridBand[] = houses.map((p) => ({ cellIds: p.cellIds, role: p.role }));

  const setup: Stage = {
    title: 'The shape',
    text: describeShape(example),
    cellRoles: cellRoles(isShape),
    candidateRoles: candidateRoles(isShape),
    bands: [],
    links: [],
    dimmed: dimOutside(shapeCells),
  };

  const argumentCells = new Set(shapeCells);
  for (const house of houses) for (const id of house.cellIds) argumentCells.add(id);
  for (const link of annotations.links) {
    argumentCells.add(link.fromCellId);
    argumentCells.add(link.toCellId);
  }
  for (const note of annotations.cells) argumentCells.add(note.cellId);
  for (const note of annotations.candidates) argumentCells.add(note.cellId);

  const argument: Stage = {
    title: 'Why it works',
    text: example.note ?? 'The pattern forces the conclusion below.',
    cellRoles: cellRoles(() => true),
    candidateRoles: candidateRoles(() => true),
    bands,
    links: annotations.links,
    dimmed: dimOutside(argumentCells),
  };

  const conclusionRoles = candidateRoles(() => true);
  for (const change of example.eliminations) {
    let inner = conclusionRoles.get(change.cellId);
    if (!inner) conclusionRoles.set(change.cellId, (inner = new Map()));
    for (const symbol of change.symbols) inner.set(symbol, 'Target');
  }

  const conclusionCells = cellRoles(() => true);
  for (const change of example.placements) conclusionCells.set(change.cellId, 'Placed');
  for (const change of example.eliminations) conclusionCells.set(change.cellId, 'Target');

  const conclusion: Stage = {
    title: 'What it proves',
    text: describeConclusion(example),
    cellRoles: conclusionCells,
    candidateRoles: conclusionRoles,
    bands,
    links: annotations.links,
    dimmed: new Set(),
  };

  return [setup, argument, conclusion];
}

/** What the roles present add up to, in words. */
const SHAPE_NAMES: Partial<Record<EvidenceRole, [string, string]>> = {
  Pivot: ['pivot', 'pivots'],
  Pincer: ['pincer', 'pincers'],
  Placed: ['cell to fill', 'cells to fill'],
  Pattern: ['cell in the pattern', 'cells in the pattern'],
  SetA: ['cell on one side', 'cells on one side'],
  SetB: ['cell on the other', 'cells on the other'],
};

/**
 * "Look for a pivot and 2 pincers." — built from the roles rather than written per technique, so
 * every one of the thirty-eight gets a first line that says what to look at.
 */
export function describeShape(example: PatternView): string {
  const cellsByRole = new Map<EvidenceRole, Set<number>>();

  const add = (role: EvidenceRole, cellId: number) => {
    let ids = cellsByRole.get(role);
    if (!ids) cellsByRole.set(role, (ids = new Set()));
    ids.add(cellId);
  };

  for (const note of example.annotations.cells) add(note.role, note.cellId);
  for (const note of example.annotations.candidates)
    // a cell already named as a whole is not counted twice under a candidate's role
    if (!example.annotations.cells.some((c) => c.cellId === note.cellId)) add(note.role, note.cellId);

  const phrases: string[] = [];
  for (const [role, names] of Object.entries(SHAPE_NAMES) as [EvidenceRole, [string, string]][]) {
    const count = cellsByRole.get(role)?.size ?? 0;
    if (count === 0) continue;
    phrases.push(count === 1 ? `a ${names[0]}` : `${count} ${names[1]}`);
  }

  if (phrases.length === 0) return 'Start from the highlighted cells.';

  const last = phrases.pop() as string;
  return `Look for ${phrases.length > 0 ? `${phrases.join(', ')} and ${last}` : last}.`;
}

export function describeConclusion(example: PatternView): string {
  const parts: string[] = [];

  if (example.placements.length > 0) {
    parts.push(
      `${example.placements.map((p) => `${p.cellName} is ${p.symbols.join('')}`).join(', ')}.`,
    );
  }

  if (example.eliminations.length > 0) {
    const total = example.eliminations.reduce((sum, e) => sum + e.symbols.length, 0);
    const where = example.eliminations
      .map((e) => `${e.symbols.join(', ')} from ${e.cellName}`)
      .join('; ');
    parts.push(`${total === 1 ? 'One candidate goes' : `${total} candidates go`}: ${where}.`);
  }

  return parts.join(' ') || 'The board moves on.';
}
