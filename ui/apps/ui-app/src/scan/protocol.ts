import type { GridLines } from './grid';
import type { Homography, Point } from './homography';
import type { LiveCell } from './live';
import type { CellReading } from './read';

/** What the page asks the scan worker. */
export type ScanRequest =
  | {
      id: number;
      kind: 'detect';
      /** The picture, handed over rather than copied. */
      bitmap: ImageBitmap;
      /** The frame's longer side, in pixels: the picture is scaled down to it, never up. */
      longSide: number;
      /** Also hand back the ink and the flattened grid, for the debug view. */
      debug: boolean;
    }
  | {
      id: number;
      kind: 'read';
      /** The picture, handed over rather than copied. */
      bitmap: ImageBitmap;
      /** Also hand back the ink, the cells as cut and what the reader was shown, for the debug view. */
      debug: boolean;
    }
  | {
      id: number;
      kind: 'track';
      /** One frame of the camera, handed over rather than copied. */
      bitmap: ImageBitmap;
      /** Forget the frames before this one: the camera has just started, or another page is in view. */
      reset: boolean;
      /** The long side to find the grid at. Corners come back at `FIND_LONG_SIDE`'s scale whatever it is. */
      findSide: number;
      /** The long side to cut the cells from. */
      readSide: number;
      /** Whether to read the cells if this frame is steady; when not, only the grid is found. */
      readCells: boolean;
    }
  | {
      id: number;
      kind: 'bench';
      /** How many times to find the grid again in the last frame detected. */
      runs: number;
    };

export type ScanReply = { id: number; result: Detection | Reading | LiveFrame | Bench } | { id: number; error: string };

/** Milliseconds spent on each step of one detection. */
export interface StepTimings {
  /** Drawing the picture at frame size and reading its pixels back. */
  scale: number;
  /** Luma from the pixels. */
  gray: number;
  threshold: number;
  label: number;
  outline: number;
  verify: number;
  /** Everything from the pixels on: steps 1 and 2 of the plan, which is what the budget is about. */
  find: number;
}

export interface Detection {
  /** The frame the worker looked at. Everything below is in its pixels. */
  frame: { width: number; height: number };
  /** Frame pixels per pixel of the picture it was given. */
  scale: number;
  corners: Point[] | null;
  homography: Homography | null;
  side: number;
  lines: GridLines | null;
  outlines: { corners: Point[]; lines: GridLines | null }[];
  reason: 'no-outline' | 'not-9x9' | null;
  timings: StepTimings;
  debug?: {
    /** One byte per frame pixel, 1 for ink. */
    ink: Uint8Array;
    /** The grid flattened to `rectifiedSize` square, greyscale. */
    rectified: Uint8Array | null;
    rectifiedSize: number;
  };
}

export interface Bench {
  frame: { width: number; height: number };
  /** One entry per run. */
  runs: StepTimings[];
}

/** A still read: where the grid is, and what is printed in each cell. */
export interface Reading {
  /** The frame the cells were read from. Everything below is in its pixels. */
  frame: { width: number; height: number };
  /** Frame pixels per pixel of the picture it was given. */
  scale: number;
  corners: Point[] | null;
  /** Takes a point of the flat grid, 0 to `side` each way, to the frame. */
  homography: Homography | null;
  side: number;
  reason: 'no-outline' | 'not-9x9' | null;
  /** The 81 cells, row by row, or null when there is no grid. */
  cells: CellReading[] | null;
  timings: { scale: number; find: number; cut: number; classify: number };
  debug?: {
    /** The frame the grid was found in, and one byte per pixel of it, 1 for ink. */
    found: { width: number; height: number };
    ink: Uint8Array;
    /** Every cell as cut, `patch`² bytes each, row by row; empty when there was no grid. */
    patches: Uint8Array;
    patch: number;
    /** What the reader was shown for each cell, `input`² bytes each; all zero where nothing was. */
    inputs: Uint8Array;
    input: number;
  };
}

/** One frame of the camera, and what the frames so far agree the paper says (`live.ts`). */
export interface LiveFrame {
  /** The frame the grid was looked for in. The corners are in its pixels. */
  frame: { width: number; height: number };
  /** Frame pixels per pixel of the picture it was given. */
  scale: number;
  /** The grid's corners, TL TR BR BL as first seen, or null when this frame had none. */
  corners: Point[] | null;
  /** Whether the cells were read from this frame: the grid held still long enough. */
  steady: boolean;
  /** Whether the votes were forgotten at this frame, the grid having been gone too long. */
  reset: boolean;
  /** The 81 cells as the votes have them, or null before any frame was steady enough to read. */
  cells: LiveCell[] | null;
  /** How many cells were shown to the network this frame; the rest voted with what they had. */
  classified: number;
  /** Milliseconds: drawing the frame, finding the grid, and on a steady frame cutting and reading. */
  timings: { scale: number; find: number; cut: number; classify: number };
}
