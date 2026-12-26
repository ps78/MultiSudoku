import { act, cleanup, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { PRACTICE_STORAGE_KEY, SPOTS_TO_KNOW } from './practiceProgress';

/**
 * A practice board, driven the way a person drives it: pick a cell, pick the candidate to rub out.
 *
 * The thing worth holding here is the bargain the screen makes with the server. The answer is not
 * in the browser until it has been earned, so every move is a question — and the screen must say
 * what the answer to that question was, must not treat a guess as an edit, and must not ask for
 * the hint or the answer on anybody's behalf.
 *
 * The api client binds `globalThis.fetch` when its module is first loaded, so the stub goes in
 * before the dynamic import in `mount`, as it does for the app's own tests.
 */

const GEOMETRY = {
  summary: {
    id: 'standard-4x4', name: '4x4', kind: 'standard', size: 4,
    blockSize: { row: 2, col: 2 }, gridCount: 1, cellCount: 16,
    extent: { row: 4, col: 4 },
  },
  symbols: ['1', '2', '3', '4'],
  grids: [{ id: 0, name: 'g', origin: { row: 0, col: 0 }, blockSize: { row: 2, col: 2 }, size: 4 }],
  cells: Array.from({ length: 16 }, (_, i) => ({
    id: i,
    name: `${Math.floor(i / 4) + 1}-${(i % 4) + 1}`,
    position: { row: Math.floor(i / 4), col: i % 4 },
    gridIds: [0],
    blockId: Math.floor(Math.floor(i / 4) / 2) * 2 + Math.floor((i % 4) / 2),
  })),
};

const TECHNIQUE = {
  slug: 'x-wing', name: 'X-Wing', level: 'Advanced', priority: 140,
  type: 'PencilMark', requiresUniqueSolution: false,
  summary: '', description: '', exampleCount: 4, practiceCount: 2,
};

/** Two boards; the candidates of the first are the only ones the tests touch. */
const BOARDS = [
  {
    id: 'x-wing-aaaa', geometryId: 'standard-4x4', values: '1000000000000000', places: false,
    cells: [
      { id: 1, given: false, candidates: ['2', '3'] },
      { id: 5, given: false, candidates: ['3', '4'] },
      { id: 9, given: false, candidates: ['3', '4'] },
    ],
  },
  {
    id: 'x-wing-bbbb', geometryId: 'standard-4x4', values: '1000000000000000', places: false,
    cells: [{ id: 1, given: false, candidates: ['2', '3'] }],
  },
];

/** The pattern that removes 3 from cell 5. */
const FIRING = {
  annotations: {
    cells: [{ cellId: 1, role: 'Pattern' }],
    candidates: [{ cellId: 1, symbol: '3', role: 'Pattern' }],
    partitions: [],
    links: [],
  },
  eliminations: [{ cellId: 5, cellName: '2-2', symbols: ['3'] }],
  placements: [],
  note: '3 is confined to two rows.',
};

/** The same pattern when it removes 3 from two cells, as a unique rectangle removes two digits. */
const WIDE_FIRING = {
  ...FIRING,
  eliminations: [
    { cellId: 5, cellName: '2-2', symbols: ['3'] },
    { cellId: 9, cellName: '3-2', symbols: ['3'] },
  ],
};

/** Which of the two the stub answers with. */
let firing: typeof FIRING = FIRING;

let requested: string[] = [];
let moves: unknown[] = [];

function stubApi() {
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input);
    requested.push(url);

    if (url.endsWith('/check') && init?.method === 'POST') {
      const move = JSON.parse(String(init.body)) as { cellId: number; symbol: string };
      moves.push(move);

      // 3 from cell 5 is the X-Wing's, and so is 3 from cell 9 when it removes two; 2 in cell 1
      // is that cell's answer; anything else is true but somebody else's
      const removes = firing.eliminations.some(
        (e) => e.cellId === move.cellId && e.symbols.includes(move.symbol));
      return json(
        removes ? { verdict: 'Spotted', firings: [firing] }
        : move.cellId === 1 && move.symbol === '2' ? { verdict: 'Wrong', firings: [] }
        : { verdict: 'NotThis', firings: [] });
    }

    const body =
      url.endsWith('/hint') ? { symbols: ['3'], shape: FIRING.annotations }
      : url.endsWith('/answer') ? [firing]
      : url.endsWith('/practice') ? { technique: TECHNIQUE, boards: BOARDS }
      : url.includes('/geometries/') ? GEOMETRY
      : {};

    return json(body);
  }));
}

