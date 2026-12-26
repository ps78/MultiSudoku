import { printGridColor, printSymbolColors } from './colors';
import type { Layout } from './layout';
import { gridOutlines, outlineStroke, valueAt } from './layout';

/**
 * A puzzle as a one-page PDF, ready to print.
 *
 * Written by hand rather than through a library, for the reason the icons are drawn by a script:
 * what goes on the page is rectangles, lines and a few words, and PDF says those in a handful of
 * operators. The two fonts are Helvetica and Helvetica-Bold, which every PDF reader has built in, so
 * nothing is embedded and the file is a few kilobytes even for a 5-cross.
 *
 * Only values are drawn — the clues, and whatever the player has entered in a lighter weight. Marks
 * never are: a printout is for solving on paper, where the marks are the solver's own, and
 * the input has no way to carry them in the first place.
 */

/** An A4 page in PDF points (1/72 inch). */
export const A4 = { width: 595.28, height: 841.89 } as const;

const MARGIN = 36;
const NAME_SIZE = 20;
const DETAIL_SIZE = 12;
const NAME_TO_DETAIL = 6;
const TITLE_TO_GRID = 18;
const TITLE_HEIGHT = NAME_SIZE + NAME_TO_DETAIL + DETAIL_SIZE;

/** Where the board goes on the page, in points from the top-left corner. */
export interface PrintPlacement {
  cellSize: number;
  x: number;
  y: number;
  width: number;
  height: number;
}

/**
 * Sizes and centres a board of this extent on an A4 page.
 *
 * A 9-wide board takes half the page's width, and a wider one grows at that same cell size until it
 * reaches the margins — so a 5-cross or a 16x16 spans the page, and cells come out about 12 mm, a
 * size a pencil fits in. Anything narrower than nine still takes half the page rather than
 * shrinking into a stamp. The height is the other bound: the board is centred on the page with the
 * title above it, so it may use the page less a title's worth at top and bottom.
 */
export function placeOnPage(rows: number, cols: number): PrintPlacement {
  const halfPage = A4.width / 2;
  const printable = A4.width - 2 * MARGIN;
  const tallest = A4.height - 2 * (MARGIN + TITLE_HEIGHT + TITLE_TO_GRID);

  const wanted = Math.max(halfPage, (cols * halfPage) / 9);
  const cellSize = Math.min(wanted / cols, printable / cols, tallest / rows);
  const width = cols * cellSize;
  const height = rows * cellSize;

  return {
    cellSize,
    x: (A4.width - width) / 2,
    y: (A4.height - height) / 2,
    width,
    height,
  };
}

export interface PuzzlePdfOptions {
  layout: Layout;
  /** One character per cell in cell-id order: the board as it stands. */
  values: string;
  /** The clues, drawn heavier than what was entered. */
  givens: ReadonlySet<number>;
  /** Colours instead of glyphs. Ignored for an alphabet too long to colour, as on screen. */
  colorMode: boolean;
  /** The first line of the title. */
  name: string;
  /** The second line, joined with a dot — the date and the difficulty. Blanks are left out. */
  details: readonly (string | null | undefined)[];
}

