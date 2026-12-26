import { useMemo } from 'react';
import { gridColor, symbolColors } from '../colors';
import type { Layout, DrawableCell } from '../layout';
import { candidatePitch, candidateSlot, gridOutlines, outlineStroke, valueAt } from '../layout';
import type { EvidenceRole, LinkKind } from '../types';

/** How a cell should be tinted, over and above the default. */
/**
 * `marked` is a cell a person has picked out — in the builder, one they want the next clues placed
 * in. It is the only tone that means something the engine did not decide, which is why it reads as
 * a deliberate colour rather than a wash.
 *
 * `foreign` is a cell of a board shared with a friend that only the friend may write in: set back
 * from the rest so that which half is yours can be seen at a glance, and not faded, because what the
 * friend writes there is half of what you are reasoning from.
 */
export type CellTone =
  | 'none'
  | 'selected'
  | 'peer'
  | 'highlight'
  | 'error'
  | 'changed'
  | 'marked'
  | 'foreign';

/** A line drawn between two candidates, as a chain diagram draws it. */
export interface GridLink {
  fromCellId: number;
  fromSymbol: string;
  toCellId: number;
  toSymbol: string;
  kind: LinkKind;
}

/** A house outlined on the board, so an argument about a row or a block can be seen. */
export interface GridBand {
  cellIds: readonly number[];
  role: EvidenceRole;
}

/**
 * What a flash is saying.
 *
 * - `place`: a value has just gone into this cell.
 * - `house`: this row, column or block has just been completed. Travels outwards from the cell that
 *   completed it, so a row lights up along its length rather than all at once.
 * - `right` / `wrong`: a check's verdict, over the whole board.
 * - `partner`: the other player on a shared board has just changed this cell.
 */
export type FlashKind = 'place' | 'house' | 'symbol' | 'right' | 'wrong' | 'partner';

/**
 * A moment of feedback on the board, which plays once and fades by itself.
 *
 * The animation is the stylesheet's — `.flash-<kind>` and its keyframes — and the timing is
 * {@link FLASH_MS}, written onto each element so that whoever takes a flash away again knows when
 * it has finished. Drawn at no opacity at all when there is no stylesheet for it, so a board in an
 * app that never animates one is not left wearing a tint.
 */
export interface BoardFlash {
  /** Unique per flash, so the same cells flashing twice in a row is two animations rather than one. */
  key: number;
  kind: FlashKind;
  /** The cells it lights. Not needed for a verdict, which is the whole figure. */
  cellIds?: readonly number[];
  /** Where a house's or a symbol's flash starts from: the cell whose value completed it. */
  originId?: number;
}

/** How long one cell's flash lasts, by kind. */
export const FLASH_MS: Record<FlashKind, number> = {
  place: 380,
  house: 560,
  symbol: 640,
  right: 800,
  wrong: 800,
  // longer than a move of your own: nobody pressed a key to be looking for it
  partner: 900,
};

/**
 * How long a house's flash takes to travel the length of a row.
 *
 * Per board rather than per cell: the step from one cell to the next is this over the house's
 * length, so a 4x4 and a 16x16 sweep in the same time — and a block, whose far corner is nearer
 * than the end of a row, is crossed at the same speed rather than stretched to the same duration.
 * That speed being the same for every house is what lets a cell where a row and a block cross light
 * up once rather than twice.
 */
export const HOUSE_SWEEP_MS = 300;

/**
 * How long a finished symbol's flash takes to reach its farthest copy.
 *
 * Over the flash's own reach rather than at a house's speed: a symbol's copies are spread over the
 * whole figure, and on a 5-cross the far corner is twenty cells away — at a row's pace the last of
 * them would light after the first had long gone out.
 */
export const SYMBOL_SWEEP_MS = 450;

/** How long a flash is on the board, from the moment it is added to the end of its last cell. */
export function flashLifetime(flash: Pick<BoardFlash, 'kind'>): number {
  const sweep = flash.kind === 'house' ? HOUSE_SWEEP_MS : flash.kind === 'symbol' ? SYMBOL_SWEEP_MS : 0;
  return FLASH_MS[flash.kind] + sweep;
}

/** What a callout is pointing at: the next step, or something on the board that is wrong. */
export type CalloutTone = 'hint' | 'error';

