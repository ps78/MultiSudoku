import { useEffect, useState } from 'react';
import {
  ApiError,
  DIFFICULTY_FILTERS,
  api,
  describeAttempts,
  type Collection,
  type GenerationRun as Run,
  type GeometrySummary,
} from '@multisudoku/shared';

interface GenerateRunProps {
  /** The shape to make puzzles on, which starts as whatever the board is showing. */
  geometryId: string;
  geometries: GeometrySummary[];
  collections: Collection[];
  /** Where they go: the collection the library has marked as the target for new puzzles. */
  collectionId: string | null;
  /** Called when the run has stored something, so the listing beside it re-reads. */
  onProgress: () => void;
  /** Opens one of the puzzles the run made. */
  onOpen: (puzzleId: string) => void;
}

/** How often to ask while a run is going. It reports counters, not a stream, so this is cheap. */
const POLL_MS = 1000;

/** How many of the run's puzzles to offer as links. The rest are in the collection. */
const RECENT_SHOWN = 8;

function duration(ms: number): string {
  const seconds = Math.round(ms / 1000);
  if (seconds < 60) return `${seconds}s`;
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes}m ${seconds % 60}s`;

  return `${Math.floor(minutes / 60)}h ${minutes % 60}m`;
}

/**
 * Making puzzles: a number of them of each difficulty you tick, on every core there is.
 *
 * **Build** on the toolbar tightens the board in front of you until it has one solution. This is the
 * other thing, and it is a different shape of operation: nobody can aim the generator, so a
 * difficulty is reached by making puzzles and throwing away the ones that miss. A beginner 9x9
 * arrives in a second and an expert one can take thousands of attempts, which is why this is a run
 * with a stop button and a progress reading rather than a request you wait on.
 *
 * Three things follow from that and are worth knowing before pressing Start:
 *
 * - **The count is per difficulty.** Ticking three levels and asking for ten makes ten of each.
 *   Sharing one count between them would spend it on whichever level turns up most, which on a 9x9
 *   is intermediate every time.
 * - **Stopping loses nothing.** Each puzzle is stored with its measurement the moment it matches, so
 *   what a run made is in the library whether it finished or not.
 * - **A target may be out of reach.** No 4x4 is ever going to be expert, and a run asked for one
 *   will search for ever without failing — and one unreachable level among four keeps the whole run
 *   going. What the attempts turned out to be is shown for exactly that reason: it is the only thing
 *   that tells "rare here" from "impossible here".
 */
export function GenerateRun({
  geometryId,
  geometries,
  collections,
  collectionId,
  onProgress,
  onOpen,
}: GenerateRunProps) {
  const [run, setRun] = useState<Run | null>(null);
  const [shape, setShape] = useState(geometryId);

  /** The levels to make. Empty means "whatever turns up", which is the quickest run there is. */
  const [difficulties, setDifficulties] = useState<string[]>([]);
  const [count, setCount] = useState('10');
  const [error, setError] = useState<string | null>(null);

  const toggle = (level: string) =>
    setDifficulties((chosen) =>
      chosen.includes(level) ? chosen.filter((c) => c !== level) : [...chosen, level],
    );

  // Follow the board while nothing has been chosen here. Picking a shape in this panel is a
  // deliberate act and is left alone afterwards; changing the board before that is the likelier
  // way somebody says what they want to make.
  const [shapePicked, setShapePicked] = useState(false);
  useEffect(() => {
    if (!shapePicked) setShape(geometryId);
  }, [geometryId, shapePicked]);

  // Poll while a run is going, and once on mount so a run started before this panel loaded — or in
  // another tab — is picked up rather than looking like nothing is happening.
  useEffect(() => {
    let cancelled = false;
    let timer: number | undefined;

    const poll = async () => {
      try {
        const next = await api.getGenerationRun();
        if (cancelled) return;

        setRun((previous) => {
          if (previous && next.made > previous.made) onProgress();
          return next;
        });

        if (next.running) timer = window.setTimeout(poll, POLL_MS);
      } catch (err) {
        if (!cancelled) setError(err instanceof ApiError ? err.message : String(err));
      }
    };

    void poll();

    return () => {
      cancelled = true;
      if (timer) window.clearTimeout(timer);
    };
    // onProgress is stable enough for this: re-subscribing on every render would restart the poll
    // loop each time a counter moved.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [run?.running]);

  const act = async (work: () => Promise<Run>) => {
    setError(null);
    try {
      setRun(await work());
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  };

  const start = () =>
    act(() =>
      api.startGeneration({
        geometryId: shape,
        difficulties,
        count: Math.max(1, Math.trunc(Number(count)) || 1),
        collectionId: collectionId ?? undefined,
      }),
    );

  const running = run?.running ?? false;
  const found = run ? describeAttempts(run.seen) : '';
  const recent = (run?.puzzleIds ?? []).slice(-RECENT_SHOWN).reverse();
  const where = collections.find((c) => c.id === collectionId);

  return (
    <section className="generate-run">
      <h3>Make puzzles</h3>

      {error && <p className="error">{error}</p>}

      {!running && (
        <>
          <select
            value={shape}
            title="The shape to lay them out on"
            onChange={(e) => {
              setShape(e.target.value);
              setShapePicked(true);
            }}
          >
            {geometries.map((g) => (
              <option key={g.id} value={g.id}>
                {g.name}
              </option>
            ))}
          </select>
          {/* A list rather than a menu, because wanting several levels and not all of them is the
              ordinary case — a month of puzzles is a spread, not a hundred of one thing. */}
          <fieldset className="generate-levels">
            <legend className="muted small">Difficulties</legend>
            {DIFFICULTY_FILTERS.map((level) => (
              <label key={level} title={`Make ${count || 0} puzzles that measure as ${level}`}>
                <input
                  type="checkbox"
                  checked={difficulties.includes(level)}
                  onChange={() => toggle(level)}
                />
                <span>{level}</span>
              </label>
            ))}
          </fieldset>
          <div className="generate-ask">
            <label className="muted small" htmlFor="generate-count">
              {difficulties.length > 0 ? 'How many of each' : 'How many'}
            </label>
            <input
              id="generate-count"
              type="number"
              min={1}
              max={1000}
              value={count}
              title={
                difficulties.length > 0
                  ? 'How many to make of every difficulty ticked above'
                  : 'How many to make. Nothing is ticked, so the first puzzle made is kept.'
              }
              onChange={(e) => setCount(e.target.value)}
            />
          </div>
          <button
            onClick={() => void start()}
            disabled={!collectionId}
            title={
              collectionId
                ? `Make them and save them into ${where?.name ?? collectionId}`
                : 'Choose a collection to save into first'
            }
          >
            Start
          </button>
        </>
      )}

      {running && (
        <button onClick={() => void act(() => api.stopGeneration())} disabled={run?.stopping}>
          {run?.stopping ? 'Stopping…' : 'Stop'}
        </button>
      )}

      {run && (run.running || run.outcome) && (
        <dl className="facts">
          <dt>Made</dt>
          <dd>
            {run.made} of {run.wanted}
            {run.difficulty ? ` ${run.difficulty}` : ''}
          </dd>
          {/* The total says nothing about which levels are outstanding, and on a run with a rare
              one among common ones that is the only thing worth knowing: the common ones are full
              within seconds and everything after that is the search for the rare one. */}
          {run.difficulties.length > 1 && (
            <>
              <dt>Each</dt>
              <dd className="generate-quotas">
                {run.difficulties.map((level) => {
                  const made = run.madeByDifficulty[level] ?? 0;

                  return (
                    <span
                      key={level}
                      className={made >= run.perDifficulty ? 'tag good' : 'tag'}
                      title={`${made} of the ${run.perDifficulty} ${level} puzzles asked for`}
                    >
                      {level} {made}/{run.perDifficulty}
                    </span>
                  );
                })}
              </dd>
            </>
          )}
          <dt>Tried</dt>
          <dd>{run.attempts.toLocaleString()}</dd>
          {/* Only where it is happening at all. On a 9x9 it never is, and a permanent "0 repeats"
              would be a line about something that cannot occur. */}
          {run.repeats > 0 && (
            <>
              <dt title="Matches that were a grid this run had already made. The same content is the same puzzle, so it is not a second one.">
                Repeats
              </dt>
              <dd>{run.repeats.toLocaleString()}</dd>
            </>
          )}
          <dt>Cores</dt>
          <dd>{run.workers}</dd>
          <dt>Elapsed</dt>
          <dd>{duration(run.elapsedMs)}</dd>
          {run.made > 0 && (
            <>
              <dt>Rate</dt>
              <dd>{run.perMinute.toLocaleString()} / min</dd>
            </>
          )}
          {run.outcome && !run.running && (
            <>
              <dt>Ended</dt>
              <dd>
                {run.outcome}
                {run.abandoned && (
                  <span
                    className="tag warn"
                    title="The workers had not all left off five seconds after Stop, so the run was declared over without them. What they were measuring is thrown away, and the cores come back as each one notices."
                  >
                    on the deadline
                  </span>
                )}
              </dd>
            </>
          )}
        </dl>
      )}

      {/* The one thing that says whether a target is merely rare on this shape or cannot be reached
          on it at all. Without it, a run that will never finish looks like one that is about to.
          More of the target is usually found than kept — every core is part-way through an attempt
          when the last slot is claimed — so this counts it too and adds up to Tried. */}
      {run?.difficulty && found && <p className="muted small">Found: {found}.</p>}

      {run?.error && <p className="error">{run.error}</p>}

      {recent.length > 0 && (
        <ul className="list nested">
          {recent.map((id) => (
            <li key={id}>
              <button className="row puzzle" onClick={() => onOpen(id)} title={`Open ${id}`}>
                <code className="pid">{id}</code>
              </button>
            </li>
          ))}
        </ul>
      )}

      <p className="muted small">
        Nobody can aim the generator, so a difficulty is reached by making puzzles and discarding the
        misses — a rare one takes many more attempts than a common one, and a run goes on until{' '}
        <em>every</em> level ticked has its count. Each puzzle is saved as it is found, so stopping
        keeps everything made so far.
      </p>
    </section>
  );
}
