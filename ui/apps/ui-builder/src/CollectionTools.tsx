import { useState } from 'react';
import {
  ApiError,
  api,
  type BulkLabelResult,
  type Collection,
  type LabelSeries,
  type PuzzleFilter,
} from '@multisudoku/shared';
import { MovePuzzles, describeMove } from './MovePuzzles';

/**
 * The schemes, and what each one writes.
 *
 * The example is a fixed date rather than the one in the box beside it: a live preview would be a
 * second copy of the server's formatting, and two copies of a format are two formats waiting to
 * disagree. What it is for is telling daily and weekly — which write the same kind of name — from
 * monthly, which does not.
 */
const SCHEMES: { value: LabelSeries; label: string; writes: string }[] = [
  { value: 'daily', label: 'Daily', writes: 'one a day, named 2026-03-14' },
  { value: 'weekly', label: 'Weekly', writes: 'one a week, named for the day it starts: 2026-03-14' },
  { value: 'monthly', label: 'Monthly', writes: 'one a month, named 2026 March' },
];

interface CollectionToolsProps {
  /** The collection these act on — the one whose puzzles are on show. */
  collection: Collection;
  /** Every collection, so a move has somewhere to offer. */
  collections: Collection[];
  /** The listing's current filter, which is what clearing takes and naming does not. */
  filter: PuzzleFilter;
  /** How many puzzles the filter is showing, for the asking. */
  visible: number;
  /** Whether anything is narrowing the listing, which changes what clearing means. */
  filtered: boolean;
  /** The rows that are ticked, by id. What a move acts on. */
  selected: string[];
  /** The rows on show, so all of them can be ticked at once. */
  shownIds: string[];
  onSelect: (puzzleIds: string[]) => void;
  /**
   * Puzzles were deleted. The board may be showing one of them, and a board pointing at a row that
   * is no longer there is the one state the app cannot recover from on its own.
   */
  onDeleted: (puzzleIds: string[]) => void;
  /** Something changed: the listing beside this, and anything showing a name, has to re-read. */
  onChanged: () => void;
}

/** Today, as the date input wants it. The likeliest start for a series somebody is filing now. */
function today(): string {
  return new Date().toISOString().slice(0, 10);
}

/**
 * Naming a whole collection at once, and taking the names off again.
 *
 * A label is what a person calls a puzzle and is normally typed one at a time. That stops being the
 * right shape of operation at about the point a collection is a year of dailies: the names are not
 * thought up one by one, they are a run of dates, and the only thing worth deciding is where the run
 * starts.
 *
 * The two halves are scoped differently, and the panel says so rather than leaving it to be
 * discovered:
 *
 * - **Naming** takes the whole collection and touches only the puzzles with no name. It is filling
 *   in gaps — a run of dates with the filter cut through it would number a collection in a way
 *   nothing afterwards could read — and a name somebody typed is never overwritten.
 * - **Clearing** takes exactly what the listing is showing, filters and all. Undoing a naming is an
 *   act of correction, and what you can see is what you meant.
 * - **Moving** is the odd one out: it takes the rows that were ticked rather than the filter. Where
 *   the other two are "do this to what I am looking at", filing is a judgement made puzzle by
 *   puzzle — you pick the ones that belong together, and the filter is how you found them rather
 *   than what you meant. A collection is not a folder either, so out of an imported collection the
 *   only thing on offer is a copy, and {@link MovePuzzles} says why.
 * - **Deleting** takes the ticked rows too, for the same reason moving does, and it is the one
 *   thing here that cannot be undone — so it asks first, and the asking says what goes.
 */