function json(body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status: 200,
    headers: { 'Content-Type': 'application/json' },
  });
}

/** Renders the drill with the app's own hooks above it, the way `App` holds them. */
async function mount() {
  const { Drill } = await import('./Drill');
  const { usePracticeProgress } = await import('./practiceProgress');
  const { useKnownTechniques } = await import('./preferences');
  const { useColorMode } = await import('@multisudoku/shared');

  function Harness() {
    const practice = usePracticeProgress();
    const known = useKnownTechniques();
    const colors = useColorMode();
    return (
      <Drill slug="x-wing" playerName="Player" practice={practice} known={known} colors={colors} />
    );
  }

  render(<Harness />);
  await waitFor(() => expect(document.querySelector('.board svg')).not.toBeNull());
}

function selectCell(cellId: number) {
  const group = document.querySelectorAll('.board svg > g')[cellId];
  act(() => {
    group?.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
  });
}

async function press(name: string) {
  const button = screen.getByRole('button', { name });
  await act(async () => { button.click(); });
}

function stored(): Record<string, Record<string, string>> {
  return JSON.parse(localStorage.getItem(PRACTICE_STORAGE_KEY) ?? '{}') as Record<string, Record<string, string>>;
}

beforeEach(() => {
  firing = FIRING;
  requested = [];
  moves = [];
  localStorage.clear();
  stubApi();
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.resetModules();
  localStorage.clear();
});

