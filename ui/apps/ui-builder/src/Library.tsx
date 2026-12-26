import { useEffect, useState } from 'react';
import {
  ApiError,
  DIFFICULTY_FILTERS,
  NO_SCORE_RANGE,
  PUZZLE_SORTS,
  ScoreRangeFilter,
  api,
  createdTitle,
  describeRating,
  isLabelled,
  isScoreRangeSet,
  puzzleTitle,
  scoreFilterError,
  scoreRangeFilter,
  sortFilter,
  useAsync,
  usePuzzlePages,
  type Collection,
  type PuzzleSummary,
} from '@multisudoku/shared';
import { GenerateRun } from './GenerateRun';
import { CollectionTools } from './CollectionTools';
import { RatingRun } from './RatingRun';

/** Longest label the column takes. The server checks it too; this stops the trip. */
const MAX_LABEL = 128;

interface LibraryProps {
  /** Id of the puzzle currently open from the library, so its row can stay marked. */
  openedId: string | null;
  /** The shape on the board, which is what making puzzles starts out aimed at. */
  boardGeometryId: string;
  onOpen: (puzzleId: string) => void;
  /**
   * A puzzle was deleted. The board may be showing it, and a board pointing at a row that is no
   * longer there is the one state the app cannot recover from on its own.
   */
  onDeleted: (puzzleId: string) => void;
  /**
   * A puzzle was named or renamed. The board may be showing it, and the toolbar names what is open
   * — which would otherwise go on showing the name it had when it was opened.
   */
  onLabelled: (puzzleId: string) => void;
  /** Which collection a new puzzle is saved into. */
  targetCollectionId: string | null;
  onTargetChange: (collectionId: string) => void;
  /**
   * Bumped by the app when something it did changes what is stored — saving a puzzle, or rating
   * one. Without it a rating would be written and the row beside it would go on showing the old
   * label until something else happened to reload.
   */
  refreshToken: number;
}

/**
 * The stored puzzles, and the collections they sit in.
 *
 * Two labels can appear against a puzzle and they mean different things: a rating is what this
 * engine measured, and a claimed difficulty is whatever the corpus said before it looked. They
 * disagree often, and showing both is how you can tell.
 *
 * Only collections made here can be renamed, deleted or saved into. The imported ones belong to
 * their importer — renaming one would be undone the next time it ran.
 *
 * Difficulty, shape and total score narrow the listing rather than the collection list, so the count
 * beside a collection stays what the collection holds and the Load more button under the puzzles says
 * how many of them matched. All three are matched against the current technique catalogue only: a
 * rating from an older one is evidence about an older engine, and quietly counting it would be the
 * mislabelled file name all over again.
 *
 * A listing reads a hundred at a time and grows by a hundred a press. A collection of three million
 * is why it is paged at all, and a count of what was left out with no way to reach it is what made
 * the hundred-and-first puzzle a thing you had to filter your way to.
 */
