import { useEffect, useState } from 'react';
import { ApiError, api, type Collection, type RatingRun as Run } from '@multisudoku/shared';

interface RatingRunProps {
  collections: Collection[];
  /** Called when the run has rated something, so a listing showing ratings can re-read. */
  onProgress: () => void;
}

/** How often to ask while a run is going. It reports counters, not a stream, so this is cheap. */
const POLL_MS = 2000;

function duration(ms: number): string {
  const seconds = Math.round(ms / 1000);
  if (seconds < 60) return `${seconds}s`;
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes}m ${seconds % 60}s`;

  return `${Math.floor(minutes / 60)}h ${minutes % 60}m`;
}

/**
 * Rating the store, which is a job measured in days rather than seconds: three million puzzles at
 * tens of milliseconds each, and the 5-cross ones take seconds.
 *
 * So it is not a request you wait on. It reports progress, it can be stopped, and stopping loses
 * nothing — every rating is written as it is made and the queue is "what has no rating from this
 * catalogue", so starting again carries on from where it stopped.
 */
export function RatingRun({ collections, onProgress }: RatingRunProps) {
  const [run, setRun] = useState<Run | null>(null);
  const [scope, setScope] = useState('');
  const [error, setError] = useState<string | null>(null);

  // Poll while a run is going, and once on mount so a run started before this page loaded — or by
  // the CLI, or in another tab — is picked up rather than looking like nothing is happening.
  useEffect(() => {
    let cancelled = false;
    let timer: number | undefined;

    const poll = async () => {
      try {
        const next = await api.getRatingRun();
        if (cancelled) return;

        setRun((previous) => {
          if (previous && next.rated > previous.rated) onProgress();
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

  const running = run?.running ?? false;

  return (
    <section className="rating-run">
      <h3>Rate the store</h3>

      {error && <p className="error">{error}</p>}

      {!running && (
        <>
          <select value={scope} onChange={(e) => setScope(e.target.value)}>
            <option value="">Everything unrated</option>
            {collections.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
          <button onClick={() => void act(() => api.startRatingRun(scope || undefined))}>
            Start
          </button>
        </>
      )}

      {running && (
        <button onClick={() => void act(() => api.stopRatingRun())} disabled={run?.stopping}>
          {run?.stopping ? 'Stopping…' : 'Stop'}
        </button>
      )}

      {run && (run.running || run.outcome) && (
        <dl className="facts">
          <dt>Rated</dt>
          <dd>{run.rated.toLocaleString()}</dd>
          <dt>Left</dt>
          <dd>{run.remaining.toLocaleString()}</dd>
          <dt>Rate</dt>
          <dd>{run.perMinute.toLocaleString()} / min</dd>
          <dt>Cores</dt>
          <dd>{run.workers}</dd>
          <dt>Elapsed</dt>
          <dd>{duration(run.elapsedMs)}</dd>
          {run.outcome && !run.running && (
            <>
              <dt>Ended</dt>
              <dd>{run.outcome}</dd>
            </>
          )}
        </dl>
      )}

      {run?.error && <p className="error">{run.error}</p>}

      <p className="muted small">
        Runs on every core, and safe to stop and start again: each rating is kept as it is made, so a
        new run continues from where the last one left off rather than repeating it.
      </p>
    </section>
  );
}
