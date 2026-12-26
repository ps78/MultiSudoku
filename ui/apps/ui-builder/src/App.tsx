import { useCallback, useMemo, useState } from 'react';
import {
  ApiError,
  SudokuGrid,
  SymbolLegend,
  HostTag,
  ThemeToggle,
  api,
  candidatesById,
  countFilled,
  createdOn,
  createdTitle,
  emptyValues,
  givenIds,
  pdfFileName,
  puzzlePdf,
  puzzleTitle,
  savePdf,
  supportsColorMode,
  useAsync,
  useColorMode,
  useGridKeyboard,
  useLayout,
  useTheme,
  withValue,
  type AnalysisResult,
  type BuildResult,
  type CellTone,
  type DrawableCell,
  type Puzzle,
  type SolveResult,
  type SolveStep,
} from '@multisudoku/shared';
import { Inspector } from './Inspector';
import { Library } from './Library';
import { Accounts } from './Accounts';
import { ShapeEditor } from './ShapeEditor';

/**
 * How long an operation has to run before it is worth telling the user about.
 *
 * Describing a puzzle is a sub-50 ms round trip. A message that appears and vanishes within a
 * couple of frames reads as a glitch rather than as feedback, so short work stays silent.
 */
const BUSY_ANNOUNCE_DELAY_MS = 250;

/**
 * A puzzle named on the toolbar: its label if it has one, else its id.
 *
 * An id is a content hash and is styled as the machine string it is; a label is prose and is not.
 * One component so the three places the toolbar names a puzzle cannot come to disagree.
 */
function PuzzleName({ id, label }: { id: string; label?: string }) {
  const text = puzzleTitle({ id, label });

  return text === id ? <code className="pid">{id}</code> : <span className="plabel">{text}</span>;
}

/** Where a puzzle came from, which is what decides whether it can be edited. */
const NEW_COLLECTION_ID = 'my-puzzles';

type Source =
  /** Nothing opened: an empty board of the chosen geometry, not editable until New is pressed. */
  | { kind: 'none' }
  /** Opened from the library. Read-only, because it is a stored puzzle rather than a scratch pad. */
  | { kind: 'library'; id: string }
  /** Being laid out. `from` is the puzzle it was copied from, `savedAs` its id once stored. */
  | { kind: 'draft'; from: string | null; savedAs: string | null };

/**
 * The builder: a desktop tool for laying a puzzle out, running it through the solvers and looking
 * at how it was solved. Dense on purpose — it assumes a wide window and a mouse.
 *
 * Opening a stored puzzle and making one are deliberately different states. A puzzle in the library
 * is identified by its content, so typing into one would silently be a different puzzle than the id
 * on screen; opening one is therefore read-only, and **New** or **Copy** is how you get an editable
 * board.
 */
