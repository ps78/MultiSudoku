import { useEffect, useMemo, useState } from 'react';
import {
  api,
  navigate,
  useAsync,
  type Puzzle,
  type StrategyLevel,
  type Technique,
} from '@multisudoku/shared';
import { AppBar } from './Chrome';
import { solver, type Analysis } from './engine';

interface SolutionPathProps {
  puzzleId: string;
  /**
   * The puzzle on the board, when it is the one asked about. Saves fetching it, and is the only way
   * to reach one the store no longer has — a solve looked back on after its puzzle was deleted is
   * laid out from the copy kept with the record, which `getPuzzle` does not know.
   */
  open: Puzzle | null;
  /** Where Back goes: the screen underneath, which is the board whenever a puzzle is open. */
  back: string;
  playerName: string;
}

/** One technique of the path, as a row. */
export interface PathRow {
  name: string;
  /** How often it was applied, or null while that is still being worked out. */
  uses: number | null;
  technique: Technique | undefined;
}

/**
 * The techniques a solve used and how often each was applied, easiest first.
 *
 * "Easiest" is the technique's difficulty score — its `priority`, which is also its place in the
 * solver's order and its band. A name the catalogue does not know (a rating from before a rename)
 * still gets a row, at the end, rather than vanishing from the list.
 */
export function pathRows(
  names: readonly string[],
  uses: Record<string, number> | null,
  techniques: readonly Technique[],
): PathRow[] {
  const byName = new Map(techniques.map((technique) => [technique.name, technique]));

  return names
    .map((name) => ({ name, uses: uses ? uses[name] ?? 0 : null, technique: byName.get(name) }))
    .sort(
      (a, b) =>
        (a.technique?.priority ?? Number.MAX_SAFE_INTEGER) - (b.technique?.priority ?? Number.MAX_SAFE_INTEGER) ||
        a.name.localeCompare(b.name),
    );
}

type Worked =
  | { state: 'idle' }
  | { state: 'working' }
  | { state: 'done'; analysis: Analysis }
  | { state: 'failed'; error: string };

/**
 * A puzzle's solution path: every technique the measured solve used, how many times, easiest first.
 *
 * **Read off the stored rating where it can be, solved here where it cannot.** A rating that is
 * current and carries `strategyApplications` is the answer already, and costs nothing. Anything
 * else — a rating from before the applications were kept, one from an older catalogue, a puzzle
 * nobody has rated — is solved on this device by the same full-strength solve a rating is measured
 * from (`solver.analyze`), in a worker of its own that leaving the page stops. The techniques a
 * current rating names are shown while that runs, so a cross puzzle's minute is spent looking at
 * the list rather than at a spinner; only the counts arrive late.
 *
 * Never `strategyCounts` as the count: those are changed cells, so an X-Wing clearing four
 * candidates would read as four X-Wings.
 *
 * A solve that did not finish is shown as what it is — how far the catalogue got — and not as the
 * cost of the puzzle, which is the reading *What a solve that did not finish is worth* warns against.
 */