/**
 * Cells the board is pointing somebody at, ringed above everything else.
 *
 * A tint was all a hint used to get, and on a dark board one tinted cell among eighty is found by
 * searching rather than by looking. A ring over the grid lines can be seen at a glance, and it is
 * drawn in — landing on the cell from outside it, then pulsing — because movement is what takes the
 * eye somewhere it was not already looking. Unlike a flash it stays for as long as it is passed;
 * only its arrival moves, and that movement is the stylesheet's, so without one a ring is simply
 * there.
 */
export interface BoardCallout {
  /** Unique per showing, so asking again lands the rings again rather than leaving them be. */
  key: number;
  tone: CalloutTone;
  cellIds: readonly number[];
}

export interface SudokuGridProps {
  layout: Layout;
  /** One character per cell in cell-id order. */
  values: string;
  /** Cell ids that came with the puzzle and cannot be edited. */
  givens?: ReadonlySet<number>;
  /** Candidates the engine derived, drawn in empty cells in a muted colour. */
  candidates?: ReadonlyMap<number, string[]>;
  /**
   * The player's own marks. Drawn in the same slots as candidates but in the accent colour,
   * because they are a claim the player made rather than a fact the solver derived.
   */
  marks?: ReadonlyMap<number, readonly string[]>;
  /** Extra tinting per cell id; takes precedence over selection. */
  tones?: ReadonlyMap<number, CellTone>;
  /**
   * The part each cell plays in a technique's argument. Tints the whole cell in that role's
   * colour, under anything `tones` says.
   */
  cellRoles?: ReadonlyMap<number, EvidenceRole>;
  /**
   * The part individual candidates play, as cell id then symbol. This is the granularity the
   * techniques actually argue at — a cell is rarely involved as a whole — so it is what an
   * explanation mostly uses.
   */
  candidateRoles?: ReadonlyMap<number, ReadonlyMap<string, EvidenceRole>>;
  /** Houses to outline. */
  bands?: readonly GridBand[];
  /** Inferences to draw between candidates. */
  links?: readonly GridLink[];
  /** Cells to fade, so the ones that matter stand out. */
  dimmed?: ReadonlySet<number>;
  /** Feedback playing on the board right now. See {@link BoardFlash}. */
  flashes?: readonly BoardFlash[];
  /** Cells ringed above everything else until they are taken away. See {@link BoardCallout}. */
  callouts?: readonly BoardCallout[];
  selectedId?: number | null;
  onSelect?: (cell: DrawableCell) => void;
  /**
   * Draw symbols as colours rather than as glyphs: a filled patch for a value, a small filled
   * square in the candidate's own slot for a mark.
   *
   * Ignored for an alphabet longer than `MAX_COLOR_SYMBOLS`, where there are no longer sixteen
   * hues anybody could tell apart. Nothing about the puzzle changes — the alphabet is the same, and
   * a key still writes the symbol it always wrote.
   */
  colorMode?: boolean;
  /** Shade the cells that two grids share, so overlaps are visible at a glance. */
  showOverlaps?: boolean;
  /** Side of one cell in user units. Only affects the internal coordinate system. */
  cellSize?: number;
  /**
   * Draw onto a picture of the puzzle rather than as one: the scanner lays this over a photo of
   * the paper. No cell backgrounds and no lines — the paper has its own — so only what was asked
   * for is drawn: the values passed, marks, roles, bands, links and callouts. A faded cell is
   * washed over in white rather than made transparent, which would fade nothing. The figure fills
   * the view box exactly, with no margin for an outline it does not draw.
   *
   * **Paper is light whatever the theme**, so every colour is the light palette — the fallback in
   * each `var(…)` here, the way `print.ts` draws a PDF — and values and lines carry a white halo so
   * they read over print.
   */
  overlay?: boolean;
  className?: string;
}

/**
 * How far back a cell is faded when the diagram is pointing somewhere else.
 *
 * It has to be far enough that the cells not faded are obviously the subject, and near enough that
 * the faded ones are still a board. At 0.28 they were neither: the givens went to the edge of
 * legibility, and against anything but a flat panel the surface behind them came through the cell
 * and the faded board read as a second drawing.
 */
const DIMMED = 0.42;

/** Over a photo, a faded cell is paper washed over in white: the print under it goes grey. */
const PAPER_DIM = 'rgb(255 255 255 / 0.62)';
/** Over a photo, how much of a role's wash covers the cell — enough to see, not enough to hide print. */
const PAPER_TINT = 0.78;
const PAPER_HALO = '#ffffff';

