import { useState } from 'react';
import {
  ApiError,
  api,
  type Collection,
  type MovePuzzlesRequest,
  type MovePuzzlesResult,
  type PuzzleFilter,
} from '@multisudoku/shared';

interface MovePuzzlesProps {
  /** The collection they are in now. */
  from: Collection;
  /** Every collection, so the ones that can be written to can be offered. */
  collections: Collection[];
  /**
   * What to move: the puzzles named, or everything a filter matches. The two ways somebody asks
   * for this — "this one" and "everything I am looking at" — and the server takes either.
   */
  what: { puzzleIds: string[] } | { matching: PuzzleFilter };
  /** How many that is, for the wording. */
  count: number;
  /** It landed: the listings on both sides, and the collection counts, have to re-read. */
  onDone: (result: MovePuzzlesResult, toName: string) => void;
  onCancel: () => void;
}

/**
 * What a move did, in a sentence.
 *
 * The three answers that are not "it worked" all look like a zero otherwise, and they mean
 * different things: nothing matched the filter, everything was filed there already, or some of it
 * was. A bare "Copied 0." is the one message a person cannot act on.
 */
export function describeMove(result: MovePuzzlesResult, toName: string): string {
  if (result.matched === 0) return 'Nothing here to move.';

  const already = result.matched - result.added;

  if (result.copied) {
    return result.added === 0
      ? `All ${result.matched} were in "${toName}" already.`
      : `Copied ${result.added} to "${toName}"` +
          (already > 0 ? `; ${already} were there already.` : '.');
  }

  return `Moved ${result.removed} to "${toName}"` +
    (already > 0 ? `, ${already} of which were there already.` : '.');
}

/**
 * Picking where some puzzles should go.
 *
 * **A collection is not a folder here**, and the form is shaped by that: a puzzle can be in any
 * number of collections, so moving is "add it there, drop it here" and copying is the first half on
 * its own. Copying is a real answer rather than a lesser one — it is the same puzzle in both places,
 * with the same id, label and ratings, not a second copy of it.
 *
 * That is also why copying is not optional out of an imported collection. Its membership is a
 * consequence of what was imported, so a puzzle taken out of one would be put back by the next
 * import; the form says so rather than offering a move that quietly comes undone later.
 */
export function MovePuzzles({ from, collections, what, count, onDone, onCancel }: MovePuzzlesProps) {
  // Only somewhere that can be written to, and never back into the collection they are in.
  const targets = collections.filter((c) => c.editable && c.id !== from.id);

  const [to, setTo] = useState(targets[0]?.id ?? '');

  // Out of an importer's collection there is nothing else on offer, so it starts on and stays on.
  const forced = !from.editable;
  const [copy, setCopy] = useState(forced);

  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = async () => {
    setError(null);
    setBusy(true);
    try {
      const request: MovePuzzlesRequest = { from: from.id, copy: copy || forced, ...what };
      const result = await api.movePuzzles(to, request);

      onDone(result, targets.find((c) => c.id === to)?.name ?? to);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const verb = copy || forced ? 'Copy' : 'Move';

  if (targets.length === 0) {
    return (
      <div className="move-puzzles">
        <p className="muted small">
          There is nowhere to put them: every other collection belongs to an importer. Make one with{' '}
          <strong>+</strong> above.
        </p>
        <button type="button" onClick={onCancel}>
          Close
        </button>
      </div>
    );
  }

  return (
    <form
      className="move-puzzles"
      onSubmit={(e) => {
        e.preventDefault();
        void submit();
      }}
    >
      <select
        value={to}
        aria-label="Move to"
        title="Where to put them. Only collections you own, since an importer's are not yours to add to."
        onChange={(e) => setTo(e.target.value)}
      >
        {targets.map((c) => (
          <option key={c.id} value={c.id}>
            {c.name}
          </option>
        ))}
      </select>

      <label
        className="muted small"
        title={
          forced
            ? `"${from.name}" belongs to an importer, so nothing can be taken out of it — the next import would put it straight back. The same puzzle can be in both collections at once.`
            : 'Leave them where they are as well. The same puzzle, in two collections.'
        }
      >
        <input
          type="checkbox"
          checked={copy || forced}
          disabled={forced}
          onChange={(e) => setCopy(e.target.checked)}
        />
        <span>{forced ? `Copy — nothing leaves "${from.name}"` : 'Leave a copy behind'}</span>
      </label>

      <div className="move-actions">
        <button type="submit" disabled={busy || to === ''}>
          {busy ? `${verb}ing…` : `${verb} ${count}`}
        </button>
        <button type="button" onClick={onCancel}>
          Cancel
        </button>
      </div>

      {error && <p className="error small">{error}</p>}
    </form>
  );
}
