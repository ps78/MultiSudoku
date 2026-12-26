import { gridSize, shapeBlocks, type ComposedShape } from '@multisudoku/shared';

interface ShapeGlyphProps {
  /** The figure to draw, or null while it is still being fetched or where there is none. */
  shape: ComposedShape | null;
  /** Edge length in pixels. The figure is fitted inside it, whatever its proportions. */
  size?: number;
}

/**
 * A figure drawn small: what a clover, a cross or a triple actually looks like.
 *
 * Blocks rather than cells, which is the grain a shape is made at — an overlap is always a union of
 * whole blocks — and which is also what keeps a 7x7-block samurai to forty-nine rects instead of
 * four hundred and forty-one. At this size a cell would be a third of a pixel.
 *
 * Drawn from the stored geometry rather than from the name, so a row that says "Clover" shows the
 * clover the store actually holds. A name is a promise about a figure and this is the figure; if
 * somebody lays the weekly clover out as five grids one week, the menu says so.
 *
 * `null` renders an empty box of the right size rather than nothing, so a row does not jump sideways
 * when the shape arrives.
 */
export function ShapeGlyph({ shape, size = 46 }: ShapeGlyphProps) {
  if (!shape || shape.origins.length === 0) {
    return <span className="shape-glyph" style={{ width: size, height: size }} aria-hidden="true" />;
  }

  const side = gridSize(shape.blockSize);
  const blocks = shapeBlocks(shape);
  const rows = Math.max(...shape.origins.map((o) => o.row)) + side;
  const cols = Math.max(...shape.origins.map((o) => o.col)) + side;

  // A stroke is drawn centred on the edge, so half of every outline would fall outside the figure's
  // own extent and be clipped by the viewBox. The padding is that half, plus a little air.
  const stroke = Math.max(rows, cols) * 0.025;
  const pad = stroke;

  return (
    <svg
      className="shape-glyph"
      width={size}
      height={size}
      viewBox={`${-pad} ${-pad} ${cols + pad * 2} ${rows + pad * 2}`}
      preserveAspectRatio="xMidYMid meet"
      role="img"
      aria-label={`${shape.origins.length} grids`}
    >
      {blocks.map((block) => (
        <rect
          key={`${block.position.row},${block.position.col}`}
          x={block.position.col}
          y={block.position.row}
          width={shape.blockSize.col}
          height={shape.blockSize.row}
          className={block.gridIndices.length > 1 ? 'glyph-block shared' : 'glyph-block'}
          strokeWidth={stroke * 0.7}
        />
      ))}

      {/* One outline per grid, over the blocks: in an overlap it is the only thing that says where
          one grid stops and the next starts, which on a clover is the whole picture. */}
      {shape.origins.map((origin, index) => (
        <rect
          key={index}
          className="glyph-grid"
          x={origin.col}
          y={origin.row}
          width={side}
          height={side}
          strokeWidth={stroke * 1.6}
        />
      ))}
    </svg>
  );
}