/** A colour as the light palette has it: the fallback of a `var(--x, fallback)`, else itself. */
function lightColour(colour: string): string {
  const match = /^var\([^,]+,\s*(.+)\)$/.exec(colour);
  return match ? match[1]! : colour;
}

const TONE_FILL: Record<CellTone, string | null> = {
  none: null,
  selected: 'var(--cell-selected, #cfe3ff)',
  peer: 'var(--cell-peer, #eef4fd)',
  highlight: 'var(--cell-highlight, #fff2b8)',
  error: 'var(--cell-error, #ffd3d3)',
  changed: 'var(--cell-changed, #d5f5dd)',
  marked: 'var(--cell-marked, #f6dcff)',
  foreign: 'var(--cell-foreign, #e6e9ee)',
};

const FLASH_FILL: Record<FlashKind, string> = {
  place: 'var(--flash-place, rgb(47 111 208 / 0.5))',
  house: 'var(--flash-house, #ffd75e)',
  symbol: 'var(--flash-house, #ffd75e)',
  right: 'var(--flash-right, rgb(47 158 68 / 0.42))',
  wrong: 'var(--flash-wrong, rgb(224 49 49 / 0.42))',
  partner: 'var(--flash-partner, rgb(240 140 0 / 0.5))',
};

const CALLOUT_STROKE: Record<CalloutTone, string> = {
  hint: 'var(--callout-hint, #f08c00)',
  error: 'var(--callout-error, #e03131)',
};

/** One cell's part in a flash: which flash, and how long after it starts this cell lights up. */
interface CellFlash {
  key: number;
  kind: FlashKind;
  delay: number;
}

/**
 * The flashes that light single cells, sorted out per cell.
 *
 * A house's flash starts at its origin and reaches each cell after a delay that grows with the
 * straight-line distance from it — measured in the figure's own coordinates, which for a house is
 * the same as within its grid.
 */
function flashesByCell(layout: Layout, flashes: readonly BoardFlash[]): Map<number, CellFlash[]> {
  const byCell = new Map<number, CellFlash[]>();
  const step = HOUSE_SWEEP_MS / Math.max(1, layout.geometry.symbols.length - 1);

  for (const flash of flashes) {
    if (flash.kind === 'right' || flash.kind === 'wrong') continue;

    const origin = flash.originId === undefined ? undefined : layout.byId.get(flash.originId);
    const distanceTo = (cell: DrawableCell) =>
      origin ? Math.hypot(cell.position.row - origin.position.row, cell.position.col - origin.position.col) : 0;

    // a symbol's sweep is stretched over its own reach, so the farthest copy lights on time
    let pace = step;
    if (flash.kind === 'symbol') {
      const reach = Math.max(0, ...(flash.cellIds ?? []).map((id) => {
        const cell = layout.byId.get(id);
        return cell ? distanceTo(cell) : 0;
      }));
      pace = reach > 0 ? SYMBOL_SWEEP_MS / reach : 0;
    }

    for (const id of flash.cellIds ?? []) {
      const cell = layout.byId.get(id);
      if (!cell) continue;

      const entry = { key: flash.key, kind: flash.kind, delay: Math.round(distanceTo(cell) * pace) };

      const list = byCell.get(id);
      if (list) list.push(entry);
      else byCell.set(id, [entry]);
    }
  }

  return byCell;
}

/**
 * One colour per role, and the same one everywhere.
 *
 * Every technique's diagram is drawn from this table, which is what lets a reader learn the legend
 * once instead of once per technique. Each role has a foreground (the mark, the outline) and a
 * wash (the pill behind the mark, the cell tint) so the two can be used together without either
 * becoming unreadable.
 */
const ROLE_FG: Record<EvidenceRole, string | null> = {
  None: null,
  Pattern: 'var(--role-pattern, #2f6fd0)',
  SetA: 'var(--role-set-a, #1f8a70)',
  SetB: 'var(--role-set-b, #8a5cd6)',
  Pivot: 'var(--role-pivot, #b8560f)',
  Pincer: 'var(--role-pincer, #c2185b)',
  Fin: 'var(--role-fin, #a8620e)',
  Extra: 'var(--role-extra, #6b7280)',
  Target: 'var(--role-target, #c62828)',
  Placed: 'var(--role-placed, #1e7a3c)',
  Witness: 'var(--role-witness, #4c6b8a)',
};