/** The PDF, as the bytes of a file. */
export function puzzlePdf(options: PuzzlePdfOptions): Uint8Array<ArrayBuffer> {
  const { layout, values, givens, name } = options;
  const place = placeOnPage(layout.rows, layout.cols);
  const size = place.cellSize;
  const colors = options.colorMode ? printSymbolColors(layout.geometry.symbols) : null;
  const ops: string[] = [];

  // --- title, centred over the board and shrunk rather than run off the page
  const printable = A4.width - 2 * MARGIN;
  const nameSize = Math.min(NAME_SIZE, printable / textWidth(name, true, 1));
  const details = options.details.filter((part): part is string => !!part?.trim()).join('  ·  ');
  const detailSize = Math.min(DETAIL_SIZE, printable / Math.max(textWidth(details, false, 1), 1e-9));
  const detailBaseline = place.y - TITLE_TO_GRID;
  const nameBaseline = detailBaseline - DETAIL_SIZE - NAME_TO_DETAIL;

  ops.push('0 g');
  ops.push(text(name, true, nameSize, A4.width / 2, nameBaseline));
  if (details) {
    ops.push('0.3 g');
    ops.push(text(details, false, detailSize, A4.width / 2, detailBaseline));
  }

  // --- every cell's own outline, as one path
  const cellX = (col: number) => place.x + col * size;
  const cellY = (row: number) => place.y + row * size;

  ops.push('0.55 G', `${num(Math.max(0.4, size * 0.015))} w`);
  for (const cell of layout.cells) {
    ops.push(rect(cellX(cell.position.col), cellY(cell.position.row), size, size));
  }
  ops.push('S');

  // --- the values: a patch of colour, or a glyph
  for (const cell of layout.cells) {
    const symbol = valueAt(values, cell.id);
    if (symbol === null) continue;

    const x = cellX(cell.position.col);
    const y = cellY(cell.position.row);
    const given = givens.has(cell.id);
    const color = colors?.get(symbol);

    if (color) {
      // the screen's two shapes: a clue fills the cell, an entry is a smaller rounded chip
      const inset = size * (given ? 0.06 : 0.18);
      const side = size - 2 * inset;
      ops.push(`${rgb(color)} rg`);
      ops.push(given ? rect(x + inset, y + inset, side, side) : roundedRect(x + inset, y + inset, side, side, size * 0.16));
      ops.push('f');
    } else {
      const fontSize = size * 0.62;
      ops.push(given ? '0 g' : '0.4 g');
      // digits stand about 0.71 em tall, so this puts their middle on the cell's
      ops.push(text(symbol, given, fontSize, x + size / 2, y + size / 2 + fontSize * 0.355));
    }
  }

  // --- block and outline borders, drawn last so they sit over everything
  ops.push('0 G', `${num(Math.max(0.9, size * 0.045))} w`, '2 J');
  for (const cell of layout.cells) {
    const x = cellX(cell.position.col);
    const y = cellY(cell.position.row);
    if (cell.borders.top) ops.push(line(x, y, x + size, y));
    if (cell.borders.bottom) ops.push(line(x, y + size, x + size, y + size));
    if (cell.borders.left) ops.push(line(x, y, x, y + size));
    if (cell.borders.right) ops.push(line(x + size, y, x + size, y + size));
  }
  ops.push('S');

  // --- each grid's own outline, over the block borders: one colour per grid where there are
  // several, and wider than a block border either way, so a monochrome print still shows them
  const outline = Math.max(2.4, size * 0.1);
  const grids = layout.geometry.grids;
  const single = grids.length === 1 ? grids[0] : undefined;
  if (single) {
    ops.push('0 G', `${num(outline)} w`, '0 J', '0 j');
    ops.push(rect(cellX(single.origin.col), cellY(single.origin.row), single.size * size, single.size * size), 'S');
  } else {
    ops.push('0 J');
    for (const run of gridOutlines(layout.geometry)) {
      const { x1, y1, x2, y2, width } = outlineStroke(run, size, outline);
      ops.push(`${rgb(printGridColor(run.grid))} RG`, `${num(width)} w`);
      ops.push(line(place.x + x1, place.y + y1, place.x + x2, place.y + y2), 'S');
    }
  }

  return assemble(ops.join('\n'), name);
}

/** A file name for the PDF of a puzzle with this title. */
export function pdfFileName(title: string): string {
  const stem = title
    .normalize('NFKD')
    .replace(/[̀-ͯ]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '');

  return `${stem || 'sudoku'}.pdf`;
}

/**
 * Hands the bytes to the browser as a download.
 *
 * A download rather than a new tab: a phone opens a downloaded PDF in its viewer, which prints and
 * shares, while a blob opened in a new tab is refused as a pop-up by some and lost by an installed
 * app, which has no tabs.
 */
