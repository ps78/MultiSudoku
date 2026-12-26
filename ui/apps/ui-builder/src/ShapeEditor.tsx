import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  ApiError,
  BLOCK_SHAPES,
  DEFAULT_BLOCK_SIZE,
  DEFAULT_GRIDS,
  MAX_ABBREVIATION,
  MAX_GRIDS,
  MIN_GRIDS,
  api,
  blockShapeLabel,
  defaultAbbreviation,
  defaultOrigins,
  gridSize,
  moveGrid,
  normaliseShape,
  placeGrid,
  removeGrid,
  sameBlockSize,
  sameShape,
  setGridCount,
  shapeBlocks,
  shapeFromGeometry,
  shapeProblem,
  shapeStats,
  toComposedRequest,
  useAsync,
  type ComposedShape,
  type GeometrySummary,
  type Point,
} from '@multisudoku/shared';

/** Side of one cell in the svg's own units. Only the internal coordinate system. */
const CELL = 10;

/** The geometry the builder falls back to when the shape it was using is deleted. */
const FALLBACK_GEOMETRY_ID = 'standard-9x9';

interface ShapeEditorProps {
  /** What the builder is drawing now, so deleting it can hand it something else. */
  currentGeometryId: string;
  /** Make this shape the builder's geometry. */
  onUse: (geometryId: string) => void;
  /** The set of geometries changed, so the builder should re-read its picker. */
  onChanged: () => void;
  onClose: () => void;
}

/**
 * What the editor is working on: a shape that does not exist yet, or one that does.
 *
 * A saved shape keeps its id through an edit, the same way a renamed collection does, so the id is
 * the whole of the difference — it decides whether saving stores a new row or changes that one.
 *
 * The figure it was opened with is carried along because it is what says whether an edit has moved
 * anything. That is the question a shape with puzzles on it turns on: those puzzles are written in
 * cell-id order, so a grid moving re-numbers them, while a new name or short name costs them
 * nothing.
 *
 * What kind of shape it is does not appear here, and that is the point: a built-in and a composed
 * shape are edited by the same rules, and the only thing that narrows either is what is laid out on
 * it.
 */
type Subject =
  | { kind: 'new' }
  | { kind: 'saved'; id: string; name: string; opened: ComposedShape };

/** A drag in progress. Everything here is captured when the pointer goes down. */
interface Drag {
  index: number;
  /** Where the dragged grid was, so the move is absolute rather than accumulated. */
  startOrigin: Point;
  /** Where the pointer went down, in the svg's own units. */
  startPoint: { x: number; y: number };
  /** Client-to-user transform, held for the whole drag so the mapping cannot drift. */
  matrix: DOMMatrix;
  /**
   * The frame, frozen for the drag. The transform above is only good for the frame it was taken
   * from, so the drawing must not be allowed to rescale while a grid is under the cursor — which
   * is exactly what it would do as the figure grew.
   */
  bounds: Bounds;
}

interface Bounds {
  row: number;
  col: number;
  rows: number;
  cols: number;
}

/**
 * Composes a shape out of one or more grids: pick a base grid, say how many, drag them into place.
 *
 * What is saved is the shape and nothing else — no puzzle. A shape is a geometry, the figure that
 * puzzles are later laid out on, and it is worth naming and keeping once for the many puzzles built
 * on it. Saving one stores a row and registers it in the running server, so it turns up in the
 * builder's geometry picker without a restart.
 *
 * Every stored shape opens back onto the canvas when it is clicked, the built-in ones included: the
 * canvas is the one place in the app a figure can be looked at, and a list that hid most of the
 * figures from it was a list answering a different question than the one in front of it.
 *
 * **Every shape is editable the same way, and one thing narrows it: whether puzzles are laid out on
 * it.** A puzzle is a value string in cell-id order, so moving a grid re-numbers the cells and would
 * turn every stored puzzle of that shape into a different puzzle — that is what freezes a figure,
 * and what stops a shape being deleted. Where the shape came from is not a reason: a built-in
 * nothing uses is as free as one arranged this morning, and `standard-9x9` is protected by the
 * puzzles written against it rather than by its kind. Labels are never frozen at all, since nothing
 * reads them back.
 *
 * Everything here happens a block at a time, because an overlap has to be a union of whole blocks:
 * a grid nudged by a single cell would leave a shared cell in two different blocks, which is not a
 * geometry the engine or the renderer can make sense of. That is also why the figure is drawn as
 * blocks rather than as cells — nothing about the shape is lost by it, and a ten-grid 25x25 is 250
 * blocks to draw rather than six thousand cells.
 */