const ROLE_WASH: Record<EvidenceRole, string | null> = {
  None: null,
  Pattern: 'var(--role-pattern-wash, #dbe8fa)',
  SetA: 'var(--role-set-a-wash, #d4efe7)',
  SetB: 'var(--role-set-b-wash, #e6dcf8)',
  Pivot: 'var(--role-pivot-wash, #fae0cc)',
  Pincer: 'var(--role-pincer-wash, #fadbe6)',
  Fin: 'var(--role-fin-wash, #fbe8cc)',
  Extra: 'var(--role-extra-wash, #e8eaed)',
  Target: 'var(--role-target-wash, #fadcdc)',
  Placed: 'var(--role-placed-wash, #d7f2e0)',
  Witness: 'var(--role-witness-wash, #dde6ef)',
};

/**
 * Draws any puzzle the core can describe.
 *
 * The renderer is geometry-agnostic: it places one rect per cell at the position the topology
 * gives it and thickens the edges the layout marked as block boundaries. A single 9x9 grid and a
 * 369-cell cross go through exactly the same code, which is the whole point of having the core
 * produce a real topology rather than having each view work the shape out for itself. The same
 * holds for the annotation layers: a band is outlined by the rule that draws block borders, so a
 * row band comes out right on a cross without the renderer knowing what a cross is.
 */