describe('a practice board', () => {
  it('asks for the technique and hands over the candidates as marks', async () => {
    await mount();

    expect(screen.getByText('There is an X-Wing here. Rub out a candidate it removes.')).toBeTruthy();
    expect(screen.getByText('Board 1 of 2')).toBeTruthy();

    // the marks are drawn: both of cell 5's candidates are on the board
    const texts = [...document.querySelectorAll('.board svg > g')[5]!.querySelectorAll('text')];
    expect(texts.map((t) => t.textContent)).toEqual(['3', '4']);
  });

  it('only offers the candidates the chosen cell has', async () => {
    await mount();
    selectCell(5);

    expect((screen.getByRole('button', { name: '3' }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole('button', { name: '2' }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('says so when the move is the technique, draws it, and records it as found unaided', async () => {
    await mount();
    selectCell(5);
    await press('3');

    expect(moves).toEqual([{ cellId: 5, symbol: '3', kind: 'eliminate' }]);
    await screen.findByText("✓ That's the X-Wing.");
    expect(screen.getByText(FIRING.note)).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Next board' })).toBeTruthy();

    expect(stored()['x-wing']).toEqual({ 'x-wing-aaaa': 'spotted' });
  });

  it('says it plainly, across the top, rather than in a corner', async () => {
    await mount();
    selectCell(5);
    await press('3');

    const headline = await screen.findByText("✓ That's the X-Wing.");
    expect(headline.closest('.drill-found')).not.toBeNull();
  });

  it('asks for the rest of what the pattern removes before the board is done', async () => {
    firing = WIDE_FIRING;
    await mount();

    selectCell(5);
    await press('3');
    await screen.findByText("✓ That's the X-Wing.");
    await screen.findByText('It removes 1 more candidate here. Rub it out too.');

    // found, and recorded as found — but not finished: the pad is still there, the 3 is gone from
    // the cell it was rubbed out of, and nothing is drawn in red yet
    expect(stored()['x-wing']).toEqual({ 'x-wing-aaaa': 'spotted' });
    expect(screen.queryByRole('button', { name: 'Next board' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Hint' })).toBeNull();
    const texts = [...document.querySelectorAll('.board svg > g')[5]!.querySelectorAll('text')];
    expect(texts.map((t) => t.textContent)).toEqual(['4']);

    selectCell(9);
    await press('3');

    await screen.findByRole('button', { name: 'Next board' });
    expect(screen.getByText(FIRING.note)).toBeTruthy();
    expect(moves).toEqual([
      { cellId: 5, symbol: '3', kind: 'eliminate' },
      { cellId: 9, symbol: '3', kind: 'eliminate' },
    ]);
  });

  it('still says why a later move is wrong while the rest is being rubbed out', async () => {
    firing = WIDE_FIRING;
    await mount();

    selectCell(5);
    await press('3');
    await screen.findByText('It removes 1 more candidate here. Rub it out too.');

    selectCell(1);
    await press('2');
    await screen.findByText("2 is that cell's answer, so it has to stay.");

    // the find stands
    expect(screen.getByText("✓ That's the X-Wing.")).toBeTruthy();
  });

  it('shows the rest on request once the pattern is found', async () => {
    firing = WIDE_FIRING;
    await mount();

    selectCell(5);
    await press('3');
    await screen.findByRole('button', { name: 'Show the rest' });
    await press('Show the rest');

    await screen.findByRole('button', { name: 'Next board' });
    // what was found is kept: showing the rest of a found pattern is not being shown it
    expect(stored()['x-wing']).toEqual({ 'x-wing-aaaa': 'spotted' });
    expect(requested.some((url) => url.endsWith('/answer'))).toBe(false);
  });

  it('keeps the board and says why when the move is not the technique', async () => {
    await mount();

    selectCell(1);
    await press('2');
    await screen.findByText("2 is that cell's answer, so it has to stay.");

    selectCell(1);
    await press('3');
    await screen.findByText("That isn't one the X-Wing removes here.");

    // still asking: the pad is there and nothing was recorded
    expect(screen.getByRole('button', { name: 'Hint' })).toBeTruthy();
    expect(stored()).toEqual({});
  });

  it('never asks for the hint or the answer on the player’s behalf', async () => {
    await mount();
    selectCell(5);
    await press('3');
    await screen.findByText("✓ That's the X-Wing.");

    expect(requested.some((url) => url.endsWith('/hint') || url.endsWith('/answer'))).toBe(false);
  });

  it('gives help a step at a time, and a spot after help is not unaided', async () => {
    await mount();

    await press('Hint');
    await screen.findByText('Look at the 3s.');
    expect(requested.some((url) => url.endsWith('/answer'))).toBe(false);

    selectCell(5);
    await press('3');
    await screen.findByText("✓ That's the X-Wing, found with a hint.");

    expect(stored()['x-wing']).toEqual({ 'x-wing-aaaa': 'helped' });
  });

  it('shows the answer on the third step, and records the board as shown', async () => {
    await mount();

    await press('Hint');
    await screen.findByRole('button', { name: 'More help' });
    await press('More help');
    await screen.findByRole('button', { name: 'Show me' });
    await press('Show me');

    await screen.findByText('Here is the X-Wing.');
    expect(stored()['x-wing']).toEqual({ 'x-wing-aaaa': 'shown' });
  });

  it('moves on to a board not yet done', async () => {
    await mount();
    selectCell(5);
    await press('3');
    await screen.findByText("✓ That's the X-Wing.");

    await press('Next board');
    await screen.findByText('Board 2 of 2');
  });

  it(`offers to count the technique as known after ${SPOTS_TO_KNOW} unaided spots`, async () => {
    // four found before, on boards that have since been re-mined away; the fifth is this one
    const earlier = Object.fromEntries(
      Array.from({ length: SPOTS_TO_KNOW - 1 }, (_, i) => [`x-wing-old${i}`, 'spotted']));
    localStorage.setItem(PRACTICE_STORAGE_KEY, JSON.stringify({ 'x-wing': earlier }));

    await mount();
    selectCell(5);
    await press('3');

    await screen.findByText(/Count it as a technique you know\?/);
    await press('Yes, I know it');

    const known = JSON.parse(localStorage.getItem('multisudoku:known-techniques') ?? '[]') as string[];
    expect(known).toContain('X-Wing');
  });
});

/**
 * Colour mode, which a practice board has to honour the way a puzzle does: a player who reads a
 * board by colour is the same player when they practise. What has to hold is that nothing on the
 * screen still names a symbol by a character the board no longer shows — the pad carries the legend
 * while it is there, a legend replaces it once it is gone, and a hint shows the colour it names.
 */
describe('a practice board in colour mode', () => {
  beforeEach(() => localStorage.setItem('multisudoku:colors', 'on'));

  it('draws the marks as colours and swatches the pad', async () => {
    await mount();

    // cell 5's two candidates are squares now, in their own symbols' colours
    const cell = document.querySelectorAll('.board svg > g')[5]!;
    expect(cell.querySelectorAll('text')).toHaveLength(0);
    const fills = [...cell.querySelectorAll('rect')].map((r) => r.getAttribute('fill'));
    expect(fills.some((fill) => fill?.startsWith('var(--symbol-3'))).toBe(true);
    expect(fills.some((fill) => fill?.startsWith('var(--symbol-4'))).toBe(true);

    // every key keeps its character beside the swatch, so the names the tests press by still work
    expect(screen.getByRole('button', { name: '3' }).querySelector('.padswatch')).not.toBeNull();
  });

  it('can be turned off from the bar, as over a puzzle', async () => {
    await mount();

    const toggle = document.querySelector('.bar button[aria-pressed]') as HTMLButtonElement;
    expect(toggle.getAttribute('aria-pressed')).toBe('true');
    await act(async () => { toggle.click(); });

    const cell = document.querySelectorAll('.board svg > g')[5]!;
    expect([...cell.querySelectorAll('text')].map((t) => t.textContent)).toEqual(['3', '4']);
    expect(localStorage.getItem('multisudoku:colors')).toBe('off');
  });

  it('shows the colour a hint names', async () => {
    await mount();

    await press('Hint');
    const hint = await screen.findByText('Look at the 3s.');
    expect(hint.querySelector('.symbolname-swatch')).not.toBeNull();
  });

  it('puts a legend where the pad was once the board is done', async () => {
    await mount();
    expect(document.querySelector('.symbollegend')).toBeNull();

    selectCell(5);
    await press('3');
    await screen.findByRole('button', { name: 'Next board' });

    const legend = document.querySelector('.symbollegend');
    expect([...legend!.querySelectorAll('li')].map((li) => li.textContent)).toEqual(['1', '2', '3', '4']);
  });
});

describe('what a move sounds like', () => {
  let stopListening: (() => void) | null = null;

  afterEach(() => {
    stopListening?.();
    stopListening = null;
  });

  /**
   * Listens to the board instead of a speaker, with the buttons clicking by themselves as they do
   * under the app — which is what shows that a pad key does not click on top of its verdict.
   * Imported after `mount`, so it is the same module the drill plays through.
   */
  async function listen(): Promise<string[]> {
    const { installButtonSounds, setSoundOutput } = await import('./sound');
    const heard: string[] = [];
    setSoundOutput((sound) => heard.push(sound));
    stopListening = installButtonSounds();

    return heard;
  }

  it('is a candidate rubbed out, then the chime once the last one the pattern removes is gone', async () => {
    firing = WIDE_FIRING;
    await mount();
    const heard = await listen();

    selectCell(5);
    await press('3');
    await screen.findByText('It removes 1 more candidate here. Rub it out too.');

    selectCell(9);
    await press('3');
    await screen.findByRole('button', { name: 'Next board' });

    expect(heard).toEqual(['markOff', 'success']);
  });

  it('is the fail for a wrong move, and a plain click for one that is only not this technique', async () => {
    await mount();
    const heard = await listen();

    selectCell(1);
    await press('2');
    await screen.findByText("2 is that cell's answer, so it has to stay.");

    selectCell(1);
    await press('3');
    await screen.findByText("That isn't one the X-Wing removes here.");

    expect(heard).toEqual(['fail', 'click']);
  });
});

describe('the prompt', () => {
  it('reads the article off how the name sounds', async () => {
    const { withArticle } = await import('./Drill');

    expect(withArticle('X-Wing')).toBe('an X-Wing');
    expect(withArticle('ALS-XZ')).toBe('an ALS-XZ');
    expect(withArticle('Empty rectangle')).toBe('an Empty rectangle');
    expect(withArticle('Unique rectangle type 1')).toBe('a Unique rectangle type 1');
    expect(withArticle('Swordfish')).toBe('a Swordfish');
  });
});

describe('the progress kept', () => {
  it('keeps the better outcome for a board done twice', async () => {
    const { better } = await import('./practiceProgress');

    expect(better('spotted', 'shown')).toBe('spotted');
    expect(better('shown', 'spotted')).toBe('spotted');
    expect(better(undefined, 'helped')).toBe('helped');
  });

  it('starts on a board not yet done, then on one not yet found unaided', async () => {
    const { nextBoard } = await import('./practiceProgress');
    const ids = ['a', 'b', 'c'];

    expect(nextBoard(ids, undefined)).toBe('a');
    expect(nextBoard(ids, { a: 'spotted' })).toBe('b');
    expect(nextBoard(ids, { a: 'spotted', b: 'shown', c: 'spotted' })).toBe('b');
    expect(nextBoard(ids, { a: 'spotted' }, 'b')).toBe('c');
    expect(nextBoard([], undefined)).toBeUndefined();
  });

  it('reads unreadable storage as nothing done', async () => {
    localStorage.setItem(PRACTICE_STORAGE_KEY, '{not json');
    const { readPracticeProgress } = await import('./practiceProgress');

    expect(readPracticeProgress()).toEqual({});
  });
});