export function ShapeEditor({ currentGeometryId, onUse, onChanged, onClose }: ShapeEditorProps) {
  const [shape, setShape] = useState<ComposedShape>(() => ({
    blockSize: DEFAULT_BLOCK_SIZE,
    origins: defaultOrigins(DEFAULT_BLOCK_SIZE, DEFAULT_GRIDS),
  }));
  const [name, setName] = useState('');

  // Blank means "whatever the shape implies", which is what the placeholder says and what the
  // server does with a request that leaves it out.
  const [abbreviation, setAbbreviation] = useState('');

  /** Which shape is on the canvas: a new one, or one of the saved ones opened for editing. */
  const [subject, setSubject] = useState<Subject>({ kind: 'new' });
  const [selected, setSelected] = useState<number | null>(null);
  const [drag, setDrag] = useState<Drag | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  /**
   * What the last save did, or null.
   *
   * Worth a line now that saving does not close the editor: the panel looks the same afterwards,
   * and without this a button that worked and a button that did nothing are indistinguishable.
   */
  const [justSaved, setJustSaved] = useState<string | null>(null);
  const [reload, setReload] = useState(0);

  const svgRef = useRef<SVGSVGElement | null>(null);
  const rootRef = useRef<HTMLDivElement | null>(null);

  // Every stored shape, the built-in ones included: the canvas is where a figure is looked at, and
  // hiding the cross from the one list of shapes in the app only made it unlookable-at.
  const geometries = useAsync(() => api.getGeometries(), [reload]);
  const saved = geometries.data ?? [];

  // How many puzzles are laid out on each shape, which is the one thing that says whether its
  // figure can still be moved and whether it can be deleted. Asked of the store rather than of the
  // catalogue, which has never seen a puzzle.
  const usage = useAsync(() => api.getGeometryUsage(), [reload]);
  const puzzlesOn = (id: string) => usage.data?.find((u) => u.id === id)?.puzzleCount ?? 0;

  /** Whether the figure on the canvas is still the one the open shape was stored with. */
  const asOpened = subject.kind === 'saved' && sameShape(shape, subject.opened);

  /**
   * Why the shape on the canvas cannot be saved over the one it came from, or null.
   *
   * **One rule: puzzles fix the figure.** A puzzle is a value string in cell-id order, so moving a
   * grid re-numbers the cells and would quietly turn every stored puzzle of that shape into a
   * different puzzle. Nothing else locks a save — not where the shape came from, and never the
   * labels, which nothing reads back. So this returns null the moment the figure is still the one
   * that was opened, whatever shape it is.
   *
   * Saying it here is what stops the editor offering a button that always fails, and, just as much,
   * what stops it refusing an edit the server would have taken.
   */
  const locked = (() => {
    if (subject.kind !== 'saved' || asOpened) return null;

    const puzzles = puzzlesOn(subject.id);
    if (puzzles > 0) {
      return (
        `${puzzles} puzzle${puzzles === 1 ? ' is' : 's are'} stored on this shape, and moving a ` +
        'grid re-numbers every cell. Put the grids back where they were to rename it, delete those ' +
        'puzzles, or arrange a new shape instead.'
      );
    }

    return null;
  })();

  /**
   * The base grids the picker offers, plus the one on the canvas when it is not among them.
   *
   * The 6x6 cross is built from 3x2 blocks, the transpose of the 2x3 on offer, so opening it would
   * otherwise leave the picker showing a base grid the figure is not made of. An option nobody can
   * choose from scratch is the honest way to say what is being looked at.
   */
  const baseGrids = useMemo(
    () =>
      BLOCK_SHAPES.some((b) => sameBlockSize(b.blockSize, shape.blockSize))
        ? BLOCK_SHAPES
        : [...BLOCK_SHAPES, { blockSize: shape.blockSize, label: blockShapeLabel(shape.blockSize) }],
    [shape.blockSize],
  );

  const blocks = useMemo(() => shapeBlocks(shape), [shape]);
  const stats = useMemo(() => shapeStats(shape), [shape]);
  const problem = shapeProblem(shape);
  const size = gridSize(shape.blockSize);

  // Padded even when nothing is being dragged: the frame a drag is measured in has to be the frame
  // already on screen, or the drawing would rescale the moment the pointer went down.
  const bounds = drag?.bounds ?? pad(boundsOf(shape));

  /** The pointer's position in the svg's own units, through a transform taken once. */
  const toUser = (matrix: DOMMatrix, clientX: number, clientY: number) =>
    new DOMPoint(clientX, clientY).matrixTransform(matrix);

  const onPointerDown = (event: React.PointerEvent<SVGRectElement>, index: number) => {
    const svg = svgRef.current;
    const screen = svg?.getScreenCTM();
    if (!svg || !screen) return;

    const matrix = screen.inverse();

    const startOrigin = shape.origins[index];
    if (!startOrigin) return;

    setSelected(index);
    setDrag({
      index,
      startOrigin,
      startPoint: toUser(matrix, event.clientX, event.clientY),
      matrix,
      bounds: pad(boundsOf(shape)),
    });

    event.currentTarget.setPointerCapture(event.pointerId);

    // preventDefault stops the drag selecting the text in the panels, and it also stops the click
    // moving focus — so focus is moved here instead, or the arrow keys would go to the document
    rootRef.current?.focus();
    event.preventDefault();
  };

  const onPointerMove = (event: React.PointerEvent<SVGRectElement>) => {
    if (!drag) return;

    const now = toUser(drag.matrix, event.clientX, event.clientY);
    const blocksDown = Math.round((now.y - drag.startPoint.y) / CELL / shape.blockSize.row);
    const blocksRight = Math.round((now.x - drag.startPoint.x) / CELL / shape.blockSize.col);

    setShape((current) =>
      placeGrid(current, drag.index, {
        row: drag.startOrigin.row + blocksDown * current.blockSize.row,
        col: drag.startOrigin.col + blocksRight * current.blockSize.col,
      }),
    );
  };

  /** The figure comes back to the corner once the cursor lets go of it, not before. */
  const onPointerUp = () => {
    if (!drag) return;
    setDrag(null);
    setShape(normaliseShape);
  };

  /**
   * Escape leaves, wherever the focus is.
   *
   * On the window rather than on the panel, because the panel only has the focus once something in
   * it has been clicked — and somebody looking for the way out has most likely not clicked anything.
   * A press inside the name box is left alone: there, Escape means the box.
   */
  useEffect(() => {
    const leave = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return;
      if (event.target instanceof HTMLInputElement) return;

      onClose();
    };

    window.addEventListener('keydown', leave);
    return () => window.removeEventListener('keydown', leave);
  }, [onClose]);

  const onKeyDown = useCallback(
    (event: React.KeyboardEvent) => {
      // Both panels are inside the div this is on, so every key typed into the name box arrives
      // here too. The canvas keys are for the canvas — and the canvas is this div, which is what
      // the pointer handler focuses — so anything that reached a control of its own is that
      // control's. Without this, Backspace in the name box took the selected grid away and the
      // arrow keys walked it across the figure while you were trying to type.
      if (event.target !== event.currentTarget) return;

      if (selected === null) return;

      const steps: Record<string, [number, number]> = {
        ArrowUp: [-1, 0],
        ArrowDown: [1, 0],
        ArrowLeft: [0, -1],
        ArrowRight: [0, 1],
      };

      const step = steps[event.key];
      if (step) {
        setShape((current) => moveGrid(current, selected, step[0], step[1]));
        event.preventDefault();
        return;
      }

      if (event.key === 'Delete' || event.key === 'Backspace') {
        setShape((current) => removeGrid(current, selected));
        setSelected(null);
        event.preventDefault();
      }
    },
    [selected],
  );

  const attempt = async (work: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    setJustSaved(null);
    try {
      await work();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  /**
   * Puts a saved shape on the canvas.
   *
   * The figure is read back from the grids of the stored geometry rather than kept anywhere here:
   * `Grid.origin` is where the server says each grid sits, and it comes back in the order the row
   * lists them, which is the order that names them. Anything else would be a second copy of the
   * shape that could disagree with the stored one.
   *
   * Every stored shape opens, the built-in ones and the ones with puzzles on them included. What
   * may then be saved is {@link locked}'s business; being able to look at a shape is most of what
   * clicking it was for.
   */
  const open = (geometry: GeometrySummary) =>
    attempt(async () => {
      const stored = await api.getGeometry(geometry.id);
      const figure = shapeFromGeometry(stored);

      setShape(figure);
      setName(geometry.name);
      setAbbreviation(geometry.abbreviation);
      setSubject({
        kind: 'saved',
        id: geometry.id,
        name: geometry.name,
        opened: figure,
      });
      setSelected(null);
    });

  /** Back to a blank figure, tied to nothing. */
  const startNew = () => {
    setShape({
      blockSize: DEFAULT_BLOCK_SIZE,
      origins: defaultOrigins(DEFAULT_BLOCK_SIZE, DEFAULT_GRIDS),
    });
    setName('');
    setAbbreviation('');
    setSubject({ kind: 'new' });
    setSelected(null);
    setError(null);
    setJustSaved(null);
  };

  /**
   * Stores the figure: a new row, or the one it was opened from.
   *
   * **Saving keeps you here.** Editing shapes is a sitting-down job — arrange one, name it, look at
   * the next — and bouncing to the library after every save made it a one-edit-per-visit tool. What
   * changes is the canvas's own state: the shape is now a saved one, and the figure on screen is
   * the figure it was saved with, so the save button stops offering to save it again.
   *
   * The board is only handed a shape that has just been *composed*, because that is the one a person
   * has plainly arranged in order to draw on. Doing it for an edit would yank the board onto a
   * shape somebody was merely renaming.
   */
  const save = () =>
    attempt(async () => {
      const summary =
        subject.kind !== 'saved'
          ? await api.composeGeometry(toComposedRequest(shape, name.trim(), abbreviation))
          : // The figure is untouched, so this is a rename and only a rename — the one edit every
            // shape takes, the built-in ones included. Sending the whole figure back would be
            // asking the server to rebuild a recipe that, for a built-in, lives in code.
            asOpened
            ? await api.renameGeometry(subject.id, { name: name.trim(), abbreviation })
            : await api.updateGeometry(
                subject.id,
                toComposedRequest(shape, name.trim(), abbreviation),
              );

      const composed = subject.kind !== 'saved';

      // The list beside the canvas, the usage counts behind `locked`, and the builder's own picker
      // all have something new to read.
      setReload((n) => n + 1);
      onChanged();

      if (composed) onUse(summary.id);

      // The canvas now holds a saved shape whose figure is the saved one, so `asOpened` is true
      // again and the next Save is a rename until something moves.
      setSubject({
        kind: 'saved',
        id: summary.id,
        name: summary.name,
        opened: shape,
      });
      setJustSaved(composed ? `Saved as "${summary.name}".` : `Saved "${summary.name}".`);
    });

  /**
   * Deletes a saved shape.
   *
   * Asks first, like deleting a puzzle does: a shape is a named thing somebody arranged, and the
   * server only refuses one that still has puzzles on it — an unused one would otherwise go on a
   * single click next to the button that selects it.
   */
  const remove = (geometry: GeometrySummary) =>
    attempt(async () => {
      if (!window.confirm(`Delete the shape "${geometry.name}"? This cannot be undone.`)) return;

      await api.deleteGeometry(geometry.id);
      setReload((n) => n + 1);
      onChanged();

      // the canvas must not go on offering to save over a row that is gone
      if (subject.kind === 'saved' && subject.id === geometry.id) startNew();
      if (geometry.id === currentGeometryId) onUse(FALLBACK_GEOMETRY_ID);
    });

  return (
    <div className="shapes" ref={rootRef} onKeyDown={onKeyDown} tabIndex={-1}>
      <aside className="panel left">
        <div className="panel-head">
          <h2>{subject.kind === 'saved' ? subject.name : 'New shape'}</h2>
          {subject.kind === 'saved' && (
            <button onClick={startNew} disabled={busy} title="Start a new shape instead">
              New
            </button>
          )}
        </div>

        <label className="field">
          Base grid
          <select
            value={blockShapeLabel(shape.blockSize)}
            onChange={(e) => {
              const chosen = baseGrids.find((b) => b.label === e.target.value);
              if (!chosen) return;

              // A grid is as many blocks wide as a block is tall, so an arrangement cannot be
              // carried over: two 9x9s sharing their corner block are two 4x4s sharing nothing.
              setShape({
                blockSize: chosen.blockSize,
                origins: defaultOrigins(chosen.blockSize, shape.origins.length),
              });
              setSelected(null);
            }}
          >
            {baseGrids.map((b) => (
              <option key={b.label} value={b.label}>
                {b.label}
              </option>
            ))}
          </select>
        </label>

        <label className="field">
          Grids
          <select
            value={shape.origins.length}
            onChange={(e) => {
              setShape((current) => setGridCount(current, Number(e.target.value)));
              setSelected(null);
            }}
          >
            {Array.from({ length: MAX_GRIDS - MIN_GRIDS + 1 }, (_unused, i) => i + MIN_GRIDS).map(
              (count) => (
                <option key={count} value={count}>
                  {count === 1 ? '1 (a plain sudoku)' : count}
                </option>
              ),
            )}
          </select>
        </label>

        <dl className="facts">
          <dt>Figure</dt>
          <dd>
            {stats.extent.row} x {stats.extent.col} cells
          </dd>
          <dt>Cells</dt>
          <dd>{stats.cellCount}</dd>
          <dt>Shared</dt>
          <dd>{stats.sharedCount}</dd>
          <dt>Symbols</dt>
          <dd>{size}</dd>
        </dl>

        <p className="small muted">
          Drag a grid to move it, a block at a time. Click one and use the arrow keys to nudge it, or
          Delete to take it away.
        </p>

        <div className="panel-head">
          <h2>Shapes</h2>
        </div>
        {/* The catalogue always has the built-ins in it, so an empty list means the read is still in
            flight or has failed. "None yet." would be the one thing it cannot mean. */}
        {saved.length === 0 && (
          <p className="small muted">
            {geometries.error ?? (geometries.loading ? 'Reading the shapes…' : 'None yet.')}
          </p>
        )}
        <ul className="list">
          {saved.map((geometry) => {
            const puzzles = puzzlesOn(geometry.id);

            return (
            <li key={geometry.id} className="row-with-actions">
              {/* Clicking opens the shape on the canvas rather than selecting it for the board. The
                  board's geometry is the dropdown in the header; what this list sits beside is a
                  canvas, and a row next to a canvas that puts nothing on it reads as broken. */}
              <button
                className={
                  subject.kind === 'saved' && subject.id === geometry.id ? 'row active' : 'row'
                }
                onClick={() => void open(geometry)}
                disabled={busy}
                title={
                  `Open "${geometry.name}" — ${geometry.gridCount} x ${geometry.size}. ` +
                  (puzzles > 0
                    ? `${puzzles} puzzle${puzzles === 1 ? '' : 's'} on it, so it can be renamed ` +
                      'but not rearranged or deleted.'
                    : 'Nothing is laid out on it yet, so it can still be rearranged or deleted.')
                }
              >
                <span>{geometry.name}</span>
                {puzzles > 0 && (
                  <span className="muted" title="Puzzles stored on this shape">
                    {puzzles}
                  </span>
                )}
                {/* the abbreviation rather than the dimensions, because it is what the libraries
                    show for a puzzle of this shape and this is where you get to recognise it */}
                <span className="tag shape">{geometry.abbreviation}</span>
              </button>
              {/* Offered on every shape, and dead only while something is laid out on it — which
                  is the one thing that makes a shape un-deletable, since a puzzle is a value
                  string that means nothing without the figure it is written against. */}
              <button
                className="icon"
                onClick={() => void remove(geometry)}
                disabled={busy || puzzles > 0}
                title={
                  puzzles > 0
                    ? `${puzzles} puzzle${puzzles === 1 ? ' is' : 's are'} stored on this shape. ` +
                      'Delete those first, or keep the shape.'
                    : 'Delete this shape'
                }
              >
                ×
              </button>
            </li>
            );
          })}
        </ul>
      </aside>

      <main className="shape-canvas">
        <svg
          ref={svgRef}
          viewBox={`${bounds.col * CELL} ${bounds.row * CELL} ${bounds.cols * CELL} ${bounds.rows * CELL}`}
          role="img"
          aria-label="The shape being composed"
        >
          {/* the blocks of the figure: one rect each, shaded where two grids share it */}
          {blocks.map((block) => (
            <rect
              key={`${block.position.row},${block.position.col}`}
              x={block.position.col * CELL}
              y={block.position.row * CELL}
              width={shape.blockSize.col * CELL}
              height={shape.blockSize.row * CELL}
              className={block.gridIndices.length > 1 ? 'shape-block shared' : 'shape-block'}
            />
          ))}

          {/* one outline per grid, so which grid is which stays readable in an overlap */}
          {shape.origins.map((origin, index) => (
            <g key={index} className={index === selected ? 'shape-grid selected' : 'shape-grid'}>
              <rect
                x={origin.col * CELL}
                y={origin.row * CELL}
                width={size * CELL}
                height={size * CELL}
              />
              <text x={origin.col * CELL + CELL * 0.6} y={origin.row * CELL + CELL * 1.4}>
                {index + 1}
              </text>
            </g>
          ))}

          {/* transparent handles last, so a click lands on the grid drawn on top */}
          {shape.origins.map((origin, index) => (
            <rect
              key={`handle-${index}`}
              className="shape-handle"
              x={origin.col * CELL}
              y={origin.row * CELL}
              width={size * CELL}
              height={size * CELL}
              onPointerDown={(e) => onPointerDown(e, index)}
              onPointerMove={onPointerMove}
              onPointerUp={onPointerUp}
              onPointerCancel={onPointerUp}
            />
          ))}
        </svg>
      </main>

      <aside className="panel right">
        <div className="panel-head">
          <h2>{subject.kind !== 'saved' ? 'Save this shape' : 'Save your changes'}</h2>
        </div>

        {subject.kind === 'saved' && (
          <p className="small muted">
            Editing <code className="pid">{subject.id}</code>. The id does not change with the name,
            so anything already pointing at this shape goes on meaning it.
            {puzzlesOn(subject.id) > 0 &&
              ` ${puzzlesOn(subject.id)} puzzle${puzzlesOn(subject.id) === 1 ? ' is' : 's are'} ` +
                'laid out on it, so the figure is fixed — the names are not.'}
          </p>
        )}

        {/* Live for every shape there is. A label is not something a puzzle reads or a solver
            builds from, so there is no shape whose name is not the user's to choose — a built-in
            included, whose figure is fixed and whose name never was. */}
        <label className="field">
          Name
          <input
            value={name}
            placeholder="e.g. Twin nine"
            onChange={(e) => setName(e.target.value)}
          />
        </label>

        {/* What the libraries have room for. A puzzle row shows an id, a rating and this; the name
            does not fit, which is why a listing used to say nothing at all about the shape. */}
        <label className="field">
          Short name
          <input
            value={abbreviation}
            maxLength={MAX_ABBREVIATION}
            placeholder={defaultAbbreviation(shape)}
            onChange={(e) => setAbbreviation(e.target.value)}
          />
        </label>
        <p className="small muted">
          Up to {MAX_ABBREVIATION} characters, shown against every puzzle of this shape in the
          libraries. Left empty it becomes {defaultAbbreviation(shape)}. A name and a short name are
          labels no puzzle reads, so both can be changed on any shape for as long as it exists.
        </p>

        {locked && <p className="warn small">{locked}</p>}
        {problem && <p className="warn small">{problem}</p>}
        {error && <p className="error small">{error}</p>}
        {justSaved && !error && <p className="good small">{justSaved}</p>}

        <div className="shape-actions">
          <button
            onClick={() => void save()}
            disabled={busy || locked !== null || problem !== null || name.trim().length === 0}
            title={locked ?? 'Store the shape and draw on it'}
          >
            {busy ? 'Saving…' : subject.kind === 'saved' ? 'Save changes' : 'Save shape'}
          </button>
          {subject.kind === 'saved' && (
            <button
              onClick={startNew}
              disabled={busy}
              title="Leave this shape as it is and start a new one"
            >
              New shape
            </button>
          )}
          <button onClick={onClose} disabled={busy} title="Back to the library and the board (Esc)">
            ‹ Library
          </button>
        </div>

        <p className="small muted">
          A shape is stored on its own, without a puzzle. Once saved it is one of the geometries the
          builder offers, and puzzles laid out on it are saved like any other. One grid is a shape
          too — that is how to reach a 25x25, which the shapes it starts with do not go up to. Click
          any shape to put it on the canvas. Every one of them works the same way: with no puzzles
          on it a shape can be rearranged or deleted, and with puzzles on it the figure is fixed but
          the names are still yours.
        </p>
      </aside>
    </div>
  );
}

/** The figure's frame, in cells. */
function boundsOf(shape: ComposedShape): Bounds {
  const size = gridSize(shape.blockSize);
  const rows = shape.origins.map((o) => o.row);
  const cols = shape.origins.map((o) => o.col);
  const top = Math.min(...rows);
  const left = Math.min(...cols);

  return {
    row: top,
    col: left,
    rows: Math.max(...rows) + size - top,
    cols: Math.max(...cols) + size - left,
  };
}

/**
 * The frame with a cell's worth of air around it, so the outer stroke is not clipped.
 *
 * Only that much: a grid dragged past the frame is drawn anyway — the svg does not clip — so the
 * padding is breathing room rather than room to drag into.
 */
function pad(bounds: Bounds): Bounds {
  return {
    row: bounds.row - 1,
    col: bounds.col - 1,
    rows: bounds.rows + 2,
    cols: bounds.cols + 2,
  };
}