export function SudokuGrid({
  layout,
  values,
  givens,
  candidates,
  marks,
  tones,
  cellRoles,
  candidateRoles,
  bands,
  links,
  dimmed,
  flashes,
  callouts,
  selectedId = null,
  onSelect,
  colorMode = false,
  showOverlaps = true,
  cellSize = 10,
  overlay = false,
  className,
}: SudokuGridProps) {
  const { cells, rows, cols } = layout;
  // over a photo, the light palette whatever the theme; see `overlay`
  const ink = <T extends string | null>(colour: T): T => (overlay && colour ? lightColour(colour) : colour) as T;
  // and a white rim round what is drawn over print, so a digit or a line is never lost in it — in
  // proportion to the glyph, or a candidate's rim swallows it
  const haloOf = (width: number) =>
    overlay
      ? { stroke: PAPER_HALO, strokeWidth: width, paintOrder: 'stroke' as const, strokeLinejoin: 'round' as const }
      : {};
  const halo = haloOf(cellSize * 0.06);
  const markHalo = haloOf(cellSize * 0.025);

  // candidates are laid out on a square-ish subgrid sized to the symbol count
  const candidateCols = useMemo(
    () => Math.ceil(Math.sqrt(layout.geometry.symbols.length)),
    [layout.geometry.symbols.length],
  );

  // null when the alphabet is longer than there are colours to tell apart, which is also what
  // turns colour mode back off for such a board rather than drawing it unreadably
  const colors = useMemo(
    () => (colorMode ? symbolColors(layout.geometry.symbols) : null),
    [colorMode, layout.geometry.symbols],
  );

  const thin = cellSize * 0.04;
  const thick = cellSize * 0.09;
  const outline = cellSize * 0.18;
  const band = cellSize * 0.09;
  const pad = overlay ? 0 : outline;
  // a single grid's outline is the figure's, so it is a block border drawn heavier; several grids
  // get one colour each, laid out by `gridOutlines`
  const outlines = useMemo(() => gridOutlines(layout.geometry), [layout.geometry]);
  const single = layout.geometry.grids.length === 1 ? layout.geometry.grids[0] : undefined;

  const cellFlashes = useMemo(() => flashesByCell(layout, flashes ?? []), [flashes, layout]);
  const verdicts = flashes?.filter((flash) => flash.kind === 'right' || flash.kind === 'wrong');
  // a lit cell is a tile inside its cell rather than the whole of it, so the grid lines stay put
  // and a row lighting up reads as a run of cells rather than one bar
  const flashInset = cellSize * 0.05;
  const flashRing = cellSize * 0.1;
  // inside the cell rather than on its edge, so two neighbours' rings sit side by side instead of
  // drawing one thick bar between them
  const calloutWidth = cellSize * 0.11;
  const calloutInset = calloutWidth / 2 + cellSize * 0.03;
  const selectionWidth = cellSize * 0.08;

  /**
   * One cell's flashes. Under the value as a filled tile, ordinarily: the value is what has just
   * gone in, and a flash that hid it would hide the one thing the player wants to see.
   *
   * In colour mode that tile would be lost. A clue's patch covers nearly the whole cell, so a row
   * completed through three clues would light up with gaps in it — and drawing the tile over the
   * patch instead would recolour the value, which in colour mode *is* the colour. So there the flash
   * is a ring over the value: it frames the patch and changes nothing inside it.
   */
  const cellFlashTiles = (cellId: number, x: number, y: number) => {
    const inset = colors ? flashInset + flashRing / 2 : flashInset;

    return cellFlashes.get(cellId)?.map((flash) => (
      <rect
        key={flash.key}
        className={`flash flash-${flash.kind}`}
        x={x + inset}
        y={y + inset}
        width={cellSize - inset * 2}
        height={cellSize - inset * 2}
        rx={cellSize * 0.12}
        fill={colors ? 'none' : FLASH_FILL[flash.kind]}
        stroke={colors ? FLASH_FILL[flash.kind] : undefined}
        strokeWidth={colors ? flashRing : undefined}
        opacity={0}
        pointerEvents="none"
        style={{
          animationDuration: `${FLASH_MS[flash.kind]}ms`,
          animationDelay: `${flash.delay}ms`,
        }}
      />
    ));
  };

  return (
    <svg
      className={className}
      viewBox={`${-pad} ${-pad} ${cols * cellSize + pad * 2} ${rows * cellSize + pad * 2}`}
      role="img"
      aria-label={layout.geometry.summary.name}
      style={{
        width: '100%',
        height: '100%',
        display: 'block',
        touchAction: 'manipulation',
        // a band on the figure's edge is half outside a view box with no margin
        overflow: overlay ? 'visible' : undefined,
      }}
    >
      {cells.map((cell) => {
        const x = cell.position.col * cellSize;
        const y = cell.position.row * cellSize;
        const symbol = valueAt(values, cell.id);
        const tone = tones?.get(cell.id) ?? (cell.id === selectedId ? 'selected' : 'none');
        const role = cellRoles?.get(cell.id);
        const fill =
          TONE_FILL[tone] ??
          (role ? ROLE_WASH[role] : null) ??
          (showOverlaps && cell.shared ? 'var(--cell-overlap, #f4f1ea)' : 'var(--cell-bg, #ffffff)');
        // a filled cell shows neither; otherwise show the union, with the player's own marks
        // taking the accent colour where the two overlap
        const ownMarks = symbol === null ? marks?.get(cell.id) : undefined;
        const derived = symbol === null ? candidates?.get(cell.id) : undefined;
        const smallSymbols =
          ownMarks || derived
            ? [...new Set([...(ownMarks ?? []), ...(derived ?? [])])]
            : undefined;
        const roles = candidateRoles?.get(cell.id);
        // over a photo: nothing where there is nothing to say, so the paper shows
        const paperFill = dimmed?.has(cell.id)
          ? PAPER_DIM
          : ink((tone !== 'none' ? TONE_FILL[tone] : null) ?? (role ? ROLE_WASH[role] : null)) ?? 'none';

        return (
          <g
            key={cell.id}
            // what a caller can find a cell by on the page — the player brings a hint's into view
            data-cell-id={cell.id}
            opacity={dimmed?.has(cell.id) && !overlay ? DIMMED : 1}
            onPointerDown={onSelect ? () => onSelect(cell) : undefined}
            style={{ cursor: onSelect ? 'pointer' : 'default' }}
          >
            {overlay ? (
              <rect
                x={x}
                y={y}
                width={cellSize}
                height={cellSize}
                fill={paperFill}
                fillOpacity={dimmed?.has(cell.id) ? 1 : PAPER_TINT}
              />
            ) : (
              <rect
                x={x}
                y={y}
                width={cellSize}
                height={cellSize}
                fill={fill}
                stroke="var(--line-thin, #c8ccd4)"
                strokeWidth={thin}
              />
            )}

            {!colors && cellFlashTiles(cell.id, x, y)}

            {/* A value is a glyph, or — in colour mode — a patch of that symbol's colour. A clue
                fills the cell nearly edge to edge; something entered is a smaller rounded chip, so
                the two are still told apart without a bold weight to do it with. Both leave a
                margin, which is what keeps the tone underneath visible as a ring. */}
            {symbol !== null && colors?.get(symbol) && (
              <rect
                x={x + cellSize * (givens?.has(cell.id) ? 0.06 : 0.18)}
                y={y + cellSize * (givens?.has(cell.id) ? 0.06 : 0.18)}
                width={cellSize * (givens?.has(cell.id) ? 0.88 : 0.64)}
                height={cellSize * (givens?.has(cell.id) ? 0.88 : 0.64)}
                rx={givens?.has(cell.id) ? 0 : cellSize * 0.16}
                fill={colors.get(symbol)}
              />
            )}

            {symbol !== null && !colors?.get(symbol) && (
              <text
                x={x + cellSize / 2}
                y={y + cellSize / 2}
                textAnchor="middle"
                dominantBaseline="central"
                fontSize={cellSize * 0.62}
                fontWeight={givens?.has(cell.id) ? 700 : 400}
                fill={ink(
                  givens?.has(cell.id)
                    ? 'var(--text-given, #1a1d23)'
                    : 'var(--text-entered, #2f6fd0)',
                )}
                {...halo}
                style={{ userSelect: 'none' }}
              >
                {symbol}
              </text>
            )}

            {smallSymbols?.map((mark) => {
              const slot = candidateSlot(layout, mark, cellSize, candidateCols);
              if (!slot) return null;

              const isOwn = ownMarks?.includes(mark) ?? false;
              const markRole = roles?.get(mark);
              // the glyph keeps its size; a pill is sized to the slot pitch so neighbours do not
              // run into each other now the slots are closer together
              const step = cellSize / candidateCols;
              const pitch = candidatePitch(cellSize, candidateCols);
              const markColor = colors?.get(mark);

              // In colour mode a mark is a small square of the same colour the value would be, in
              // the slot that symbol always occupies — so the position says which symbol it is even
              // where two colours are close, exactly as the digit's position does. The player's own
              // marks are larger and solid; what the solver merely derived stays faint.
              //
              // A candidate an explanation is pointing at sits in the same role pill a glyph gets,
              // and is drawn solid and a size down so the pill shows round it as a ring. A stroke
              // on the square itself was all it used to get, and at a third of a grid line nobody
              // could tell the candidate that goes from the ones that stay.
              if (markColor) {
                const side = markRole ? pitch * 0.56 : step * (isOwn ? 0.62 : 0.46);

                return (
                  <g key={mark}>
                    {markRole && ROLE_WASH[markRole] && (
                      <rect
                        x={x + slot.x - pitch * 0.46}
                        y={y + slot.y - pitch * 0.46}
                        width={pitch * 0.92}
                        height={pitch * 0.92}
                        rx={pitch * 0.24}
                        fill={ROLE_WASH[markRole] ?? 'none'}
                        stroke={ROLE_FG[markRole] ?? 'none'}
                        strokeWidth={thin * 1.6}
                      />
                    )}
                    <rect
                      x={x + slot.x - side / 2}
                      y={y + slot.y - side / 2}
                      width={side}
                      height={side}
                      rx={step * 0.1}
                      fill={markColor}
                      opacity={isOwn || markRole ? 1 : 0.5}
                    />
                  </g>
                );
              }

              return (
                <g key={mark}>
                  {markRole && ROLE_WASH[markRole] && (
                    <rect
                      x={x + slot.x - pitch * 0.46}
                      y={y + slot.y - pitch * 0.46}
                      width={pitch * 0.92}
                      height={pitch * 0.92}
                      rx={pitch * 0.24}
                      fill={ink(ROLE_WASH[markRole]) ?? 'none'}
                      stroke={ink(ROLE_FG[markRole]) ?? 'none'}
                      strokeWidth={thin * 0.8}
                    />
                  )}
                  <text
                    x={x + slot.x}
                    y={y + slot.y}
                    textAnchor="middle"
                    dominantBaseline="central"
                    fontSize={step * (markRole || isOwn ? 0.8 : 0.72)}
                    fontWeight={markRole || isOwn ? 700 : 400}
                    fill={ink(
                      (markRole ? ROLE_FG[markRole] : null) ??
                      (isOwn ? 'var(--text-mark, #2f6fd0)' : 'var(--text-candidate, #8a93a3)'),
                    )}
                    {...(markRole ? {} : markHalo)}
                    style={{ userSelect: 'none' }}
                  >
                    {mark}
                  </text>
                </g>
              );
            })}

            {colors && cellFlashTiles(cell.id, x, y)}
          </g>
        );
      })}

      {/* A verdict is the whole board, over the values as well as the cells: in colour mode a clue
          covers nearly all of its cell, and a tint underneath would show as a hairline. Under the
          borders, so the figure keeps its shape through it. One group fading rather than a cell at
          a time, so it is one animation and the cells' edges never double up where they meet. It
          must not take a tap meant for the cell underneath. */}
      {verdicts?.map((flash) => (
        <g
          key={flash.key}
          className={`flash flash-${flash.kind}`}
          fill={FLASH_FILL[flash.kind]}
          opacity={0}
          pointerEvents="none"
          style={{ animationDuration: `${FLASH_MS[flash.kind]}ms` }}
        >
          {cells.map((cell) => (
            <rect
              key={cell.id}
              x={cell.position.col * cellSize}
              y={cell.position.row * cellSize}
              width={cellSize}
              height={cellSize}
            />
          ))}
        </g>
      ))}

      {/* block and outline strokes are drawn last so they sit above every cell rect — but not over a
          photo, which has lines of its own */}
      {!overlay && <g stroke="var(--line-thick, #1a1d23)" strokeWidth={thick} strokeLinecap="square">
        {cells.flatMap((cell) => {
          const x = cell.position.col * cellSize;
          const y = cell.position.row * cellSize;
          const edges: [string, number, number, number, number][] = [];

          if (cell.borders.top) edges.push(['t', x, y, x + cellSize, y]);
          if (cell.borders.bottom) edges.push(['b', x, y + cellSize, x + cellSize, y + cellSize]);
          if (cell.borders.left) edges.push(['l', x, y, x, y + cellSize]);
          if (cell.borders.right) edges.push(['r', x + cellSize, y, x + cellSize, y + cellSize]);

          return edges.map(([side, x1, y1, x2, y2]) => (
            <line key={`${cell.id}-${side}`} x1={x1} y1={y1} x2={x2} y2={y2} />
          ));
        })}
      </g>}

      {/* Each grid's own outline, over the block borders. On a whirlwind or a dense quint the
          grids overlap, and the edge of one runs through the middle of another along a block
          border — drawn in the block borders' weight it disappears among them, and nobody can
          tell where one sudoku stops. A colour per grid says which edge belongs to which, and the
          extra width keeps them apart from the block borders on a monochrome print. A grid is a whole number of blocks from the corner, so its edge
          always lies on a block border and never cuts a cell. */}
      {!overlay && <g fill="none" strokeLinecap="butt">
        {single && (
          <rect
            x={single.origin.col * cellSize}
            y={single.origin.row * cellSize}
            width={single.size * cellSize}
            height={single.size * cellSize}
            stroke="var(--line-thick, #1a1d23)"
            strokeWidth={outline}
            strokeLinejoin="miter"
          />
        )}
        {outlines.map((run, index) => {
          const { x1, y1, x2, y2, width } = outlineStroke(run, cellSize, outline);
          return (
            <line
              key={index}
              x1={x1}
              y1={y1}
              x2={x2}
              y2={y2}
              stroke={gridColor(run.grid)}
              strokeWidth={width}
            />
          );
        })}
      </g>}

      {/* The selected cell's frame. The tint alone is a step or two off the cell's ground, which in
          the dark theme is barely there; a ring in the accent says where the next digit goes at a
          glance. Over the borders for the same reason a callout is, inside the cell so it never
          reads as a block border, and under a callout so a hint on the same cell still shows. */}
      {!overlay && selectedId !== null && (() => {
        const cell = layout.byId.get(selectedId);
        if (!cell) return null;
        const inset = selectionWidth / 2 + cellSize * 0.02;

        return (
          <rect
            className="selection-ring"
            x={cell.position.col * cellSize + inset}
            y={cell.position.row * cellSize + inset}
            width={cellSize - inset * 2}
            height={cellSize - inset * 2}
            rx={cellSize * 0.1}
            fill="none"
            stroke="var(--cell-selected-ring, #2f6fd0)"
            strokeWidth={selectionWidth}
            pointerEvents="none"
          />
        );
      })()}

      {/* Over the block borders and the grid outlines, which would otherwise cut through a ring on
          the edge of a block. Two rects to a cell: the ring that lands and stays, and a glow behind
          it that the stylesheet pulses outwards and leaves at nothing. Neither may take a tap. */}
      {callouts?.flatMap((callout) =>
        callout.cellIds.map((id) => {
          const cell = layout.byId.get(id);
          if (!cell) return null;

          const box = {
            x: cell.position.col * cellSize + calloutInset,
            y: cell.position.row * cellSize + calloutInset,
            width: cellSize - calloutInset * 2,
            height: cellSize - calloutInset * 2,
            rx: cellSize * 0.16,
          };

          return (
            <g
              key={`callout-${callout.key}-${id}`}
              className={`callout callout-${callout.tone}`}
              // drawn over the cells rather than inside one, so it says which it belongs to — under
              // its own name, so that finding a cell by its id never finds a ring three times its
              // size as it lands
              data-callout-cell={id}
              fill="none"
              stroke={ink(CALLOUT_STROKE[callout.tone])}
              strokeWidth={calloutWidth}
              pointerEvents="none"
            >
              <rect className="callout-glow" {...box} opacity={0} />
              <rect className="callout-ring" {...box} />
            </g>
          );
        }),
      )}

      {/* a house is outlined by the same rule that draws a block border: an edge is on the
          boundary when the neighbouring position is not in the set. That keeps a row band correct
          on a cross without the renderer knowing what shape it is looking at. */}
      {bands?.map((entry, index) => {
        const inBand = new Set(entry.cellIds);
        const colour = ink(ROLE_FG[entry.role] ?? 'var(--line-thick, #1a1d23)');

        return (
          <g
            key={`band-${index}`}
            stroke={colour}
            strokeWidth={band}
            strokeLinecap="round"
            fill="none"
          >
            {entry.cellIds.flatMap((id) => {
              const cell = layout.byId.get(id);
              if (!cell) return [];

              const x = cell.position.col * cellSize;
              const y = cell.position.row * cellSize;
              const { row, col } = cell.position;
              const edges: [string, number, number, number, number][] = [];

              const has = (r: number, c: number) => {
                const neighbour = layout.byPosition.get(`${r},${c}`);
                return neighbour !== undefined && inBand.has(neighbour.id);
              };

              if (!has(row - 1, col)) edges.push(['t', x, y, x + cellSize, y]);
              if (!has(row + 1, col)) edges.push(['b', x, y + cellSize, x + cellSize, y + cellSize]);
              if (!has(row, col - 1)) edges.push(['l', x, y, x, y + cellSize]);
              if (!has(row, col + 1)) edges.push(['r', x + cellSize, y, x + cellSize, y + cellSize]);

              return edges.map(([side, x1, y1, x2, y2]) => (
                <line key={`${id}-${side}`} x1={x1} y1={y1} x2={x2} y2={y2} />
              ));
            })}
          </g>
        );
      })}

      {/* chains, drawn last so they sit above everything. Solid for a strong link, dashed for a
          weak one — the distinction the whole chain family turns on. */}
      {links?.map((link, index) => {
        const from = anchor(layout, link.fromCellId, link.fromSymbol, cellSize, candidateCols);
        const to = anchor(layout, link.toCellId, link.toSymbol, cellSize, candidateCols);
        if (!from || !to) return null;

        const line = { x1: from.x, y1: from.y, x2: to.x, y2: to.y, strokeLinecap: 'round' as const };
        return (
          <g key={`link-${index}`}>
            {/* over a photo, a white rim first, so a chain is not lost among the printed digits */}
            {overlay && <line {...line} stroke={PAPER_HALO} strokeWidth={cellSize * 0.1} opacity={0.8} />}
            <line
              {...line}
              stroke={ink('var(--link, #1a1d23)')}
              strokeWidth={cellSize * 0.045}
              strokeDasharray={link.kind === 'Weak' ? `${cellSize * 0.1} ${cellSize * 0.1}` : undefined}
              opacity={0.75}
            />
          </g>
        );
      })}
    </svg>
  );
}

/** Where a candidate sits on the board, in the svg's own coordinates. */
function anchor(
  layout: Layout,
  cellId: number,
  symbol: string,
  cellSize: number,
  candidateCols: number,
): { x: number; y: number } | null {
  const cell = layout.byId.get(cellId);
  const slot = candidateSlot(layout, symbol, cellSize, candidateCols);
  if (!cell || !slot) return null;

  return {
    x: cell.position.col * cellSize + slot.x,
    y: cell.position.row * cellSize + slot.y,
  };
}