export function savePdf(bytes: Uint8Array<ArrayBuffer>, fileName: string): void {
  const url = URL.createObjectURL(new Blob([bytes], { type: 'application/pdf' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.rel = 'noopener';
  document.body.appendChild(link);
  link.click();
  link.remove();
  // revoked later rather than now: the click only starts the download
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

// ---- drawing -----------------------------------------------------------------------------------
// Everything above works in points from the top-left, the way the screen does. PDF measures from
// the bottom-left, so every y goes through `flip` on its way out and nothing else has to know.

function flip(y: number): number {
  return A4.height - y;
}

function num(value: number): string {
  return value.toFixed(2).replace(/\.?0+$/, '');
}

function rect(x: number, y: number, w: number, h: number): string {
  return `${num(x)} ${num(flip(y + h))} ${num(w)} ${num(h)} re`;
}

function line(x1: number, y1: number, x2: number, y2: number): string {
  return `${num(x1)} ${num(flip(y1))} m ${num(x2)} ${num(flip(y2))} l`;
}

/** A rounded rectangle, the corners as the usual four-point Bézier approximation of a circle. */
function roundedRect(x: number, y: number, w: number, h: number, r: number): string {
  const k = r * 0.5523;
  const left = x;
  const right = x + w;
  const top = flip(y);
  const bottom = flip(y + h);
  const p = (px: number, py: number) => `${num(px)} ${num(py)}`;

  return [
    `${p(left + r, bottom)} m`,
    `${p(right - r, bottom)} l`,
    `${p(right - r + k, bottom)} ${p(right, bottom + r - k)} ${p(right, bottom + r)} c`,
    `${p(right, top - r)} l`,
    `${p(right, top - r + k)} ${p(right - r + k, top)} ${p(right - r, top)} c`,
    `${p(left + r, top)} l`,
    `${p(left + r - k, top)} ${p(left, top - r + k)} ${p(left, top - r)} c`,
    `${p(left, bottom + r)} l`,
    `${p(left, bottom + r - k)} ${p(left + r - k, bottom)} ${p(left + r, bottom)} c`,
    'h',
  ].join(' ');
}

function rgb(hex: string): string {
  const value = Number.parseInt(hex.replace('#', ''), 16);
  const channel = (shift: number) => num(((value >> shift) & 0xff) / 255);

  return `${channel(16)} ${channel(8)} ${channel(0)}`;
}

/** A line of text centred on `cx`, sitting on the baseline `baseline`. */
function text(value: string, bold: boolean, size: number, cx: number, baseline: number): string {
  const x = cx - textWidth(value, bold, size) / 2;

  return `BT /${bold ? 'F2' : 'F1'} ${num(size)} Tf ${num(x)} ${num(flip(baseline))} Td (${pdfString(value)}) Tj ET`;
}

// ---- text --------------------------------------------------------------------------------------
// The standard fonts are not embedded, so their metrics are not in the file: centring a word needs
// the advance widths, in thousandths of an em, from Adobe's AFM files for the two faces. Printable
// ASCII only; anything past it is measured as a digit, which is close enough to centre a title.

// prettier-ignore
const HELVETICA = [
  278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
  556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
  1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
  667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
  333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
  556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,
];

// prettier-ignore
const HELVETICA_BOLD = [
  278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278,
  556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
  975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778,
  667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
  333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611,
  611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584,
];

function textWidth(value: string, bold: boolean, size: number): number {
  const widths = bold ? HELVETICA_BOLD : HELVETICA;
  let total = 0;
  for (const char of winAnsi(value)) {
    total += widths[char.charCodeAt(0) - 32] ?? 556;
  }
  return (total * size) / 1000;
}

/**
 * The characters WinAnsi has outside Latin-1, by code point. Latin-1 itself maps straight across,
 * which covers the accented letters of every language the app is likely to be read in.
 */
const WIN_ANSI: Record<number, number> = {
  0x2013: 0x96, 0x2014: 0x97, 0x2018: 0x91, 0x2019: 0x92, 0x201c: 0x93, 0x201d: 0x94,
  0x2022: 0x95, 0x2026: 0x85, 0x20ac: 0x80,
};

/** The text as the one-byte-per-character string the fonts' WinAnsi encoding reads. */
function winAnsi(value: string): string {
  let out = '';
  for (const char of value) {
    const code = char.codePointAt(0) ?? 0x3f;
    if ((code >= 0x20 && code < 0x7f) || (code >= 0xa0 && code <= 0xff)) out += char;
    else out += String.fromCharCode(WIN_ANSI[code] ?? 0x3f);
  }
  return out;
}

/** A literal string operand, with the three characters PDF treats specially escaped. */
function pdfString(value: string): string {
  return winAnsi(value).replace(/[\\()]/g, (c) => `\\${c}`);
}

/** Any text as a UTF-16 hex string, which is what a document's metadata may hold. */
function utf16(value: string): string {
  let hex = 'FEFF';
  for (let i = 0; i < value.length; i++) hex += value.charCodeAt(i).toString(16).padStart(4, '0');
  return `<${hex.toUpperCase()}>`;
}

// ---- the file ----------------------------------------------------------------------------------

function assemble(content: string, title: string): Uint8Array<ArrayBuffer> {
  const objects = [
    '<< /Type /Catalog /Pages 2 0 R >>',
    '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${A4.width} ${A4.height}] ` +
      '/Resources << /Font << /F1 5 0 R /F2 6 0 R >> >> /Contents 4 0 R >>',
    `<< /Length ${content.length} >>\nstream\n${content}\nendstream`,
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>',
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>',
    `<< /Title ${utf16(title)} /Producer (MultiSudoku) >>`,
  ];

  // the second line's high bytes tell a transfer program the file is binary, as the spec advises
  let out = '%PDF-1.4\n%âãÏÓ\n';
  const offsets: number[] = [];
  objects.forEach((body, index) => {
    offsets.push(out.length);
    out += `${index + 1} 0 obj\n${body}\nendobj\n`;
  });

  // every character above is one byte, so a string offset is a byte offset
  const xref = out.length;
  out += `xref\n0 ${objects.length + 1}\n0000000000 65535 f \n`;
  out += offsets.map((offset) => `${String(offset).padStart(10, '0')} 00000 n \n`).join('');
  out += `trailer\n<< /Size ${objects.length + 1} /Root 1 0 R /Info 7 0 R >>\n`;
  out += `startxref\n${xref}\n%%EOF\n`;

  const bytes = new Uint8Array(out.length);
  for (let i = 0; i < out.length; i++) bytes[i] = out.charCodeAt(i);
  return bytes;
}