export function CollectionTools({
  collection,
  collections,
  filter,
  visible,
  filtered,
  selected,
  shownIds,
  onSelect,
  onDeleted,
  onChanged,
}: CollectionToolsProps) {
  const collectionId = collection.id;
  const collectionName = collection.name;

  const [naming, setNaming] = useState(false);
  const [moving, setMoving] = useState(false);

  const allShownPicked = shownIds.length > 0 && shownIds.every((id) => selected.includes(id));
  const [scheme, setScheme] = useState<LabelSeries>('daily');
  const [start, setStart] = useState(today);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);

  /** Runs one of the two, and reports what it did. Returns nothing when it was refused. */
  const attempt = async (
    work: () => Promise<BulkLabelResult>,
    said: (result: BulkLabelResult) => string,
  ): Promise<BulkLabelResult | undefined> => {
    setError(null);
    setDone(null);
    setBusy(true);
    try {
      const result = await work();
      setDone(said(result));
      onChanged();

      return result;
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));

      return undefined;
    } finally {
      setBusy(false);
    }
  };

  const applySeries = async () => {
    const result = await attempt(
      () => api.labelByDate(collectionId, { scheme, start }),
      (r) =>
        r.changed === 0
          ? 'Everything here already has a name.'
          : `Named ${r.changed}: ${r.first} … ${r.last}.`,
    );

    // The form stays up when it was refused — too many at once, or a date the server would not
    // take — because the thing to do next is change what is in it.
    if (result) setNaming(false);
  };

  const clear = () => {
    const what = filtered
      ? `the ${visible} puzzles the filter is showing`
      : `all ${visible} puzzles in "${collectionName}"`;

    if (!window.confirm(`Clear the names of ${what}? They go back to showing their ids.`)) return;

    return attempt(
      () => api.clearLabels(collectionId, filter),
      (r) => (r.changed === 0 ? 'Nothing here had a name.' : `Cleared ${r.changed}.`),
    );
  };

  /**
   * Deletes the ticked puzzles, one call each, after asking.
   *
   * There is no bulk delete on the server and this does not invent one: it is the same call the ×
   * beside a row makes, run down the list. That matters for what happens when one is refused — a
   * puzzle an importer owns is — because the ones before it are already gone. So it stops there,
   * says how far it got, and leaves the rest ticked: what is still on the list is what is still
   * there, and pressing again retries exactly that.
   *
   * The asking names the count rather than the puzzles. Ticking them is how they were chosen, they
   * are on show above the button, and a hundred ids in a confirm box is a wall nobody reads.
   */
  const deleteSelected = async () => {
    const many = selected.length;
    const message =
      `Delete ${many === 1 ? 'the 1 ticked puzzle' : `these ${many} ticked puzzles`}? ` +
      'Their ratings go with them and they leave every collection they are in, not just ' +
      `"${collectionName}". This cannot be undone.`;

    if (!window.confirm(message)) return;

    setError(null);
    setDone(null);
    setBusy(true);

    const gone: string[] = [];
    try {
      for (const puzzleId of selected) {
        await api.deletePuzzle(puzzleId);
        gone.push(puzzleId);
      }
      setDone(`Deleted ${gone.length}.`);
    } catch (err) {
      const said = err instanceof ApiError ? err.message : String(err);
      setError(
        gone.length === 0 ? said : `${said} — stopped after deleting ${gone.length} of ${many}.`,
      );
    } finally {
      setBusy(false);

      if (gone.length > 0) {
        onDeleted(gone);
        onSelect(selected.filter((id) => !gone.includes(id)));
        onChanged();
      }
    }
  };

  return (
    <div className="label-tools">
      {naming ? (
        <form
          className="label-series"
          onSubmit={(e) => {
            e.preventDefault();
            void applySeries();
          }}
        >
          <div className="label-series-row">
            <select
              value={scheme}
              title="How far apart the dates are"
              aria-label="Naming scheme"
              onChange={(e) => setScheme(e.target.value as LabelSeries)}
            >
              {SCHEMES.map((option) => (
                <option key={option.value} value={option.value}>
                  {option.label}
                </option>
              ))}
            </select>
            <input
              type="date"
              value={start}
              title="The date the first unnamed puzzle gets. The rest follow in the order they were made."
              aria-label="First date"
              onChange={(e) => setStart(e.target.value)}
            />
          </div>
          <div className="label-series-row">
            <button type="submit" disabled={busy || start === ''}>
              {busy ? 'Naming…' : 'Name'}
            </button>
            <button type="button" onClick={() => setNaming(false)}>
              Cancel
            </button>
          </div>
          <p className="muted small">
            {SCHEMES.find((option) => option.value === scheme)?.writes}. Puzzles that already have a
            name keep it.
          </p>
        </form>
      ) : (
        <div className="label-actions">
          <button
            disabled={busy}
            title={`Give every puzzle in "${collectionName}" that has no name yet a date. The ones already named are left alone, and the filter does not apply — a series with gaps cut through it is not a series.`}
            onClick={() => {
              setNaming(true);
              setDone(null);
              setError(null);
            }}
          >
            Name by date…
          </button>
          <button
            disabled={busy || visible === 0}
            title={
              filtered
                ? 'Take the names off the puzzles the filter is showing, and only those'
                : `Take the names off every puzzle in "${collectionName}"`
            }
            onClick={() => void clear()}
          >
            {filtered ? 'Clear names shown' : 'Clear all names'}
          </button>
        </div>
      )}

      {!naming && !moving && shownIds.length > 0 && (
        <div className="label-actions">
          {/* All of them means all of the ones on show. A collection is paged a hundred at a time,
              so ticking every row by hand is the thing this exists to spare; what it cannot do is
              tick the ones nobody has loaded, and saying "shown" rather than "all" is the honest
              way to put that. */}
          <label className="muted small pick-all" title="Tick every row on show">
            <input
              type="checkbox"
              checked={allShownPicked}
              ref={(box) => {
                // Some ticked but not all: neither state is true, and the box says so rather than
                // guessing which way the next click should go.
                if (box) box.indeterminate = selected.length > 0 && !allShownPicked;
              }}
              onChange={() => onSelect(allShownPicked ? [] : shownIds)}
            />
            <span>
              {selected.length > 0 ? `${selected.length} selected` : `Select all ${shownIds.length}`}
            </span>
          </label>
          <button
            disabled={busy || selected.length === 0}
            title={
              selected.length === 0
                ? 'Tick the puzzles to move first'
                : `Put the ${selected.length} ticked puzzles into another collection`
            }
            onClick={() => {
              setMoving(true);
              setDone(null);
              setError(null);
            }}
          >
            Move selected
          </button>
          {/* Only where a delete can succeed. The server refuses one out of an importer's
              collection — the next import would put it back — which is the same reason the × on a
              row is conditional, and offering a button whose every press is a refusal is worse
              than not offering it. */}
          {collection.editable && (
            <button
              disabled={busy || selected.length === 0}
              title={
                selected.length === 0
                  ? 'Tick the puzzles to delete first'
                  : `Delete the ${selected.length} ticked puzzles, and their ratings with them`
              }
              onClick={() => void deleteSelected()}
            >
              Delete selected
            </button>
          )}
        </div>
      )}

      {moving && (
        <MovePuzzles
          from={collection}
          collections={collections}
          what={{ puzzleIds: selected }}
          count={selected.length}
          onCancel={() => setMoving(false)}
          onDone={(result, toName) => {
            setMoving(false);
            setError(null);
            setDone(describeMove(result, toName));

            // The ticks meant those rows in that collection, and after a move that is not where
            // they are. Leaving them ticked would offer to move them out of it a second time.
            onSelect([]);
            onChanged();
          }}
        />
      )}

      {error && <p className="error small">{error}</p>}
      {done && <p className="muted small">{done}</p>}
    </div>
  );
}
