import {
  api,
  formatDuration,
  useAsync,
  type PlayerResult,
} from '@multisudoku/shared';
import { AppBar, RatingTag } from './Chrome';
import { difficultyName, difficultyWordOf, resultNames, resultRating } from './challenges';
import { describeHelpShort, unaided } from './help';

interface StatsProps {
  playerName: string;
  playerId: string | null;
}

/**
 * What this player has done, out of the rows the server already keeps.
 *
 * Every number here is computed in the browser from one request. A solve is a row keyed by player
 * and puzzle carrying the time, the hints and the puzzle's rating, which between them answer every
 * question on this screen — so there is no statistics endpoint and there should not be one. An
 * aggregate computed on the server is a second definition of "solved" to keep in step with the
 * first.
 *
 * The times are *first* solves rather than every attempt: that is what a result row stores, because
 * the first run at a puzzle is the one that measures anything. So "time spent" here is the sum of
 * first solves and is honestly less than the time actually spent — which is the number worth
 * showing, since the alternative would credit somebody for playing a grid they already knew.
 */
export function Stats({ playerName, playerId }: StatsProps) {
  const results = useAsync(
    () => (playerId ? api.getPlayerResults(playerId) : Promise.resolve([])),
    [playerId],
  );

  const shapes = useAsync(() => api.getGeometries(), []);
  const names = new Map((shapes.data ?? []).map((shape) => [shape.id, shape.name] as const));

  const rows = results.data ?? [];
  const summary = summarise(rows);

  // told apart the same way the history list does it: a label is not unique, and two rows reading
  // the same date that stand for different puzzles are two rows nobody can tell apart
  const recentNames = resultNames(summary.recent);

  return (
    <div className="app">
      <AppBar title="Statistics" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {!playerId && (
          <p className="muted pad-in">
            Nobody is keeping score on this device. Choose who is playing from the menu, and solves
            start being recorded.
          </p>
        )}
        {results.loading && <p className="muted pad-in">Loading…</p>}
        {results.error && <p className="banner error">{results.error}</p>}

        {playerId && !results.loading && rows.length === 0 && (
          <p className="muted pad-in">
            Nothing finished yet. A puzzle is recorded here the moment its last cell goes in
            correctly.
          </p>
        )}

        {rows.length > 0 && (
          <>
            <div className="figures">
              <Figure value={String(summary.puzzles)} label="puzzles solved" />
              <Figure value={formatDuration(summary.totalMs)} label="at the board" />
              <Figure value={formatDuration(summary.medianMs)} label="median solve time" />
              <Figure
                value={`${Math.round((summary.unaided / summary.puzzles) * 100)}%`}
                label="with no help"
              />
            </div>

            <h2 className="section-head">By difficulty</h2>
            <Breakdown counts={summary.byDifficulty} name={difficultyName} total={summary.puzzles} />

            <h2 className="section-head">By shape</h2>
            <Breakdown
              counts={summary.byShape}
              name={(id) => names.get(id) ?? id}
              total={summary.puzzles}
            />

            <h2 className="section-head">Lately</h2>
            <ul className="cards">
              {summary.recent.map((result, index) => (
                <li key={result.puzzleId}>
                  <div className="card row quiet">
                    <span className="card-text">
                      <span className="card-name">{recentNames[index]}</span>
                      <span className="card-blurb">
                        {formatDuration(result.elapsedMs)}
                        {describeHelpShort(result)}
                        {result.solves > 1 && ` · ${result.solves} times`}
                      </span>
                    </span>
                    <RatingTag label={resultRating(result)} />
                  </div>
                </li>
              ))}
            </ul>
          </>
        )}
      </div>
    </div>
  );
}

/** One big number with its caption. */
function Figure({ value, label }: { value: string; label: string }) {
  return (
    <div className="figure">
      <span className="figure-value">{value}</span>
      <span className="figure-label">{label}</span>
    </div>
  );
}

interface BreakdownProps {
  counts: Map<string, number>;
  name: (key: string) => string;
  total: number;
}

/**
 * A tally as bars, commonest first.
 *
 * Proportional to the largest row rather than to the total, so that a long tail is still readable:
 * against the total, four categories out of a hundred solves would be four slivers.
 */
function Breakdown({ counts, name, total }: BreakdownProps) {
  const rows = [...counts].sort(([, a], [, b]) => b - a);
  const most = rows[0]?.[1] ?? 1;

  if (rows.length === 0) {
    return <p className="muted pad-in">Nothing measured.</p>;
  }

  return (
    <ul className="tally">
      {rows.map(([key, count]) => (
        <li key={key}>
          <span className="tally-name">{name(key)}</span>
          <span className="bar-track">
            <span className="bar-fill" style={{ width: `${(count / most) * 100}%` }} />
          </span>
          <span className="tally-count" title={`${Math.round((count / total) * 100)}% of them`}>
            {count}
          </span>
        </li>
      ))}
    </ul>
  );
}

interface Summary {
  puzzles: number;
  totalMs: number;
  medianMs: number;
  unaided: number;
  byDifficulty: Map<string, number>;
  byShape: Map<string, number>;
  recent: PlayerResult[];
}

/**
 * Every number on the screen, in one pass.
 *
 * The solve time shown is the **median** rather than the mean, and that is not fussiness: a puzzle left
 * open on a tab for an hour is a real row with a real hour on it, and one of those moves a mean
 * across a hundred solves by half a minute. The median does not notice.
 */
function summarise(results: readonly PlayerResult[]): Summary {
  const byDifficulty = new Map<string, number>();
  const byShape = new Map<string, number>();
  let totalMs = 0;
  let unaidedCount = 0;

  for (const result of results) {
    totalMs += result.elapsedMs;
    // no hints, no checks and no filled marks: any of the three is having been helped
    if (unaided(result)) unaidedCount++;

    if (result.rating) {
      const word = difficultyWordOf(result.rating);
      byDifficulty.set(word, (byDifficulty.get(word) ?? 0) + 1);
    }

    if (result.geometryId) {
      byShape.set(result.geometryId, (byShape.get(result.geometryId) ?? 0) + 1);
    }
  }

  // a solve filed with no time on its clock is not a time anybody took, and would drag the median
  // down with it
  const times = results
    .map((result) => result.elapsedMs)
    .filter((ms) => ms > 0)
    .sort((a, b) => a - b);

  return {
    puzzles: results.length,
    totalMs,
    medianMs: times[Math.floor(times.length / 2)] ?? 0,
    unaided: unaidedCount,
    byDifficulty,
    byShape,
    recent: [...results]
      .sort((a, b) => Date.parse(b.lastSolvedAt) - Date.parse(a.lastSolvedAt))
      .slice(0, 8),
  };
}