export function App() {
  const [geometryId, setGeometryId] = useState('cross5-9x9');
  const [puzzle, setPuzzle] = useState<Puzzle | null>(null);
  const [source, setSource] = useState<Source>({ kind: 'none' });
  const [targetCollectionId, setTargetCollectionId] = useState<string | null>(NEW_COLLECTION_ID);
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [showCandidates, setShowCandidates] = useState(true);
  const [solveResult, setSolveResult] = useState<SolveResult | null>(null);
  const [analysis, setAnalysis] = useState<AnalysisResult | null>(null);
  const [ratingSaved, setRatingSaved] = useState(false);
  const [buildResult, setBuildResult] = useState<BuildResult | null>(null);

  /** Cells the next Build should try first. Empty unless the user has been marking. */
  const [marked, setMarked] = useState<ReadonlySet<number>>(new Set());
  const [marking, setMarking] = useState(false);

  /**
   * The build in flight, or null. Held as state rather than in a ref because the toolbar reads it:
   * the Build button becomes Stop while one is running.
   */
  const [building, setBuilding] = useState<AbortController | null>(null);
  const [activeStep, setActiveStep] = useState<SolveStep | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  /** Bumped whenever something we did changed what is stored, so the library re-reads. */
  const [storeVersion, setStoreVersion] = useState(0);

  /**
   * Bumped when a shape is composed, edited or deleted, so the geometry picker and the board
   * re-read.
   *
   * The set of geometries used to be fixed for the life of the process and could be fetched once.
   * It grows now: a shape saved in the shape editor is registered in the running server, and a
   * picker that had read the list before that would be the one thing still claiming it does not
   * exist. It also *changes* now, which is why the board's layout watches this as well as the id.
   */
  const [geometryVersion, setGeometryVersion] = useState(0);

  /** The shape editor, which takes the whole working area while it is open. */
  /**
   * Which full-screen editor is open, if any.
   *
   * One value rather than a flag per screen: each takes the whole working area, so two of them being
   * open is not a state that means anything, and a pair of booleans is a way to end up in it.
   */
  const [overlay, setOverlay] = useState<'shapes' | 'accounts' | null>(null);

  const theme = useTheme();
  const colors = useColorMode();
  const geometries = useAsync(() => api.getGeometries(), [geometryVersion]);

  // The version reaches the layout too: a shape can be edited under the id it already has, and the
  // board is the one thing that would otherwise go on drawing the figure it had before.
  const layout = useLayout(geometryId, geometryVersion);

  /** Whether this geometry's alphabet is short enough to have a colour each. */
  const colorable = supportsColorMode(layout.data?.geometry.symbols ?? []);

  const readOnly = source.kind === 'library';
  const storedId = source.kind === 'library' ? source.id : source.kind === 'draft' ? source.savedAs : null;

  const values = puzzle?.values ?? (layout.data ? emptyValues(layout.data.geometry) : '');
  const givens = useMemo(() => (puzzle ? givenIds(puzzle) : new Set<number>()), [puzzle]);
  const candidates = useMemo(
    () => (puzzle && showCandidates ? candidatesById(puzzle) : new Map<number, string[]>()),
    [puzzle, showCandidates],
  );

  /** Cells the selected solve step touched, so a click in the inspector lights up the grid. */
  const tones = useMemo(() => {
    const map = new Map<number, CellTone>();
    for (const id of marked) map.set(id, 'marked');
    for (const change of activeStep?.changes ?? []) {
      map.set(change.cellId, activeStep?.type === 'Cell' ? 'changed' : 'highlight');
    }
    if (selectedId !== null && !map.has(selectedId)) map.set(selectedId, 'selected');
    return map;
  }, [activeStep, marked, selectedId]);

  const run = useCallback(async (label: string, work: () => Promise<void>) => {
    setError(null);

    const announce = window.setTimeout(() => setBusy(label), BUSY_ANNOUNCE_DELAY_MS);
    try {
      await work();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    } finally {
      window.clearTimeout(announce);
      setBusy(null);
    }
  }, []);

  const clearResults = () => {
    setSolveResult(null);
    setAnalysis(null);
    setActiveStep(null);
    setRatingSaved(false);
    setBuildResult(null);
  };

  /** Sends the current values back to the core so candidates and the solution state are refreshed. */
  const refresh = useCallback(
    (nextValues: string, name?: string) =>
      run('Reading', async () => {
        const described = await api.describe({
          geometryId,
          values: nextValues,
          name: name ?? puzzle?.name ?? 'untitled',
        });
        setPuzzle(described);
        clearResults();
      }),
    [geometryId, puzzle?.name, run],
  );

  const open = useCallback(
    (puzzleId: string) =>
      run('Opening', async () => {
        const loaded = await api.getPuzzle(puzzleId);
        setGeometryId(loaded.geometryId);
        setPuzzle(loaded);
        setSource({ kind: 'library', id: puzzleId });
        setSelectedId(null);
        clearResults();
      }),
    [run],
  );

  /** An empty board of the current geometry, editable. */
  const startNew = () => {
    if (!layout.data) return;
    setSource({ kind: 'draft', from: null, savedAs: null });
    setSelectedId(null);
    void refresh(emptyValues(layout.data.geometry), 'untitled');
  };

  /** The board as it stands, editable, no longer tied to the puzzle it came from. */
  const startCopy = () => {
    setSource({ kind: 'draft', from: storedId, savedAs: null });
    setSelectedId(null);
    clearResults();
  };

  const save = () =>
    run('Saving', async () => {
      if (!targetCollectionId) {
        setError('Choose a collection to save into first.');
        return;
      }

      const saved = await api.savePuzzle(targetCollectionId, { geometryId, values });
      setSource({ kind: 'draft', from: source.kind === 'draft' ? source.from : null, savedAs: saved.id });
      setStoreVersion((n) => n + 1);

      // A draft measured by Check has no identity to attach a rating to, so the server holds the
      // measurement until something gives it one — which is this. The rating comes back with the
      // saved puzzle, so the panel can stop saying the measurement is going to be lost.
      if (saved.rating) setRatingSaved(true);
    });

  /**
   * Clears the board when the puzzle on it has been deleted.
   *
   * Nothing else can: the board would go on showing a read-only puzzle whose id no longer resolves,
   * and Copy would be the only way out of it.
   */
  const forget = useCallback(
    (puzzleId: string) => {
      if (storedId !== puzzleId) return;

      setPuzzle(null);
      setSource({ kind: 'none' });
      setSelectedId(null);
      clearResults();
    },
    [storedId],
  );

  /**
   * Re-reads the puzzle on the board after it has been named in the library.
   *
   * The toolbar names what is open, and that name came with the puzzle when it was opened — so
   * without this it would go on showing the id after somebody had just given it a name, which reads
   * as the rename not having worked.
   */
  const relabelled = useCallback(
    (puzzleId: string) => {
      if (storedId !== puzzleId) return;

      void run('Reading', async () => {
        const loaded = await api.getPuzzle(puzzleId);
        setPuzzle((current) => (current ? { ...current, label: loaded.label } : loaded));
      });
    },
    [run, storedId],
  );

  const changeGeometry = useCallback((id: string) => {
    setGeometryId(id);
    setPuzzle(null);
    setSource({ kind: 'none' });
    setSelectedId(null);
    clearResults();
  }, []);

  /**
   * Marks or unmarks one cell, which is where the next clues Build places should go.
   *
   * Only an empty cell can be marked: a clue is already where it is going to be. Shared by the
   * click and the space key so the two cannot come to disagree about that.
   */
  const toggleMark = useCallback(
    (cellId: number) => {
      if (values[cellId] && values[cellId] !== '0') return;

      setMarked((previous) => {
        const next = new Set(previous);
        if (!next.delete(cellId)) next.add(cellId);
        return next;
      });
    },
    [values],
  );

  const onSelect = useCallback(
    (cell: DrawableCell) => {
      setSelectedId(cell.id);
      if (marking) toggleMark(cell.id);
    },
    [marking, toggleMark],
  );

  // arrow keys move the selection, symbol keys write, Backspace/Delete/0 clear. A stored puzzle
  // does not take writes, so the handlers do nothing there rather than the grid pretending.
  useGridKeyboard({
    layout: layout.data,
    selectedId,
    onSelect: setSelectedId,
    onPlace: useCallback(
      (symbol: string) => {
        if (!readOnly && selectedId !== null) void refresh(withValue(values, selectedId, symbol));
      },
      [readOnly, refresh, selectedId, values],
    ),
    onErase: useCallback(() => {
      if (!readOnly && selectedId !== null) void refresh(withValue(values, selectedId, null));
    }, [readOnly, refresh, selectedId, values]),

    // Space marks the selected cell, without having to turn Mark on first — the mode is for
    // sweeping a region with the mouse, the key is for picking cells out one at a time.
    onToggleCellMark: useCallback(() => {
      if (selectedId !== null) toggleMark(selectedId);
    }, [selectedId, toggleMark]),
  });

  /**
   * Counts the solutions and, if there is exactly one, measures how hard the puzzle is.
   *
   * The two used to be separate buttons, which let you rate a puzzle that was not a puzzle. A
   * difficulty for a grid with no solution is meaningless, and for one with several it is worse
   * than meaningless: the human solver uses techniques that assume a unique answer, so what it
   * reports about an ambiguous grid is not wrong so much as unfounded. So the rating only happens
   * once the puzzle is known to be proper.
   *
   * For a stored puzzle the rating is written against it, so it shows in every listing and leaves
   * the rating queue; a draft is only measured, because there is nothing yet to attach it to.
   */
  const check = () =>
    run('Checking', async () => {
      setBuildResult(null);
      setActiveStep(null);

      const solved = await api.solve({ geometryId, values });
      setSolveResult(solved);
      setAnalysis(null);
      setRatingSaved(false);

      if (solved.solutionCount !== 1) return;

      const rated = storedId ? await api.rate(storedId) : await api.analyze({ geometryId, values });
      setAnalysis(rated);
      setRatingSaved(storedId !== null);

      // a stored rating changes what the library shows, so make it re-read
      if (storedId !== null) setStoreVersion((n) => n + 1);
    });

  /**
   * Adds clues until the puzzle has exactly one solution, trying the marked cells first.
   *
   * The result is a new board rather than a change to a stored puzzle: adding a clue changes the
   * content, and content is identity, so what comes back is a different puzzle. It arrives as a
   * draft for that reason, whatever was open before.
   *
   * Runs as a job on the server, and can be stopped. Nothing bounds how long it takes — building an
   * empty three-grid figure up from nothing took half a minute, and the figure decides, not the
   * board — so a person who changes their mind has {@link stopBuild} rather than a window they have
   * to close.
   */
  const build = () => {
    const attempt = new AbortController();
    setBuilding(attempt);

    return run('Building', async () => {
      try {
        const result = await api.build(
          { geometryId, values, preferred: [...marked] },
          { signal: attempt.signal },
        );

        setBuildResult(result);
        setPuzzle(result.puzzle);
        setSolveResult(null);
        setAnalysis(null);
        setActiveStep(null);
        setRatingSaved(false);

        // the clues changed, so this is no longer the puzzle that was opened
        setSource({ kind: 'draft', from: storedId, savedAs: null });
      } catch (err) {
        // Somebody pressed Stop. That is not a failure and there is nothing to report: the board is
        // exactly as they left it, which is what stopping was for.
        if (!(err instanceof DOMException && err.name === 'AbortError')) throw err;
      } finally {
        setBuilding(null);
      }
    });
  };

  /**
   * Gives up on the build in flight.
   *
   * The client cancels the job as well as stopping the poll, so the server stops searching rather
   * than finishing an answer nobody is waiting for.
   */
  const stopBuild = () => building?.abort();

  const applySolution = () => {
    if (!solveResult || solveResult.solutionCount === 0 || readOnly) return;
    void refresh(solveResult.values);
  };

  /** What the open puzzle is, in full: its name if it has one, its id, and when it was stored. */
  const openTitle = [
    puzzle?.label ? `${puzzle.label} — ${storedId ?? ''}` : storedId ?? '',
    createdTitle(puzzle?.createdAt),
    'Stored puzzle — open read-only',
  ]
    .filter(Boolean)
    .join('\n');

  const summary = layout.data?.geometry.summary;

  /**
   * How many clues the puzzle has, which is the number that says what kind of puzzle it is.
   *
   * The same as the number of filled cells, and deliberately only shown once: the builder is an
   * authoring tool, so everything on the board is a clue. That stops being true the moment a
   * solution is put on the board, but describing that board hands every filled cell back as a
   * given, so nothing here could tell the difference — and two stats that always agree are one
   * stat and a distraction.
   */
  const clueCount = puzzle ? puzzle.givens.length : countFilled(values);

  /**
   * The difficulty to show, and whether it can be relied on.
   *
   * A rating measured in this session wins over the stored one — Check has just run, so its answer
   * is the newer of the two. A stored rating from an older technique catalogue is shown as what it
   * is rather than passed off as current.
   */
  const rating = useMemo(() => {
    if (analysis) {
      const d = analysis.difficulty;
      const label = d.solved
        ? `${d.level.toLowerCase()}${d.backtrackCount > 0 ? '+' : ''}`
        : 'machine';

      return { label, stale: false, title: 'Measured just now' };
    }

    if (puzzle?.rating) {
      return puzzle.rating.current
        ? { label: puzzle.rating.label, stale: false, title: 'Measured by the current technique catalogue' }
        : {
            label: puzzle.rating.label,
            stale: true,
            title: 'Measured against an older technique catalogue, so it may no longer hold',
          };
    }

    return { label: '(unrated)', stale: false, title: 'Press Check to measure it' };
  }, [analysis, puzzle?.rating]);

  /**
   * The board as an A4 PDF to print, the same page the player makes — the engine's candidates are
   * never drawn, in colours when the board is showing colours.
   *
   * Named by the label, else the corpus name, else the id: a hash on paper at least says which
   * puzzle it was. A board that was never stored has none of those and goes by its shape.
   */
  const printBoard = () => {
    if (!layout.data) return;

    const name = puzzleTitle(
      { id: storedId ?? layout.data.geometry.summary.name, label: puzzle?.label },
      puzzle?.name,
    );
    const today = new Date().toLocaleDateString(undefined, {
      day: 'numeric',
      month: 'long',
      year: 'numeric',
    });

    savePdf(
      puzzlePdf({
        layout: layout.data,
        values,
        givens,
        colorMode: colors.on,
        name,
        details: [today, analysis || puzzle?.rating ? rating.label : null],
      }),
      pdfFileName(name),
    );
  };

  /**
   * Whether the board's own controls should take a press.
   *
   * The editors replace the board and its row of controls goes with them, so this is mostly about
   * a job in flight; the overlay half is a guard for anything that reaches an action another way.
   */
  const boardBusy = busy !== null || overlay !== null;

  // One status line, always in the DOM at a fixed height. Anything that appears and disappears in
  // the flow above the board would resize the board with it, which is what made entering a digit
  // flicker: the message arrived and left again inside a few frames.
  const problem = error ?? layout.error;
  const status = problem ?? (busy ? `${busy}…` : null);
  const statusTone = problem ? 'error' : 'busy';

  return (
    <div className="app">
      {/* Two rows, split by what they act on. The top one is the application — which store, which
          shape, which screen — and stays put. The one under it is the board: what is on it, how it
          is drawn and what can be done to it, and it goes away with the board when an editor takes
          the working area. One row held all of it once, and a long puzzle name pushed the actions
          off the end of a 1080p screen. */}
      <header className="topbar">
        <h1>MultiSudoku Builder</h1>
        {/* Which backend answered. The builder is where getting this wrong costs most — every
            write on the board's toolbar goes somewhere, and run_builder.ps1 and
            run_builder_local.ps1 put the same UI in front of two very different stores. */}
        <HostTag />
        <label>
          Geometry
          <select
            value={geometryId}
            onChange={(e) => changeGeometry(e.target.value)}
            disabled={busy !== null}
          >
            {(geometries.data ?? []).map((g) => (
              <option key={g.id} value={g.id}>
                {g.name}
              </option>
            ))}
          </select>
        </label>
        {/* The same button both ways. The shape editor takes the whole working area, so the one
            control that put you there is the one place to look for the way back. */}
        <button
          onClick={() => setOverlay((open) => (open === 'shapes' ? null : 'shapes'))}
          disabled={busy !== null}
          title={
            overlay === 'shapes'
              ? 'Back to the library and the board (Esc)'
              : 'Compose a shape out of one or more grids, and keep it as a geometry to draw on'
          }
        >
          {overlay === 'shapes' ? '‹ Library' : 'Shapes…'}
        </button>
        <button
          onClick={() => setOverlay((open) => (open === 'accounts' ? null : 'accounts'))}
          disabled={busy !== null}
          title={
            overlay === 'accounts'
              ? 'Back to the library and the board'
              : 'Who may sign in to the player app, and what they are allowed to do'
          }
        >
          {overlay === 'accounts' ? '‹ Library' : 'Accounts…'}
        </button>

        <div className="spacer" />

        <ThemeToggle
          preference={theme.preference}
          resolved={theme.resolved}
          onCycle={theme.cycle}
        />
      </header>

      {overlay === null && (
        <div className="boardbar">
          {/* What is on the board. The one part of either row whose width depends on the data, so
              it is the part that gives way: a long name is cut short with an ellipsis rather than
              pushing the actions out of sight. */}
          <div className="identity">
            {source.kind === 'library' && (
              <span className="origin readonly" title={openTitle}>
                <PuzzleName id={source.id} label={puzzle?.label} />
                <span className="origin-note">read-only</span>
              </span>
            )}
            {source.kind === 'draft' && (
              <span className="origin draft">
                {source.savedAs ? (
                  <>
                    <span className="origin-note">saved</span>
                    <PuzzleName id={source.savedAs} label={puzzle?.label} />
                  </>
                ) : source.from ? (
                  <>
                    <span className="origin-note">copy of</span>
                    <PuzzleName id={source.from} />
                    <span className="origin-note">— unsaved</span>
                  </>
                ) : (
                  <span className="origin-note">new — unsaved</span>
                )}
              </span>
            )}
            {puzzle && <span className={`state state-${puzzle.state.toLowerCase()}`}>{puzzle.state}</span>}
            <span className="stat">
              {clueCount} {clueCount === 1 ? 'clue' : 'clues'}
              {summary ? ` of ${summary.cellCount}` : ''}
            </span>
            <span
              className={rating.stale ? 'stat rating stale' : 'stat rating'}
              title={rating.title}
            >
              {rating.label}
            </span>
            {/* Only for a puzzle that has one, which means one that is stored. A board being laid
                out has no date to show, and a blank where a date goes reads as a missing value. */}
            {puzzle?.createdAt && (
              <span className="stat muted" title={createdTitle(puzzle.createdAt)}>
                {createdOn(puzzle.createdAt)}
              </span>
            )}
          </div>

          {/* How the board is drawn. Changes nothing about the puzzle. */}
          <div className="group">
            <label className="check">
              <input
                type="checkbox"
                checked={showCandidates}
                onChange={(e) => setShowCandidates(e.target.checked)}
              />
              Candidates
            </label>
            <label
              className="check"
              title={
                colorable
                  ? 'Draw symbols as colours instead of glyphs. The alphabet is unchanged — the same keys write the same symbols.'
                  : 'This geometry has more symbols than there are colours to tell apart'
              }
            >
              <input
                type="checkbox"
                checked={colors.on && colorable}
                disabled={!colorable}
                onChange={colors.toggle}
              />
              Colours
            </label>
          </div>

          {/* Getting an editable board, and keeping it. */}
          <div className="group">
            <button onClick={startNew} disabled={boardBusy || !layout.data} title="An empty board">
              New
            </button>
            <button
              onClick={startCopy}
              disabled={boardBusy || !puzzle || source.kind === 'draft'}
              title="Edit a copy of what is on the board"
            >
              Copy
            </button>
            <button
              onClick={save}
              disabled={boardBusy || source.kind !== 'draft' || !targetCollectionId}
              title={targetCollectionId ? `Save into ${targetCollectionId}` : 'Choose a collection first'}
            >
              Save
            </button>
          </div>

          {/* Asking the engine about it. Mark sits here because it is an instruction to Build. */}
          <div className="group">
            <label
              className="check"
              title="Click empty cells to say where Build should put clues first. Space marks the selected cell whether or not this is on."
            >
              <input type="checkbox" checked={marking} onChange={(e) => setMarking(e.target.checked)} />
              Mark
            </label>
            {marked.size > 0 && (
              <button onClick={() => setMarked(new Set())} title="Forget the marked cells">
                {marked.size} marked ×
              </button>
            )}
            <button
              onClick={check}
              disabled={boardBusy || !layout.data}
              title="Count the solutions, and rate it if there is exactly one"
            >
              Check
            </button>
            {/* One button both ways, in the place the press came from. A build of an empty figure
                runs for as long as it runs, so the way out has to be where the way in was. */}
            <button
              onClick={building ? stopBuild : build}
              disabled={building === null && (boardBusy || !layout.data)}
              title={
                building
                  ? 'Give up on this build. The board stays exactly as it is.'
                  : 'Add clues until the puzzle has exactly one solution'
              }
            >
              {building ? 'Stop' : 'Build'}
            </button>
          </div>

          <div className="group">
            <button
              onClick={printBoard}
              disabled={!layout.data}
              title="Download the board as a PDF to print, without candidates"
            >
              Print
            </button>
          </div>
        </div>
      )}

      <div
        className={status ? `statusrow ${statusTone}` : 'statusrow'}
        role="status"
        aria-live="polite"
        title={status ?? undefined}
      >
        {status}
      </div>

      {overlay === 'accounts' ? (
        <Accounts onClose={() => setOverlay(null)} />
      ) : overlay === 'shapes' ? (
        <ShapeEditor
          currentGeometryId={geometryId}
          onUse={changeGeometry}
          onChanged={() => setGeometryVersion((n) => n + 1)}
          onClose={() => setOverlay(null)}
        />
      ) : (
      <div className="columns">
        <aside className="panel left">
          <Library
            openedId={storedId}
            boardGeometryId={geometryId}
            onOpen={(id) => void open(id)}
            onDeleted={forget}
            onLabelled={relabelled}
            targetCollectionId={targetCollectionId}
            onTargetChange={setTargetCollectionId}
            refreshToken={storeVersion}
          />
        </aside>

        <main className={readOnly ? 'board readonly' : 'board'}>
          {layout.loading && <p className="muted">Loading geometry…</p>}
          {layout.data && (
            <SudokuGrid
              layout={layout.data}
              values={values}
              givens={givens}
              candidates={candidates}
              tones={tones}
              selectedId={selectedId}
              colorMode={colors.on}
              onSelect={onSelect}
            />
          )}
          {/* colour mode takes the glyphs off the board, so something has to say which key is
              which colour — otherwise typing into it is guesswork */}
          {colors.on && colorable && layout.data && (
            <SymbolLegend
              symbols={layout.data.geometry.symbols}
              disabled={readOnly || selectedId === null}
              onPick={(symbol) => {
                if (!readOnly && selectedId !== null) void refresh(withValue(values, selectedId, symbol));
              }}
            />
          )}
        </main>

        <aside className="panel right">
          <Inspector
            solveResult={solveResult}
            analysis={analysis}
            storedRating={puzzle?.rating ?? null}
            buildResult={buildResult}
            ratingSaved={ratingSaved}
            activeStep={activeStep}
            onSelectStep={setActiveStep}
            onApplySolution={readOnly ? null : applySolution}
          />
        </aside>
      </div>
      )}
    </div>
  );
}