export function Library({
  openedId,
  boardGeometryId,
  onOpen,
  onDeleted,
  onLabelled,
  targetCollectionId,
  onTargetChange,
  refreshToken,
}: LibraryProps) {
  const [collectionId, setCollectionId] = useState<string | null>(null);
  const [difficulty, setDifficulty] = useState('');
  const [geometryId, setGeometryId] = useState('');
  const [score, setScore] = useState(NO_SCORE_RANGE);
  const [sort, setSort] = useState('');
  const [editing, setEditing] = useState<string | null>(null);
  const [draftName, setDraftName] = useState('');

  /** The puzzle being named, and what it is being named. Null when none is. */
  const [labelling, setLabelling] = useState<string | null>(null);
  const [draftLabel, setDraftLabel] = useState('');

  /**
   * The puzzles ticked for moving or deleting, by id.
   *
   * Kept here rather than in the tools panel because the rows are what put things in it, and kept
   * as ids rather than as rows so that paging a hundred more into view does not lose what was
   * already ticked further up.
   */
  const [selected, setSelected] = useState<string[]>([]);
  const [adding, setAdding] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [reload, setReload] = useState(0);

  // A range with its floor above its ceiling is a typo, not a listing, and a score asked of the
  // puzzles no solve got through is a question with no answer. Say so rather than ask the server
  // something whose reply is a 400.
  const scoreError = scoreFilterError(difficulty, score, sort);

  // By name, not in the store's order, which is by id — and an id keeps whatever a collection was
  // first called, so a renamed one sat wherever its old name sorted. Sorted once here so the list,
  // the move form, the generator and the rating run all offer them in the same order.
  const collections = useAsync(
    async () =>
      (await api.getCollections()).sort((a, b) =>
        a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: 'base' }),
      ),
    [reload, refreshToken],
  );
  const geometries = useAsync(() => api.getGeometries(), []);

  // What a puzzle row says about its shape. The name does not fit in one, and the id says nothing
  // about it, so a collection holding several shapes used to be unreadable — which is exactly the
  // collection somebody filled themselves.
  const shapes = new Map((geometries.data ?? []).map((g) => [g.id, g] as const));

  // What the listing is asking for, minus the paging. Hoisted because clearing names acts on
  // exactly what is on show, and a second copy of this expression is how the two would drift apart.
  const shown = {
    difficulty: difficulty || undefined,
    geometry: geometryId || undefined,
    ...scoreRangeFilter(score),
    ...sortFilter(sort),
  };

  const puzzles = usePuzzlePages(
    collectionId && !scoreError
      ? (page, pageSize) =>
          api.getPuzzles({ collection: collectionId, ...shown, page, pageSize })
      : null,
    [collectionId, difficulty, geometryId, score.min, score.max, sort, reload, refreshToken],
  );

  const filtered =
    difficulty !== '' || geometryId !== '' || isScoreRangeSet(score) || sort !== '';

  // A tick means "this row, here". Changing the collection or the filter changes which rows those
  // are, and "Move selected (5)" over a listing showing two of them is a button nobody can check
  // before pressing. The ids would still be valid; what they no longer are is visible.
  useEffect(() => {
    setSelected([]);
  }, [collectionId, difficulty, geometryId, score.min, score.max, sort]);

  const toggleSelected = (puzzleId: string) =>
    setSelected((chosen) =>
      chosen.includes(puzzleId)
        ? chosen.filter((id) => id !== puzzleId)
        : [...chosen, puzzleId],
    );

  const refresh = () => setReload((n) => n + 1);

  const attempt = async (work: () => Promise<unknown>) => {
    setError(null);
    try {
      await work();
      refresh();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  };

  const createCollection = () =>
    attempt(async () => {
      const created = await api.createCollection({ name: draftName });
      setAdding(false);
      setDraftName('');
      onTargetChange(created.id);
    });

  const renameCollection = (id: string) =>
    attempt(async () => {
      await api.renameCollection(id, { name: draftName });
      setEditing(null);
      setDraftName('');
    });

  const deleteCollection = (collection: Collection) =>
    attempt(async () => {
      const message =
        collection.count === 0
          ? `Delete "${collection.name}"?`
          : `Delete "${collection.name}"? Its ${collection.count} puzzles are kept — only the ` +
            'collection goes.';

      if (!window.confirm(message)) return;

      await api.deleteCollection(collection.id);
      if (collectionId === collection.id) setCollectionId(null);
    });

  /**
   * Deletes a puzzle, with its ratings and its place in every collection.
   *
   * Asks first, and names the puzzle in the asking: the id is its identity, and it is the only
   * thing a person has to recognise it by. A puzzle an importer owns is refused by the server, and
   * the reason shows up in the panel like any other refusal.
   */
  const deletePuzzle = (puzzle: PuzzleSummary) =>
    attempt(async () => {
      const what = puzzle.name ? `"${puzzle.name}" (${puzzle.id})` : puzzle.id;
      if (!window.confirm(`Delete ${what}? Its rating goes with it. This cannot be undone.`)) return;

      await api.deletePuzzle(puzzle.id);
      onDeleted(puzzle.id);
    });

  /**
   * Names a puzzle, or clears the name when the box is left empty.
   *
   * Not refused for an imported puzzle, unlike deleting one: the label is the user's own column and
   * no import writes it, so there is nothing for the next one to undo.
   */
  const saveLabel = (puzzleId: string) =>
    attempt(async () => {
      await api.setPuzzleLabel(puzzleId, { label: draftLabel });
      setLabelling(null);
      setDraftLabel('');
      onLabelled(puzzleId);
    });

  const startRename = (collection: Collection) => {
    setEditing(collection.id);
    setDraftName(collection.name);
    setAdding(false);
  };

  return (
    <section className="library">
      <div className="panel-head">
        <h2>Library</h2>
        <button
          className="icon"
          title="New collection"
          onClick={() => {
            setAdding(true);
            setEditing(null);
            setDraftName('');
          }}
        >
          +
        </button>
      </div>

      <div className="filters">
        <select
          value={difficulty}
          title="Only puzzles the current technique catalogue rated at this level"
          onChange={(e) => setDifficulty(e.target.value)}
        >
          <option value="">Any difficulty</option>
          {DIFFICULTY_FILTERS.map((level) => (
            <option key={level} value={level}>
              {level}
            </option>
          ))}
        </select>
        <select
          value={geometryId}
          title="Only puzzles of this shape"
          onChange={(e) => setGeometryId(e.target.value)}
        >
          <option value="">Any shape</option>
          {(geometries.data ?? []).map((g) => (
            <option key={g.id} value={g.id}>
              {g.name}
            </option>
          ))}
        </select>
        <ScoreRangeFilter value={score} onChange={setScore} />
        {/* An order over a rating reaches only the puzzles that have one, so the count beside the
            listing narrows with it — which is the honest thing for it to do, and worth saying. */}
        <select
          value={sort}
          title="What order to list them in. The orders that read a rating — by difficulty, by what a solve cost — leave out the puzzles this catalogue has not rated; by name, by date and by clues reach all of them."
          onChange={(e) => setSort(e.target.value)}
        >
          {PUZZLE_SORTS.map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
        {filtered && (
          <button
            className="icon"
            title="Clear the filters"
            onClick={() => {
              setDifficulty('');
              setGeometryId('');
              setScore(NO_SCORE_RANGE);
              setSort('');
            }}
          >
            ×
          </button>
        )}
      </div>

      {scoreError && <p className="error small">{scoreError}</p>}

      {error && <p className="error">{error}</p>}
      {collections.loading && <p className="muted">Loading…</p>}
      {collections.error && <p className="error">{collections.error}</p>}

      {adding && (
        <form
          className="collection-edit"
          onSubmit={(e) => {
            e.preventDefault();
            void createCollection();
          }}
        >
          <input
            autoFocus
            value={draftName}
            placeholder="Collection name"
            onChange={(e) => setDraftName(e.target.value)}
          />
          <button type="submit" disabled={draftName.trim().length === 0}>
            Add
          </button>
          <button type="button" onClick={() => setAdding(false)}>
            Cancel
          </button>
        </form>
      )}

      <ul className="list">
        {(collections.data ?? []).map((c) => (
          <li key={c.id}>
            {editing === c.id ? (
              <form
                className="collection-edit"
                onSubmit={(e) => {
                  e.preventDefault();
                  void renameCollection(c.id);
                }}
              >
                <input
                  autoFocus
                  value={draftName}
                  onChange={(e) => setDraftName(e.target.value)}
                />
                <button type="submit" disabled={draftName.trim().length === 0}>
                  Save
                </button>
                <button type="button" onClick={() => setEditing(null)}>
                  Cancel
                </button>
              </form>
            ) : (
              <div className="row-with-actions">
                <button
                  className={collectionId === c.id ? 'row active' : 'row'}
                  disabled={c.count === 0}
                  onClick={() => setCollectionId(c.id === collectionId ? null : c.id)}
                  title={c.description ?? c.id}
                >
                  <span>{c.name}</span>
                  <span className="muted">{c.count}</span>
                </button>

                {c.editable && (
                  <>
                    <input
                      type="radio"
                      name="target-collection"
                      title="Save new puzzles here"
                      checked={targetCollectionId === c.id}
                      onChange={() => onTargetChange(c.id)}
                    />
                    <button className="icon" title="Rename" onClick={() => startRename(c)}>
                      ✎
                    </button>
                    <button
                      className="icon"
                      title="Delete"
                      onClick={() => void deleteCollection(c)}
                    >
                      ×
                    </button>
                  </>
                )}
              </div>
            )}

            {collectionId === c.id && (
              <CollectionTools
                collection={c}
                collections={collections.data ?? []}
                filter={shown}
                visible={puzzles.total}
                filtered={filtered}
                selected={selected}
                shownIds={puzzles.puzzles.map((p) => p.id)}
                onSelect={setSelected}
                onDeleted={(ids) => ids.forEach(onDeleted)}
                onChanged={() => {
                  refresh();
                  if (openedId) onLabelled(openedId);
                }}
              />
            )}

            {collectionId === c.id && (
              <ul className="list nested">
                {puzzles.loading && <li className="muted">Loading…</li>}
                {puzzles.error && <li className="error">{puzzles.error}</li>}
                {puzzles.puzzles.map((p) => {
                  const rating = describeRating(p);
                  const shape = shapes.get(p.geometryId);
                  const named = isLabelled(p);

                  // Everything there is to say about which puzzle this is. The id is here whether
                  // or not it is on show, because it is the identity and what a url carries.
                  const about = [
                    named ? `${puzzleTitle(p)} — ${p.id}` : p.id,
                    p.name ?? '',
                    createdTitle(p.createdAt),
                  ]
                    .filter(Boolean)
                    .join('\n');

                  return labelling === p.id ? (
                    <li key={p.id}>
                      <form
                        className="collection-edit"
                        onSubmit={(e) => {
                          e.preventDefault();
                          void saveLabel(p.id);
                        }}
                      >
                        <input
                          autoFocus
                          value={draftLabel}
                          maxLength={MAX_LABEL}
                          placeholder={p.id}
                          title="What to call this puzzle. Empty goes back to showing the id."
                          onChange={(e) => setDraftLabel(e.target.value)}
                          onKeyDown={(e) => {
                            if (e.key === 'Escape') setLabelling(null);
                          }}
                        />
                        <button type="submit">Save</button>
                        <button type="button" onClick={() => setLabelling(null)}>
                          Cancel
                        </button>
                      </form>
                    </li>
                  ) : (
                    <li key={p.id} className="row-with-actions">
                      {/* Ticking a row is not opening it, so it is its own control rather than a
                          mode the row button is in. Only offered where it leads somewhere: moving
                          out of an importer's collection is a copy, which is still worth doing. */}
                      <input
                        type="checkbox"
                        className="pick"
                        checked={selected.includes(p.id)}
                        aria-label={`Select ${puzzleTitle(p)}`}
                        title="Tick this to move or delete it with the others"
                        onChange={() => toggleSelected(p.id)}
                      />
                      <button
                        className={openedId === p.id ? 'row puzzle open' : 'row puzzle'}
                        onClick={() => onOpen(p.id)}
                        title={about}
                      >
                        {/* The label if it has one, else the id. An id is a content hash and says
                            nothing about the puzzle, so it is styled as the machine string it is
                            while a label is styled as the prose it is. */}
                        {named ? (
                          <span className="plabel">{puzzleTitle(p)}</span>
                        ) : (
                          <code className="pid">{p.id}</code>
                        )}
                        <span className="tag shape" title={shape?.name ?? p.geometryId}>
                          {shape?.abbreviation ?? p.geometryId}
                        </span>
                        {rating && (
                          <span
                            className={rating.claimed ? 'tag claimed' : 'tag'}
                            title={rating.title}
                          >
                            {rating.text}
                          </span>
                        )}
                      </button>
                      {/* Naming works on any puzzle, an imported one included: nothing but a person
                          writes the label, so no import undoes it. Deleting does not, which is why
                          only one of these two is conditional. */}
                      <button
                        className="icon"
                        title={named ? 'Rename this puzzle' : 'Give this puzzle a name'}
                        onClick={() => {
                          setLabelling(p.id);
                          setDraftLabel(p.label ?? '');
                        }}
                      >
                        ✎
                      </button>
                      {c.editable && (
                        <button
                          className="icon"
                          title="Delete this puzzle, and its rating with it"
                          onClick={() => void deletePuzzle(p)}
                        >
                          ×
                        </button>
                      )}
                    </li>
                  );
                })}
                {!puzzles.loading && puzzles.puzzles.length === 0 && (
                  <li className="muted">
                    {filtered ? 'Nothing here matches the filter.' : 'Nothing in this collection.'}
                  </li>
                )}
                {/* A count of what was left out is honest and useless on its own: the
                    hundred-and-first puzzle used to be unreachable except by narrowing the filter
                    until it came into view. */}
                {puzzles.hasMore && (
                  <li>
                    <button
                      className="row more"
                      disabled={puzzles.loadingMore}
                      onClick={puzzles.loadMore}
                      title="Read the next hundred"
                    >
                      <span>{puzzles.loadingMore ? 'Loading…' : 'Load more'}</span>
                      <span className="muted">
                        {puzzles.puzzles.length} of {puzzles.total}
                      </span>
                    </button>
                  </li>
                )}
              </ul>
            )}
          </li>
        ))}
      </ul>

      <GenerateRun
        geometryId={boardGeometryId}
        geometries={geometries.data ?? []}
        collections={collections.data ?? []}
        collectionId={targetCollectionId}
        onProgress={refresh}
        onOpen={onOpen}
      />

      <RatingRun collections={collections.data ?? []} onProgress={refresh} />
    </section>
  );
}