export function SolutionPath({ puzzleId, open, back, playerName }: SolutionPathProps) {
  const fetched = useAsync(
    () => (open ? Promise.resolve(open) : api.getPuzzle(puzzleId)),
    [puzzleId, open],
  );
  const techniques = useAsync(() => api.getTechniques(), []);

  const puzzle = fetched.data ?? null;
  const rating = puzzle?.rating;
  const stored = rating?.current && rating.strategyApplications ? rating.strategyApplications : null;

  const [worked, setWorked] = useState<Worked>({ state: 'idle' });

  useEffect(() => {
    if (!puzzle || stored) return;

    const leaving = new AbortController();
    setWorked({ state: 'working' });
    solver
      .analyze(puzzle.geometryId, puzzle.values, leaving.signal)
      .then((analysis) => {
        if (!leaving.signal.aborted) setWorked({ state: 'done', analysis });
      })
      .catch((error: unknown) => {
        if (!leaving.signal.aborted)
          setWorked({ state: 'failed', error: error instanceof Error ? error.message : String(error) });
      });

    return () => leaving.abort();
  }, [puzzle, stored]);

  const analysis = worked.state === 'done' ? worked.analysis : null;

  // The counts, from whichever of the two has them. While the solve here is running, a current
  // rating's techniques stand in for its rows: it is the same solve, so it is the same list.
  const uses = stored ?? analysis?.applications ?? null;
  const names = Object.keys(uses ?? (rating?.current ? rating.strategyCounts ?? {} : {}));
  const rows = useMemo(() => pathRows(names, uses, techniques.data ?? []), [names.join('\n'), uses, techniques.data]);

  const solved = analysis ? analysis.solved : rating?.solved ?? null;
  const cellsLeft = analysis ? analysis.cellsLeft : rating?.metrics?.cellsLeft ?? null;
  const backtracks = analysis ? analysis.backtrackCount : rating?.backtrackCount ?? 0;
  const applied = uses ? Object.values(uses).reduce((sum, n) => sum + n, 0) : null;
  const level = analysis?.level ?? (rating?.current ? rating.level : undefined);

  const title = puzzle ? puzzle.label || puzzle.name : 'Solution path';

  return (
    <div className="app solution-path">
      <AppBar title="Solution path" back={back} backLabel="Back" playerName={playerName} />

      <div className="scroll">
        {fetched.loading && <p className="muted pad-in">Loading…</p>}
        {fetched.error && <p className="banner error">{fetched.error}</p>}
        {techniques.error && <p className="banner error">{techniques.error}</p>}

        {puzzle && (
          <p className="pad-in path-summary">
            <span className="path-name">{title}</span>
            <span>
              {describeOutcome({ solved, cellsLeft, backtracks, level, applied, techniques: rows.length })}
            </span>
          </p>
        )}

        {puzzle && worked.state === 'working' && (
          <p className="note" role="status">
            {rows.length > 0
              ? 'Counting how often each was used — the puzzle is being solved on this device, which on a large one takes a while.'
              : 'Solving it on this device to find out — on a large puzzle that takes a while.'}
          </p>
        )}

        {puzzle && worked.state === 'failed' && (
          <p className="banner error">
            It could not be solved on this device: {worked.error}
            {rows.length > 0 && ' The techniques are the stored rating’s; how often each was used is not known.'}
          </p>
        )}

        {rows.length > 0 && (
          <ul className="cards path-list">
            {rows.map((row) => (
              <li key={row.name}>
                <PathCard row={row} />
              </li>
            ))}
          </ul>
        )}

        {puzzle && (uses || worked.state === 'done') && (
          <p className="note">
            Easiest first. A technique that places a value counts once for every value it placed;
            one that rubs out candidates counts once each time the solver turned to it.{' '}
            {stored
              ? 'From the rating measured when the puzzle was stored.'
              : analysis
                ? `Worked out on this device in ${formatSeconds(analysis.elapsedMs)}.`
                : ''}{' '}
            There may be other ways through it.
          </p>
        )}
      </div>
    </div>
  );
}

function PathCard({ row }: { row: PathRow }) {
  const { technique } = row;
  const level = technique ? levelClass(technique.level) : '';
  const body = (
    <>
      <span className="card-text">
        <span className="card-name">{row.name}</span>
        <span className="card-blurb">
          {technique ? `${technique.level} · difficulty ${technique.priority}` : 'Not in this catalogue'}
        </span>
      </span>
      <span className="path-uses" aria-label={row.uses === null ? 'Not counted yet' : `Used ${row.uses} times`}>
        {row.uses === null ? '…' : `×${row.uses}`}
      </span>
    </>
  );

  // a technique the Learn pages know is a way to find out what it is; an unknown name is just a row
  return technique ? (
    <button
      className={`card path-row ${level}`}
      title={technique.summary}
      onClick={() => navigate(`learn/${technique.slug}`)}
    >
      {body}
    </button>
  ) : (
    <div className="card quiet path-row">{body}</div>
  );
}

function levelClass(level: StrategyLevel): string {
  return `level-${level.toLowerCase()}`;
}

function formatSeconds(ms: number): string {
  return ms < 1000 ? `${Math.max(1, Math.round(ms))} ms` : `${(ms / 1000).toFixed(1)} s`;
}

/** The line under the puzzle's name: whether the solve finished, and what it took. */
export function describeOutcome({
  solved,
  cellsLeft,
  backtracks,
  level,
  applied,
  techniques,
}: {
  solved: boolean | null;
  cellsLeft: number | null;
  backtracks: number;
  level: StrategyLevel | undefined;
  applied: number | null;
  techniques: number;
}): string {
  if (solved === null) return 'Not measured yet.';

  if (!solved) {
    const left = cellsLeft === null ? '' : ` with ${cellsLeft} cell${cellsLeft === 1 ? '' : 's'} left`;
    return (
      `The solver could not finish it${left}: this is how far its techniques got, ` +
      'not what the whole puzzle takes.'
    );
  }

  const named = level && level !== 'Undefined' ? `${level}. ` : '';
  const how = applied === null ? '' : `, applied ${applied} time${applied === 1 ? '' : 's'}`;
  const guessed = backtracks > 0 ? ` It had to guess ${backtracks === 1 ? 'once' : `${backtracks} times`}.` : '';

  return `${named}Solved with ${techniques} technique${techniques === 1 ? '' : 's'}${how}.${guessed}`;
}
