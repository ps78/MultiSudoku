import { useEffect, useMemo, useRef, useState } from 'react';
import {
  ApiError,
  api,
  describeRating,
  navigate,
  SudokuGrid,
  useLayout,
  type Hint,
  type Puzzle,
  type ScannedPuzzle,
  type ScanResult,
} from '@multisudoku/shared';
import { AppBar, RatingTag } from '../Chrome';
import { playSound } from '../sound';
import { solver } from '../engine';
import { hasProgress, paperBoard } from '../saves';
import { grabFrame, useCamera } from './camera';
import { CLASS_NAMES, CLUTTER, EMPTY, HANDWRITTEN, handwrittenDigit, printedDigit } from './digits';
import { square } from './grid';
import { answersToDraw, describeAnswer, drawHint, type HintDrawing } from './help';
import { compose, cssMatrix3d, homographyFrom, type Homography, type Point } from './homography';
import { judge, merge, SCANNED_GEOMETRY, toValues, type JudgeEngine, type Progress, type Verdict } from './judge';
import { EFFORTS, FrameBudget, Follower, type LiveCell } from './live';
import type { LiveFrame, Reading } from './protocol';
import type { CellReading } from './read';
import { startScanner } from './scanner';

/**
 * Scan a puzzle: milestones M1 to M3 of docs/ar-plan.md. A photo of a sudoku on paper in; the
 * printed digits and whatever has been written in beside them read off it, drawn back onto the
 * photo where they were found, and judged — the clues as a puzzle, the handwriting as a solve of it
 * — and, when the clues make a proper puzzle, kept and played here with the handwriting carried
 * across as the player's own entries.
 *
 * **The reading is always on show** (the plan's third principle). Each digit read is drawn in the
 * corner of its own cell on the photo, through the same homography that found the grid, so a
 * misread 1 for a 7 is there to be seen beside the 7; a cell read with doubt is drawn in amber; and
 * any cell can be tapped and put right. The verdict is on what is drawn, corrections included.
 *
 * **A puzzle is kept as soon as it qualifies**: proper, and every printed digit settled — read
 * with confidence, or confirmed by a tap. A doubtful entry or pencil mark does not hold it up: the
 * clues are the puzzle. Only the clues go to the server, which decides for itself: it counts the
 * solutions, rates the puzzle, and answers with the library's puzzle instead when the corpus
 * already has it. *Play it here* then opens it **by id**, so the game is saved, resumed on another
 * device and recorded like any other; nothing playable is left unkept. Where something is written
 * on the paper, *Carry on here* opens it with the handwriting as the player's entries instead. The photo itself
 * never leaves the device — it is read in a worker.
 *
 * **Help comes on the paper too** (M4): for a proper puzzle, a hint — the board's own, from the
 * engine, its whole pattern drawn onto the photo in the evidence roles, with "why?" leading to the
 * technique and back — and the solution, a cell at a time or all of it, drawn in the blank cells
 * and never over anything written there.
 *
 * **Or live, through the camera** (M5): the same screen over the camera's picture instead of a
 * photo. The worker reads frame after frame and each cell is what the frames agree on (`live.ts`),
 * so the overlay follows the paper as it moves, holds for a moment when it is lost and then fades,
 * and writing on the paper while the camera watches changes the verdict — write the hinted digit
 * and see it taken. *Freeze* holds the picture so a cell can be tapped and put right, or the paper
 * put down to write on. A puzzle read live is kept once its clues have stopped changing for
 * `KEEP_AFTER_MS`, so that a reading still settling is not kept on the way to the right one.
 *
 * With no photo open the screen is the *Scanned* list: what this player and their friends have
 * kept, each with who scanned it, and a name the player can give their own.
 *
 * `#scan/debug` adds what the reader saw: the ink the grid was found in, every cell as cut, what
 * the network was shown for each, and each cell's class and confidence.
 */

/** Below this the reader's own confidence, a reading is drawn as one to check. */
const DOUBT = 0.9;
/** The side, in its own units, of the 9x9 drawn onto the photo. */
const SIDE = 900;
const CELL = SIDE / 9;
/** How long the overlay stays where the paper was last seen, and then how long it takes to fade. */
const HOLD_MS = 500;
const FADE_MS = 400;
/** Live, the clues must read the same for this long before the puzzle is kept. */
const KEEP_AFTER_MS = 1500;

interface Photo {
  /** Kept as the file rather than a URL, so a photo outlives the screen it was opened on. */
  file: Blob;
  width: number;
  height: number;
}

/** A hint as it was answered: for which board, and what it draws there. */
interface ShownHint {
  /** The clues and entries it was asked of; a hint about a reading since corrected is not shown. */
  board: string;
  hint: Hint | null;
  drawing: HintDrawing | null;
  /** The technique's page, for "why?". */
  slug: string | undefined;
}

/** The answer behind *Show a cell* and *Solution*, for the clues it is the answer to. */
interface Answer {
  clues: string;
  values: string;
}

/**
 * Everything the screen was showing, put by when "why?" leaves for a technique's page and put back
 * when the screen opens again — the photo, the reading as corrected, and the help on it — the way
 * the board is still there after the same trip. Once only: the visit after that starts clean.
 */
interface Session {
  photo: Photo;
  reading: Reading;
  fixes: Map<number, number>;
  hint: ShownHint | null;
  answer: Answer | null;
  shown: Set<number> | 'all';
}

let putBy: Session | null = null;

interface Props {
  playerName: string;
  /** Who is playing: whose scans are kept and listed. Nobody can scan and judge, but keep nothing. */
  playerId: string | null;
  debug: boolean;
  /** Opens a puzzle on the board, the way every screen that offers one does. */
  onStart: (puzzle: Puzzle) => Promise<void>;
  /** Opens a puzzle with what was written on the paper as the player's entries (`saves.paperBoard`). */
  onStartFromPaper: (puzzle: Puzzle, entries: string) => Promise<void>;
}

/** The judge's questions, put to the engine in the browser — or the server until it has loaded. */
const ENGINE: JudgeEngine = {
  countSolutions: (geometryId, values) => solver.countSolutions(geometryId, values),
  solve: async (geometryId, values) => (await solver.solve(geometryId, values, 1)).values,
};

/** What a cell is taken to hold, as a class of `digits.ts`: pencil marks are nothing. */
function asRead(klass: number): number {
  return klass === CLUTTER ? EMPTY : klass;
}

/** The camera's reading as the screen shows it: the last frame, and the paper's smoothed corners. */
interface Live {
  frame: LiveFrame & { grab: number };
  /** Smoothed, in the frame's pixels; still there, fading, for a moment after the paper is lost. */
  corners: Point[] | null;
  /** The paper has not been seen for longer than `HOLD_MS`: the overlay is fading. */
  lost: boolean;
  /** The cells, kept the same array for as long as nothing in them changes. */
  cells: LiveCell[] | null;
  /** Frames a second, over the last few. */
  rate: number;
  /** The budget's rung, 0 the dearest (`EFFORTS`). */
  level: number;
}

/** What keeping the clues on screen came to: the clues it was for, and the answer or the failure. */
type Keeping =
  | { clues: string; state: 'keeping' }
  | { clues: string; state: 'kept'; result: ScanResult }
  | { clues: string; state: 'failed'; error: string };

export function Scan({ playerName, playerId, debug, onStart, onStartFromPaper }: Props) {
  const scanner = useMemo(() => startScanner(), []);
  // Read here and forgotten by the effect, not taken in the initialiser: under StrictMode that runs
  // twice, and the second run would find nothing.
  const [restored] = useState(() => putBy);
  useEffect(() => {
    putBy = null;
  }, []);
  const [photo, setPhoto] = useState<Photo | null>(restored?.photo ?? null);
  const [stillReading, setReading] = useState<Reading | null>(restored?.reading ?? null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  /**
   * What the player has put right, by cell, as a class of `digits.ts`: 0 for nothing there, 1 to 9
   * a printed digit, `HANDWRITTEN + d` a written one.
   */
  const [fixes, setFixes] = useState<Map<number, number>>(restored?.fixes ?? new Map());
  const [selected, setSelected] = useState<number | null>(null);
  const [verdict, setVerdict] = useState<Verdict | null>(null);
  const [opening, setOpening] = useState(false);
  const [keeping, setKeeping] = useState<Keeping | null>(null);
  /** A game in progress on the puzzle about to be played, and the paper's board, to choose between. */
  const [choosing, setChoosing] = useState<{ puzzle: Puzzle; entries: string } | null>(null);
  /** Bumped by every keep that went through, so the Scanned list is read again. */
  const [keptCount, setKeptCount] = useState(0);

  /** The latest hint asked for, and how many have been — so the rings land again on every answer. */
  const [hint, setHint] = useState<ShownHint | null>(restored?.hint ?? null);
  const [hints, setHints] = useState(0);
  const [asking, setAsking] = useState(false);
  const [answer, setAnswer] = useState<Answer | null>(restored?.answer ?? null);
  /** The cells whose answer is on show, or every one. */
  const [shown, setShown] = useState<Set<number> | 'all'>(restored?.shown ?? new Set());
  /** Whether a tap on the photo shows that cell's answer, rather than putting its reading right. */
  const [revealing, setRevealing] = useState(false);
  /** The cell last asked about while revealing, for the line that says what it holds. */
  const [lastRevealed, setLastRevealed] = useState<number | null>(null);

  // The object URL is made from the file for as long as the photo is on screen.
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    if (!photo) {
      setUrl(null);
      return;
    }
    const made = URL.createObjectURL(photo.file);
    setUrl(made);
    return () => URL.revokeObjectURL(made);
  }, [photo]);

  // ----- Live, through the camera (M5) ---------------------------------------------------------

  const cam = useCamera();
  const videoRef = useRef<HTMLVideoElement>(null);
  const [videoSize, setVideoSize] = useState({ width: 16, height: 9 });
  const [live, setLive] = useState<Live | null>(null);
  /** The picture held still: the video paused and no frames read, so the overlay can be tapped. */
  const [frozen, setFrozen] = useState(false);
  const liveMode = cam.camera.state === 'on' && !photo;

  useEffect(() => {
    cam.attach(videoRef.current);
  }, [cam.attach, liveMode]);

  // Every frame the worker is free for goes to it; one that arrives while it is busy is dropped
  // rather than queued, because a queue is an overlay that falls further behind the paper.
  useEffect(() => {
    const video = videoRef.current;
    if (!video || !scanner || !liveMode || frozen) return;
    let stopped = false;
    let reset = true;
    const follower = new Follower(HOLD_MS, FADE_MS);
    const budget = new FrameBudget();
    const times: number[] = [];

    const tick = async () => {
      if (stopped) return;
      let rest = 0;
      if (!scanner.busy && video.readyState >= 2 && video.videoWidth > 0) {
        try {
          const effort = budget.effort();
          const began = performance.now();
          const frame = await scanner.track(video, { reset, ...effort, readCells: budget.readThisFrame() });
          reset = false;
          if (stopped) return;
          const now = performance.now();
          // Only a frame that read the cells says what holding still costs here (`FrameBudget`).
          if (frame.timings.cut > 0) budget.record(now - began);
          rest = budget.rest();
          times.push(now);
          if (times.length > 20) times.shift();
          const { corners, lost } = follower.next(frame.corners, now);
          if (frame.reset) forget();
          const rate = times.length > 1 ? (1000 * (times.length - 1)) / (now - times[0]!) : 0;
          setLive((before) => ({
            frame,
            corners,
            lost,
            cells: sameCells(before?.cells ?? null, frame.cells) ? (before?.cells ?? null) : frame.cells,
            rate,
            level: budget.level,
          }));
        } catch {
          // a frame that could not be read is a frame skipped
        }
      }
      if (rest > 0) window.setTimeout(next, rest);
      else next();
    };
    const next = () => {
      if (stopped) return;
      if ('requestVideoFrameCallback' in video) video.requestVideoFrameCallback(() => void tick());
      else requestAnimationFrame(() => void tick());
    };
    next();
    return () => {
      stopped = true;
    };
  }, [scanner, liveMode, frozen]);

  /** Whatever was said about the paper in view, when it is another paper now. */
  function forget() {
    setFixes(new Map());
    setSelected(null);
    setHint(null);
    setShown(new Set());
    setRevealing(false);
    setLastRevealed(null);
  }

  async function startCamera(deviceId?: string) {
    if (!scanner) {
      setError('This browser cannot run the scanner: it has no workers.');
      return;
    }
    setPhoto(null);
    setReading(null);
    setVerdict(null);
    setError(null);
    setLive(null);
    setFrozen(false);
    setChoosing(null);
    forget();
    await cam.start(deviceId);
  }

  function stopCamera() {
    cam.stop();
    setLive(null);
    setFrozen(false);
    forget();
  }

  function freeze(hold: boolean) {
    const video = videoRef.current;
    if (hold) video?.pause();
    else void video?.play().catch(() => undefined);
    setFrozen(hold);
  }

  /** The camera's reading in the shape a still's has, so that everything below serves both. */
  const liveReading = useMemo<Reading | null>(() => {
    if (!liveMode || !live) return null;
    const { frame } = live;
    return {
      frame: frame.frame,
      scale: frame.scale,
      corners: live.corners,
      homography: null,
      side: 0,
      reason: null,
      cells: live.cells,
      timings: { ...frame.timings },
    };
  }, [liveMode, live]);

  const reading = photo ? stillReading : liveReading;
  const layout = useLayout(reading?.cells ? SCANNED_GEOMETRY : null);

  async function open(file: Blob) {
    if (!scanner) {
      setError('This browser cannot run the scanner: it has no workers.');
      return;
    }
    if (cam.camera.state !== 'off') stopCamera();
    setBusy(true);
    setError(null);
    setReading(null);
    setVerdict(null);
    setChoosing(null);
    forget();
    try {
      // measured the way the reader decodes it (`scanner.ts`), so the two agree on its size
      const bitmap = await createImageBitmap(file);
      setPhoto({ file, width: bitmap.width, height: bitmap.height });
      bitmap.close();
      setReading(await scanner.read(file, { debug }));
    } catch (err) {
      setError(`That photo could not be read: ${err instanceof Error ? err.message : String(err)}`);
    } finally {
      setBusy(false);
    }
  }

  /** What each cell is taken to hold: what was read, with the player's corrections over it. */
  const cells = reading?.cells ?? null;
  const classes = useMemo(() => cells?.map((cell, i) => fixes.get(i) ?? asRead(cell.klass)) ?? null, [cells, fixes]);
  /** The clues as they stand, and the entries: a digit, or `.` for a cell with nothing of that kind. */
  const clues = useMemo(() => classes?.map((k) => (printedDigit(k) ? String(k) : '.')).join('') ?? null, [classes]);
  const entries = useMemo(
    () => classes?.map((k) => (handwrittenDigit(k) ? String(handwrittenDigit(k)) : '.')).join('') ?? null,
    [classes],
  );

  // Judged again whenever the reading changes; an answer to a reading since changed is dropped.
  const asked = useRef(0);
  useEffect(() => {
    setVerdict(null);
    if (!clues || !entries) return;
    const ask = ++asked.current;
    judge(clues, entries, ENGINE)
      .then((answer) => {
        if (ask === asked.current) setVerdict(answer);
      })
      .catch((err: unknown) => {
        if (ask === asked.current) setError(`The board could not be checked: ${err instanceof Error ? err.message : String(err)}`);
      });
  }, [clues, entries]);

  /**
   * What each corrected cell was read as when it was put right. Live, a cell whose reading has
   * settled on something else since has had something new written in it, and the correction was
   * about what was there before: it goes.
   */
  const fixedOver = useRef(new Map<number, number>());
  useEffect(() => {
    if (!cells || fixes.size === 0) return;
    const stale = [...fixes.keys()].filter((i) => {
      const cell = cells[i] as Partial<LiveCell> | undefined;
      const before = fixedOver.current.get(i);
      return cell && cell.decided !== false && before !== undefined && asRead(cell.klass!) !== before;
    });
    if (stale.length === 0) return;
    setFixes((current) => {
      const next = new Map(current);
      for (const i of stale) next.delete(i);
      return next;
    });
  }, [cells, fixes]);

  /**
   * Every amber clue confirmed as it reads. Offered only once the clues as read make a proper
   * puzzle, which a misread digit seldom leaves them doing, and each can still be put right by a tap.
   */
  function confirmClues() {
    if (!cells) return;
    setFixes((current) => {
      const next = new Map(current);
      cells.forEach((c, i) => {
        if (next.has(i) || !doubtsClue(c)) return;
        fixedOver.current.set(i, asRead(c.klass));
        next.set(i, asRead(c.klass));
      });
      return next;
    });
  }

  function fix(cell: number, klass: number | null) {
    const read = cells?.[cell];
    if (read) fixedOver.current.set(cell, asRead(read.klass));
    setFixes((current) => {
      const next = new Map(current);
      if (klass === null) next.delete(cell);
      else next.set(cell, klass);
      return next;
    });
  }

  const doubtful =
    reading?.cells?.filter((c, i) => !fixes.has(i) && c.klass !== EMPTY && c.confidence < DOUBT).length ?? 0;
  // Of those, the ones read as a clue: only they make the puzzle, so only they stand in the way of
  // keeping it. A doubtful entry or pencil mark is the player's to correct or not. Live, a cell whose
  // votes have not settled counts whatever it reads as for now: it may yet turn out a clue — but not
  // once the picture is frozen, when no more votes are coming and it is what it reads as.
  const doubtsClue = (c: CellReading) =>
    (printedDigit(c.klass) > 0 && c.confidence < DOUBT) ||
    (liveMode && !frozen && (c as Partial<LiveCell>).decided === false);
  const doubtfulClues = reading?.cells?.filter((c, i) => !fixes.has(i) && doubtsClue(c)).length ?? 0;
  /** Whether the amber clues can be confirmed all at once: the picture is not going to change under them. */
  const confirmable = doubtfulClues > 0 && (!liveMode || frozen);
  const count = clues ? [...clues].filter((c) => c !== '.').length : 0;
  const written = entries ? [...entries].filter((c) => c !== '.').length : 0;

  /**
   * Whether these clues are a puzzle to keep: proper, every clue read surely, and something left to
   * fill in — a board printed full is a solution from the back of the book, worth checking and not
   * worth storing. The server checks all of it again; this is only when to ask.
   */
  const full = clues !== null && !clues.includes('.');
  // Live, the clues have to have stopped changing first: a reading still settling can be a proper
  // puzzle on its way to the right one, and keeping it would spend a solve and a place in the list.
  const [settledClues, setSettledClues] = useState<string | null>(null);
  useEffect(() => {
    if (!clues || !liveMode) {
      setSettledClues(clues);
      return;
    }
    const timer = window.setTimeout(() => setSettledClues(clues), KEEP_AFTER_MS);
    return () => window.clearTimeout(timer);
  }, [clues, liveMode]);
  const qualifies =
    verdict?.kind === 'proper' && doubtfulClues === 0 && !full && playerId !== null && clues !== null && settledClues === clues;

  // Kept as soon as it qualifies, once per set of clues. A correction afterwards is new clues and so
  // a new question; an answer to clues since changed is dropped.
  const keptFor = useRef<string | null>(null);
  useEffect(() => {
    if (!qualifies || !clues || !playerId || keptFor.current === clues) return;
    keptFor.current = clues;
    void keep(clues, playerId);
  }, [qualifies, clues, playerId]);

  async function keep(forClues: string, player: string) {
    setKeeping({ clues: forClues, state: 'keeping' });
    try {
      const result = await api.keepScan(player, { geometryId: SCANNED_GEOMETRY, values: toValues(forClues) });
      if (keptFor.current === forClues) setKeeping({ clues: forClues, state: 'kept', result });
      if (result.outcome !== 'library') setKeptCount((n) => n + 1);
    } catch (err) {
      if (keptFor.current === forClues)
        setKeeping({ clues: forClues, state: 'failed', error: err instanceof ApiError ? err.message : String(err) });
    }
  }

  const current = keeping && keeping.clues === clues ? keeping : null;

  /** Opens the kept puzzle as the app has it: a game of it here if there is one, else a fresh one. */
  async function play() {
    if (current?.state !== 'kept') return;
    setOpening(true);
    try {
      await onStart(await api.getPuzzle(current.result.puzzleId));
    } catch (err) {
      setError(`The puzzle could not be opened: ${err instanceof Error ? err.message : String(err)}`);
      setOpening(false);
    }
  }

  /**
   * Opens the kept puzzle with what is written on the paper as the player's entries — unless there
   * is a game of it in progress here already, in which case the player is asked which board to
   * keep rather than either quietly replacing the other.
   */
  async function carryOn() {
    if (current?.state !== 'kept' || !entries) return;
    setOpening(true);
    try {
      const puzzle = await api.getPuzzle(current.result.puzzleId);
      const board = paperBoard(puzzle, entries);
      if (!board) {
        await onStart(puzzle);
        return;
      }
      const saved = playerId && puzzle.id ? await api.getSavedGame(playerId, puzzle.id) : null;
      if (saved && hasProgress(saved, puzzle) && saved.values !== board.values) {
        setChoosing({ puzzle, entries });
        setOpening(false);
        return;
      }
      await onStartFromPaper(puzzle, entries);
    } catch (err) {
      setError(`The puzzle could not be opened: ${err instanceof Error ? err.message : String(err)}`);
      setOpening(false);
    }
  }

  async function choose(paper: boolean) {
    if (!choosing) return;
    setOpening(true);
    try {
      if (paper) await onStartFromPaper(choosing.puzzle, choosing.entries);
      else await onStart(choosing.puzzle);
    } catch (err) {
      setError(`The puzzle could not be opened: ${err instanceof Error ? err.message : String(err)}`);
      setOpening(false);
    }
  }

  const ringed = useMemo(() => (verdict ? ringedBy(verdict) : []), [verdict]);

  // ----- Help: a hint, and the solution (M4) ---------------------------------------------------

  /** Clues and entries together, as the paper has them. */
  const board = clues && entries ? merge(clues, entries) : null;

  // The verdict is heard as well as seen (M6): Check's two sounds, once for each board read — a
  // correction by tap is a new board, and so is a digit written while the camera watches. Live, only
  // once the board has read the same for `KEEP_AFTER_MS`, so that a reading still settling does not
  // chime its way to the right one.
  const heard = useRef<string | null>(null);
  useEffect(() => {
    if (!verdict || !board) return;
    const say = () => {
      if (heard.current === board) return;
      heard.current = board;
      const tone = toneOf(verdict);
      if (tone) playSound(tone);
    };
    if (!liveMode) {
      say();
      return;
    }
    const timer = window.setTimeout(say, KEEP_AFTER_MS);
    return () => window.clearTimeout(timer);
  }, [verdict, board, liveMode]);
  /** Only a proper puzzle has an answer to hint from or show, and a solved one needs neither. */
  const helpable = verdict?.kind === 'proper' && verdict.progress?.kind !== 'solved' && !full;
  const shownHint = helpable && hint && hint.board === board ? hint : null;
  const theAnswer = answer && answer.clues === clues ? answer.values : null;

  // A correction to the clues is another puzzle, and the answers on show were another puzzle's.
  const answeredFor = useRef(clues);
  useEffect(() => {
    if (clues === answeredFor.current) return;
    answeredFor.current = clues;
    setShown(new Set());
    setRevealing(false);
    setLastRevealed(null);
  }, [clues]);

  /** The answer, asked of the engine once per set of clues. */
  async function answerOf(forClues: string): Promise<string> {
    if (answer?.clues === forClues) return answer.values;
    const values = (await solver.solve(SCANNED_GEOMETRY, toValues(forClues), 1)).values;
    setAnswer({ clues: forClues, values });
    return values;
  }

  /**
   * The next step from the paper as read, found as Hint finds it on a board — the engine's
   * `HintFinder` — with the clues and entries as the values and no marks: the paper's pencil marks
   * are not read, so every empty cell keeps the engine's candidates. A wrong entry comes first.
   */
  async function askHint() {
    if (!helpable || !clues || !board) return;
    setAsking(true);
    setError(null);
    try {
      const values = toValues(board);
      const [found, candidates, catalogue] = await Promise.all([
        solver.hint({ geometryId: SCANNED_GEOMETRY, values, clues: toValues(clues) }),
        solver.candidates(SCANNED_GEOMETRY, values),
        // only for "why?", which can go without
        api.getStrategies().catch(() => null),
      ]);
      const key = hints + 1;
      setHints(key);
      setHint({
        board,
        hint: found,
        drawing: found ? drawHint(found, board, candidates, key) : null,
        slug: catalogue?.find((s) => s.name === found?.step?.strategy)?.slug,
      });
    } catch (err) {
      setError(`No hint could be found: ${err instanceof Error ? err.message : String(err)}`);
    } finally {
      setAsking(false);
    }
  }

  /**
   * "why?": the technique's page, with this screen put by to come back to. Live, the frame on show
   * is put by as a photo with the reading it was showing, so what comes back is a still.
   */
  async function why(slug: string) {
    await leaveFor(`learn/${slug}`);
  }

  /** Leaves for a screen drawn over this one — a technique's page, the solution path — putting it by first. */
  async function leaveFor(route: string) {
    const video = videoRef.current;
    if (photo && reading) {
      putBy = { photo, reading, fixes, hint, answer, shown };
    } else if (liveMode && reading && video) {
      const file = await grabFrame(video);
      if (file) putBy = { photo: { file, width: video.videoWidth, height: video.videoHeight }, reading, fixes, hint, answer, shown };
    }
    navigate(route);
  }

  /**
   * The hinted digit, written on the paper since it was hinted — the moment live scanning is for.
   * Only a placement shows on paper: a candidate rubbed out of the pencil marks is not read (L4).
   */
  const taken = useMemo(() => {
    const step = hint?.hint?.step;
    if (!hint || !step || step.type !== 'Cell' || !entries || !board || hint.board === board) return null;
    const written = step.changes.every((change) => entries[change.cellId] === change.symbols[0]);
    if (!written || step.changes.some((change) => ringed.includes(change.cellId))) return null;
    return step.changes;
  }, [hint, entries, board, ringed]);

  async function toggleSolution() {
    if (!clues) return;
    if (shown === 'all') {
      setShown(new Set());
      return;
    }
    try {
      await answerOf(clues);
      setShown('all');
      setRevealing(false);
      setLastRevealed(null);
    } catch (err) {
      setError(`The solution could not be found: ${err instanceof Error ? err.message : String(err)}`);
    }
  }

  async function toggleRevealing() {
    if (!clues) return;
    if (revealing) {
      setRevealing(false);
      setLastRevealed(null);
      return;
    }
    try {
      await answerOf(clues);
      setRevealing(true);
      setSelected(null);
      if (shown === 'all') setShown(new Set());
    } catch (err) {
      setError(`The solution could not be found: ${err instanceof Error ? err.message : String(err)}`);
    }
  }

  /** A tap while revealing: that cell's answer put on show, or taken off again. */
  function reveal(cell: number) {
    setLastRevealed(cell);
    setShown((current) => {
      const next = new Set(current === 'all' ? [] : current);
      if (next.has(cell)) next.delete(cell);
      else next.add(cell);
      return next;
    });
  }

  const answers = helpable && theAnswer && clues && entries ? answersToDraw(theAnswer, clues, entries, shown) : null;
  const drawing = shownHint?.drawing ?? null;

  // What is drawn on the paper, made once per change to it rather than once per camera frame: the
  // frames move the projection, and an element that is the same object is not drawn again.
  const under = useMemo(
    () =>
      layout.data &&
      (drawing || answers) && (
        // the board's own drawing, laid on the paper: the hint's pattern and the answers
        <SudokuGrid
          overlay
          layout={layout.data}
          cellSize={CELL}
          values={answers ?? ''}
          candidates={drawing?.candidates}
          cellRoles={drawing?.stage?.cellRoles}
          candidateRoles={drawing?.stage?.candidateRoles}
          bands={drawing?.stage?.bands}
          links={drawing?.stage?.links}
          dimmed={drawing?.stage?.dimmed}
          callouts={drawing?.callouts}
        />
      ),
    [layout.data, drawing, answers],
  );
  const cellsLayer = useMemo(
    () =>
      cells &&
      classes && (
        <Cells
          cells={cells}
          classes={classes}
          fixes={fixes}
          ringed={ringed}
          selected={selected}
          onSelect={(cell) => {
            if (revealing) reveal(cell);
            else setSelected(cell === selected ? null : cell);
          }}
        />
      ),
    [cells, classes, fixes, ringed, selected, revealing],
  );

  return (
    <div className="app scan">
      <AppBar title="Scan a puzzle" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {!photo && !liveMode && (
          <p className="lede">
            Point the camera at a sudoku on paper, or photograph it: the printed digits and anything
            written in are read, and a proper puzzle is kept in Scanned to play. The picture stays on
            this device. Pen reads better than pencil.
          </p>
        )}

        {liveMode ? (
          <div className="scan-controls">
            <button className="wide-button primary" aria-pressed={frozen} onClick={() => freeze(!frozen)}>
              {frozen ? 'Go on' : 'Freeze'}
            </button>
            {cam.torch.available && (
              <button className="wide-button" aria-pressed={cam.torch.on} onClick={() => void cam.setTorch(!cam.torch.on)}>
                Light
              </button>
            )}
            <button className="wide-button" onClick={stopCamera}>
              Stop
            </button>
          </div>
        ) : (
          <>
            <div className="scan-controls">
              <button
                className={photo ? 'wide-button' : 'wide-button primary'}
                disabled={cam.camera.state === 'starting'}
                onClick={() => void startCamera()}
              >
                {cam.camera.state === 'starting' ? 'Starting the camera…' : 'Use the camera'}
              </button>
            </div>
            <div className="scan-controls">
              <label className="wide-button scan-file">
                {photo ? 'Another photo' : 'Take a photo'}
                <input type="file" accept="image/*" capture="environment" onChange={(event) => pick(event.target)} />
              </label>
              <label className="wide-button scan-file">
                Choose a photo
                <input type="file" accept="image/*" onChange={(event) => pick(event.target)} />
              </label>
            </div>
          </>
        )}

        {liveMode && cam.devices.length > 1 && (
          <div className="scan-controls">
            <select
              className="scan-device"
              value={cam.deviceId}
              aria-label="Camera"
              onChange={(event) => void startCamera(event.target.value)}
            >
              {cam.devices.map((device, k) => (
                <option key={device.deviceId} value={device.deviceId}>
                  {device.label || `Camera ${k + 1}`}
                </option>
              ))}
            </select>
          </div>
        )}

        {(cam.camera.state === 'refused' || cam.camera.state === 'unavailable') && (
          <p className="banner error">{cam.camera.message}</p>
        )}
        {busy && <p className="banner">Reading…</p>}
        {error && <p className="banner error">{error}</p>}

        {photo && url && reading && (
          <Stage
            width={photo.width}
            height={photo.height}
            corners={pictureCorners(reading)}
            crop
            media={(style) => <img src={url} alt="The photo being read" style={style} />}
            under={under}
          >
            {cellsLayer}
          </Stage>
        )}

        {liveMode && (
          <Stage
            width={videoSize.width}
            height={videoSize.height}
            corners={reading ? pictureCorners(reading) : null}
            lost={live?.lost ?? false}
            squared
            media={(style) => (
              // Not mirrored: mirroring is right for a face and wrong for print. playsInline and
              // muted, or Safari on a phone takes the video full screen and the overlay with it.
              <video
                ref={videoRef}
                playsInline
                muted
                autoPlay
                style={style}
                onLoadedMetadata={(event) =>
                  setVideoSize({ width: event.currentTarget.videoWidth, height: event.currentTarget.videoHeight })
                }
              />
            )}
            under={under}
          >
            {cellsLayer}
          </Stage>
        )}

        {liveMode && <p className="banner scan-live-line">{describeLive(live, frozen)}</p>}

        {photo && reading && !reading.cells && (
          // One message for both reasons: "not-9x9" only means some outline was looked at, and a
          // window frame is an outline.
          <p className="banner error">
            No 9×9 sudoku was found. Bring the puzzle closer so it fills most of the photo, flat and in
            good light. Only 9×9 puzzles can be scanned so far.
          </p>
        )}

        {reading?.cells && selected !== null && (
          <Corrector
            key={selected}
            cell={selected}
            read={asRead(reading.cells[selected]!.klass)}
            fixed={fixes.get(selected)}
            doubtful={reading.cells[selected]!.klass !== EMPTY && reading.cells[selected]!.confidence < DOUBT}
            onFix={(digit) => fix(selected, digit)}
            onDone={() => setSelected(null)}
          />
        )}

        {reading?.cells && !verdict && !error && <p className="banner">Checking the board…</p>}

        {reading?.cells && verdict && (
          // A live region, so the verdict is read out where it cannot be seen as a colour on the paper.
          <div className={`banner scan-verdict ${good(verdict) ? 'good' : 'bad'}`} role="status" aria-live="polite">
            <p>{describe(verdict, count, written)}</p>
            {verdict.kind === 'proper' || verdict.kind === 'ambiguous'
              ? verdict.progress && <p>{describeProgress(verdict.progress, written)}</p>
              : written > 0 &&
                verdict.kind !== 'printed' &&
                verdict.kind !== 'nothing' && <p>Entries are judged once the clues make a puzzle.</p>}
            {doubtful > 0 && verdict.kind !== 'nothing' && (
              <p>{doubtful === 1 ? 'One amber cell was' : `${doubtful} amber cells were`} read with doubt.</p>
            )}
            {!good(verdict) && verdict.kind !== 'nothing' && <p>Tap a cell to correct it.</p>}
            {verdict.kind === 'proper' && <p>{describeKeeping()}</p>}
          </div>
        )}

        {verdict?.kind === 'proper' && confirmable && !full && playerId && (
          <div className="scan-controls">
            <button className="wide-button primary" onClick={confirmClues}>
              Keep it as read
            </button>
          </div>
        )}

        {current?.state === 'failed' && clues && playerId && (
          <div className="scan-controls">
            <button className="wide-button" onClick={() => void keep(clues, playerId)}>
              Try keeping it again
            </button>
          </div>
        )}

        {verdict?.kind === 'proper' && current?.state === 'kept' && !choosing && (
          <div className="scan-controls">
            {written > 0 && (
              <button className="wide-button primary" disabled={opening} onClick={() => void carryOn()}>
                {opening ? 'Opening…' : 'Carry on here'}
              </button>
            )}
            <button
              className={written > 0 ? 'wide-button' : 'wide-button primary'}
              disabled={opening}
              onClick={() => void play()}
            >
              {opening && written === 0 ? 'Opening…' : 'Play it here'}
            </button>
          </div>
        )}

        {helpable && !choosing && (
          <div className="scan-controls">
            <button className="wide-button" disabled={asking} onClick={() => void askHint()}>
              {asking ? 'Thinking…' : 'Hint'}
            </button>
            <button className="wide-button" aria-pressed={revealing} onClick={() => void toggleRevealing()}>
              Reveal cells
            </button>
            <button className="wide-button" aria-pressed={shown === 'all'} onClick={() => void toggleSolution()}>
              {shown === 'all' ? 'Hide solution' : 'Solution'}
            </button>
          </div>
        )}

        {taken && (
          <p className="banner scan-verdict good">
            {taken.length === 1
              ? `That is the one: ${where(taken[0]!.cellId)} is ${taken[0]!.symbols[0]}.`
              : `That is it: ${taken.map((change) => `${where(change.cellId)} is ${change.symbols[0]}`).join(', ')}.`}
          </p>
        )}

        {shownHint && (
          <div className="banner scan-hint">
            <p>{describeHint(shownHint.hint)}</p>
            <p>
              {shownHint.slug && (
                <button className="link why" onClick={() => void why(shownHint.slug!)}>
                  why?
                </button>
              )}
              <button className="link why" data-sound="click" onClick={() => setHint(null)}>
                hide
              </button>
            </p>
          </div>
        )}

        {helpable && revealing && theAnswer && clues && entries && (
          <p className="banner">
            {lastRevealed === null
              ? 'Tap a cell to see its answer; tap again to hide it.'
              : describeAnswer(lastRevealed, theAnswer, clues, entries)}
          </p>
        )}

        {helpable && shown === 'all' && ringed.length > 0 && (
          <p className="banner">
            Answers go in empty cells only; the red ones hold something else.
          </p>
        )}

        {choosing && (
          <div className="banner scan-choice">
            <p>
              You already have a game of this puzzle going here. Which board do you want to carry on
              with? Take the paper's and the app's is still one Undo away.
            </p>
            <div className="scan-controls">
              <button className="wide-button primary" disabled={opening} onClick={() => void choose(true)}>
                The one on paper
              </button>
              <button className="wide-button" disabled={opening} onClick={() => void choose(false)}>
                The one in the app
              </button>
            </div>
          </div>
        )}

        {debug && liveMode && live && <LiveDebug live={live} />}
        {debug && photo && reading && <DebugView reading={reading} />}

        {!photo && !liveMode && playerId &&<ScannedList playerId={playerId} reload={keptCount} onStart={onStart} />}
      </div>
    </div>
  );

  function pick(input: HTMLInputElement) {
    const file = input.files?.[0];
    input.value = '';
    if (file) void open(file);
  }

  /** What has become of keeping a proper puzzle, for the line under the verdict. */
  function describeKeeping(): string {
    if (full) return 'Every cell is printed: nothing to keep.';
    if (!playerId) return 'Choose a player from the menu to keep it.';
    if (doubtfulClues > 0)
      return confirmable
        ? 'Check the amber printed digits against the paper, then keep it as read.'
        : 'Hold still, or freeze, to keep it.';
    if (!current || current.state === 'keeping') return 'Keeping it…';
    if (current.state === 'failed') return `It could not be kept: ${current.error}`;

    const { result } = current;
    const rated = result.rating ? `, ${result.rating.label}` : '';
    switch (result.outcome) {
      case 'library':
        return `Already in the library${result.label ? ` as ${result.label}` : ''}${rated}.`;
      case 'kept':
        return `Kept in Scanned${rated}.`;
      case 'shared':
        return `Kept in Scanned${rated}; ${result.firstScannedBy ?? 'somebody'} scanned it first.`;
      case 'again':
        return `Already in your Scanned list${rated}.`;
    }
  }
}

/** Whether a verdict is good news: a puzzle, a solve going well, or a correct printed solution. */
function good(verdict: Verdict): boolean {
  if (verdict.kind === 'printed') return true;
  if (verdict.kind !== 'proper') return false;
  return verdict.progress === null || verdict.progress.kind === 'solved' || verdict.progress.kind === 'on-track';
}

/**
 * The sound a verdict makes: Check's success for a puzzle read whole and right so far, its failure
 * for clues that cannot be a puzzle or an entry that is wrong, and nothing for what is merely
 * unfinished — several solutions, no clues, a board that may or may not complete.
 */
function toneOf(verdict: Verdict): 'success' | 'fail' | null {
  if (good(verdict)) return 'success';
  if (verdict.kind === 'clash' || verdict.kind === 'impossible') return 'fail';
  const progress = verdict.kind === 'proper' || verdict.kind === 'ambiguous' ? verdict.progress : null;
  return progress?.kind === 'wrong' || progress?.kind === 'clash' ? 'fail' : null;
}

/** The cells a verdict rings on the photo: the clues that clash, and the entries that are wrong. */
function ringedBy(verdict: Verdict): number[] {
  if (verdict.kind === 'clash') return verdict.cells;
  if ((verdict.kind === 'proper' || verdict.kind === 'ambiguous') && verdict.progress) {
    const progress = verdict.progress;
    if (progress.kind === 'wrong' || progress.kind === 'clash') return progress.cells;
  }
  return [];
}

function describe(verdict: Verdict, count: number, written: number): string {
  const read = `${count} printed digit${count === 1 ? '' : 's'} read`;
  switch (verdict.kind) {
    case 'nothing':
      return written > 0
        ? 'Only handwriting read, no printed digits.'
        : 'No printed digits read.';
    case 'printed':
      return 'Every cell printed, nothing repeats: a correct solution.';
    case 'clash':
      return `${read}; the red ones repeat.`;
    case 'impossible':
      return `${read}, with no solution: likely a misread digit.`;
    case 'ambiguous':
      return `${read}, with several solutions: a clue missed or misread?`;
    case 'proper':
      return `${read}: a proper puzzle.`;
  }
}

/** What the handwriting comes to, for the line under the verdict on the clues. */
function describeProgress(progress: Progress, written: number): string {
  const entries = `${written} written in`;
  switch (progress.kind) {
    case 'solved':
      return 'Solved: every cell right.';
    case 'on-track':
      return `${entries}, all right so far.`;
    // Handwriting is read far less surely than print, and a misread entry looks exactly like a
    // wrong one; the verdict says both, and the reading under the ring is there to be checked.
    case 'wrong':
      return progress.cells.length === 1
        ? `${entries}; the red one is wrong or misread.`
        : `${entries}; the ${progress.cells.length} red ones are wrong or misread.`;
    case 'clash':
      return `${entries}; the red ones repeat.`;
    case 'stuck':
      return `${entries}; at least one is wrong.`;
    case 'completable':
      return `${entries}; still completable, but not to one answer.`;
    case 'valid':
      return 'Full and nothing repeats: all the rules can ask of several answers.';
  }
}

/** What a hint says, for the line under the photo; the drawing on the photo says where. */
function describeHint(hint: Hint | null): string {
  if (!hint) return 'No technique applies here.';
  const mistakes = hint.wrongValues.length + hint.missingCandidates.length;
  if (mistakes > 0)
    return mistakes === 1
      ? 'Before anything else: the ringed entry is not the answer — or was misread.'
      : `Before anything else: the ${mistakes} ringed entries are not the answer — or were misread.`;
  if (!hint.step) return 'No technique applies here.';
  return hint.note ? `${hint.step.strategy}: ${hint.note}` : `${hint.step.strategy} — look at the ringed cells.`;
}

// ---------------------------------------------------------------------------------------------
// The photo and what is drawn on it
// ---------------------------------------------------------------------------------------------

/**
 * The picture — a photo, or the camera — with a 9x9 drawing laid onto the paper by a CSS
 * `matrix3d` alone. A photo is cropped to the grid so that its cells are big enough to tap; the
 * camera is shown whole, because a crop that followed the paper would move the picture under it.
 */
function Stage({
  width,
  height,
  corners,
  crop = false,
  squared = false,
  lost = false,
  media,
  under,
  children,
}: {
  /** The picture's own size, in pixels. */
  width: number;
  height: number;
  /** The grid's corners in the picture's pixels, TL TR BR BL, or null when there is none. */
  corners: Point[] | null;
  crop?: boolean;
  /**
   * Show only a square from the middle of the picture: live, so that the camera takes no more of
   * the screen than the paper needs and the verdict and the buttons fit below it.
   */
  squared?: boolean;
  /** The paper is out of sight: what is drawn on it fades. */
  lost?: boolean;
  /** The picture, positioned by `style`. */
  media: (style: React.CSSProperties) => React.ReactNode;
  /** Drawn on the paper under the reading: the help, in `SudokuGrid`'s overlay mode. */
  under?: React.ReactNode;
  children?: React.ReactNode;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const [shown, setShown] = useState(0);
  useEffect(() => {
    const element = ref.current;
    if (!element) return;
    const observer = new ResizeObserver(() => setShown(element.clientWidth));
    observer.observe(element);
    setShown(element.clientWidth);
    return () => observer.disconnect();
  }, []);

  // The part of the picture to show round the grid.
  const whole = { x: 0, y: 0, width, height };
  const side = Math.min(width, height);
  const part =
    crop && corners
      ? around(corners, whole)
      : squared
        ? { x: (width - side) / 2, y: (height - side) / 2, width: side, height: side }
        : whole;
  const k = shown > 0 ? shown / part.width : 0;
  const H = corners ? homographyFrom(square(SIDE), corners) : null;
  const view: Homography = [k, 0, -part.x * k, 0, k, -part.y * k, 0, 0, 1];

  return (
    <div className="scan-stage" ref={ref} style={{ aspectRatio: `${part.width} / ${part.height}` }}>
      {media({ width: width * k, left: -part.x * k, top: -part.y * k })}
      {H && k > 0 && (
        <div
          className={lost ? 'scan-projection lost' : 'scan-projection'}
          style={{ width: SIDE, height: SIDE, transform: cssMatrix3d(compose(view, H)) }}
        >
          {under && <div className="scan-help-layer">{under}</div>}
          <svg viewBox={`0 0 ${SIDE} ${SIDE}`} width={SIDE} height={SIDE}>
            {children}
          </svg>
        </div>
      )}
    </div>
  );
}

/** A reading's corners in the pixels of the picture it was read from, rather than its frame's. */
function pictureCorners(reading: Reading): Point[] | null {
  return reading.corners?.map((p) => ({ x: p.x / reading.scale, y: p.y / reading.scale })) ?? null;
}

/** Whether two frames' cells say the same — the same classes, as surely decided — for keeping one array. */
function sameCells(a: readonly LiveCell[] | null, b: readonly LiveCell[] | null): boolean {
  if (a === b) return true;
  if (!a || !b) return false;
  return a.every((cell, i) => {
    const other = b[i]!;
    return cell.klass === other.klass && cell.decided === other.decided && cell.confidence < DOUBT === other.confidence < DOUBT;
  });
}

/** What the camera is doing, for the line under its picture. */
function describeLive(live: Live | null, frozen: boolean): string {
  if (frozen) return 'Frozen: tap a cell to correct it.';
  if (!live) return 'Starting…';
  if (!live.corners || live.lost) return 'Fill the square with a 9×9 sudoku.';
  const cells = live.cells;
  const settled = cells?.filter((cell) => cell.decided).length ?? 0;
  if (!live.frame.steady && settled < 81) return 'Hold still…';
  if (settled < 81) return `Reading… ${settled} of 81 cells.`;
  return 'Reading live: write on the paper.';
}

/** A cell's name, in words. */
function where(cell: number): string {
  return `row ${Math.floor(cell / 9) + 1}, column ${(cell % 9) + 1}`;
}

/** The grid's bounding box with a margin, inside the picture. */
function around(corners: readonly Point[], photo: { width: number; height: number }) {
  const xs = corners.map((p) => p.x);
  const ys = corners.map((p) => p.y);
  const margin = 0.06 * Math.max(Math.max(...xs) - Math.min(...xs), Math.max(...ys) - Math.min(...ys));
  const x = Math.max(0, Math.min(...xs) - margin);
  const y = Math.max(0, Math.min(...ys) - margin);
  return {
    x,
    y,
    width: Math.min(photo.width, Math.max(...xs) + margin) - x,
    height: Math.min(photo.height, Math.max(...ys) + margin) - y,
  };
}

/**
 * Every cell's reading and a target to tap it by. A cell with a digit read in it, or read with doubt,
 * is tinted whole — green when it was read surely or put right, amber while in doubt (live, also while its votes
 * have not settled), red when the verdict says it is wrong — and the digit read is written small
 * in its corner, upright for a clue and slanted for an entry, so a misreading can be seen against
 * the paper's own. Pencil marks are a dot: they read as nothing.
 */
function Cells({
  cells,
  classes,
  fixes,
  ringed,
  selected,
  onSelect,
}: {
  cells: readonly CellReading[];
  classes: readonly number[];
  fixes: ReadonlyMap<number, number>;
  ringed: readonly number[];
  selected: number | null;
  onSelect: (cell: number) => void;
}) {
  const rings = new Set(ringed);
  return (
    <>
      {cells.map((cell, i) => {
        const x = (i % 9) * CELL;
        const y = Math.floor(i / 9) * CELL;
        const klass = classes[i]!;
        const digit = printedDigit(klass) || handwrittenDigit(klass);
        const fixed = fixes.has(i);
        const decided = (cell as Partial<LiveCell>).decided !== false;
        const doubt = !fixed && cell.klass !== EMPTY && (cell.confidence < DOUBT || !decided);
        const tint = rings.has(i) ? ' wrong' : doubt ? ' doubt' : ' good';
        return (
          <g key={i}>
            {(digit || fixed || doubt) && <rect className={`scan-tint${tint}`} x={x + 2} y={y + 2} width={CELL - 4} height={CELL - 4} rx={6} />}
            {digit ? (
              <text className={handwrittenDigit(klass) ? 'scan-read entry' : 'scan-read'} x={x + 15} y={y + 17}>
                {digit}
              </text>
            ) : fixed ? (
              <text className="scan-read" x={x + 15} y={y + 17}>
                –
              </text>
            ) : cell.klass === CLUTTER ? (
              // pencil marks: written, but neither a clue nor an entry
              <circle className={doubt ? 'scan-other doubt' : 'scan-other'} cx={x + 14} cy={y + 14} r={5} />
            ) : null}
            <rect
              className={i === selected ? 'scan-cell selected' : 'scan-cell'}
              x={x + 3}
              y={y + 3}
              width={CELL - 6}
              height={CELL - 6}
              rx={8}
              onClick={() => onSelect(i)}
            >
              <title>{`Row ${Math.floor(i / 9) + 1}, column ${(i % 9) + 1}`}</title>
            </rect>
          </g>
        );
      })}
    </>
  );
}

/**
 * Putting one cell right: a printed digit, a written one, nothing, or back to what the reader
 * said. Printed or written is a switch over one row of digits, starting at whichever the cell holds.
 */
function Corrector({
  cell,
  read,
  fixed,
  doubtful,
  onFix,
  onDone,
}: {
  cell: number;
  /** What the reader said, as a class of `digits.ts`, pencil marks taken as nothing. */
  read: number;
  fixed: number | undefined;
  /** The reader was not sure, so choosing what it read is a confirmation and is kept as one. */
  doubtful: boolean;
  onFix: (klass: number | null) => void;
  onDone: () => void;
}) {
  const current = fixed ?? read;
  const [hand, setHand] = useState(handwrittenDigit(current) > 0);
  const shown = hand ? handwrittenDigit(current) : printedDigit(current);
  const choose = (klass: number) => {
    onFix(klass === read && !doubtful ? null : klass);
    onDone();
  };
  return (
    <div className="scan-corrector pad-in">
      <p className="muted">
        Row {Math.floor(cell / 9) + 1}, column {(cell % 9) + 1}: what is there?
      </p>
      <div className="scan-kind" role="group" aria-label="Printed or written in">
        <button className={hand ? undefined : 'on'} aria-pressed={!hand} data-sound="click" onClick={() => setHand(false)}>
          Printed
        </button>
        <button className={hand ? 'on' : undefined} aria-pressed={hand} data-sound="click" onClick={() => setHand(true)}>
          Written in
        </button>
      </div>
      <div className="scan-pad" role="group" aria-label={hand ? 'Written digit' : 'Printed digit'}>
        {[1, 2, 3, 4, 5, 6, 7, 8, 9].map((digit) => (
          <button
            key={digit}
            className={shown === digit ? 'on' : undefined}
            aria-pressed={shown === digit}
            data-sound="click"
            onClick={() => choose(hand ? HANDWRITTEN + digit : digit)}
          >
            {digit}
          </button>
        ))}
        <button
          className={current === EMPTY ? 'on wide' : 'wide'}
          aria-pressed={current === EMPTY}
          data-sound="click"
          onClick={() => choose(EMPTY)}
        >
          Nothing
        </button>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------------------------
// The Scanned list
// ---------------------------------------------------------------------------------------------

/**
 * What this player and their friends have kept, newest first: each with its difficulty, who scanned
 * it, and a tick once this player has solved it. Opening one opens it by id, like any puzzle. Only
 * the player's own can be named or deleted here, and both are theirs alone — a friend who scanned the
 * same page keeps their name for it, and the puzzle.
 */
function ScannedList({
  playerId,
  reload,
  onStart,
}: {
  playerId: string;
  reload: number;
  onStart: (puzzle: Puzzle) => Promise<void>;
}) {
  const [scans, setScans] = useState<ScannedPuzzle[] | null>(null);
  const [solved, setSolved] = useState<ReadonlySet<string>>(new Set());
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [naming, setNaming] = useState<{ puzzleId: string; text: string } | null>(null);
  const [version, setVersion] = useState(0);

  useEffect(() => {
    let live = true;
    Promise.all([api.getScans(playerId), api.getPlayerResults(playerId)])
      .then(([rows, results]) => {
        if (!live) return;
        setScans(rows);
        setSolved(new Set(results.map((result) => result.puzzleId)));
        setError(null);
      })
      .catch((err: unknown) => {
        if (live) setError(err instanceof ApiError ? err.message : String(err));
      });
    return () => {
      live = false;
    };
  }, [playerId, reload, version]);

  async function open(scan: ScannedPuzzle) {
    setBusy(true);
    setError(null);
    try {
      await onStart(await api.getPuzzle(scan.puzzleId));
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
      setBusy(false);
    }
  }

  async function saveName() {
    if (!naming) return;
    setBusy(true);
    try {
      await api.setScanLabel(playerId, naming.puzzleId, { label: naming.text.trim() || null });
      setNaming(null);
      setVersion((n) => n + 1);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  }

  /**
   * Takes one of this player's own scans out of their list. Their game in progress on it goes too,
   * which is why the question says so; their solves of it stay, and a friend who scanned the same
   * page keeps it — in this list as well, under the friend's name.
   */
  async function remove(scan: ScannedPuzzle) {
    const name = scan.label || 'this scanned puzzle';
    const question =
      `Delete ${name} from your Scanned list? A game of it you have going goes too; your solves of it are kept.`;
    if (!window.confirm(question)) return;
    setBusy(true);
    setError(null);
    try {
      await api.deleteScan(playerId, scan.puzzleId);
      setVersion((n) => n + 1);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <h2 className="section-head">Scanned</h2>
      {error && <p className="banner error">{error}</p>}
      {scans === null && !error && <p className="muted pad-in">Loading…</p>}
      {scans?.length === 0 && (
        <p className="muted pad-in">
          Nothing kept yet. A proper puzzle you scan is kept here, and so are your friends'.
        </p>
      )}
      {scans && scans.length > 0 && (
        <ul className="cards">
          {scans.map((scan) => {
            const name = scan.label || 'Scanned puzzle';
            return (
              <li key={scan.puzzleId}>
                {naming?.puzzleId === scan.puzzleId ? (
                  <form
                    className="card row scan-naming"
                    onSubmit={(event) => {
                      event.preventDefault();
                      void saveName();
                    }}
                  >
                    <input
                      autoFocus
                      maxLength={128}
                      value={naming.text}
                      placeholder="What do you call it?"
                      aria-label="Name"
                      onChange={(event) => setNaming({ ...naming, text: event.target.value })}
                    />
                    <button type="submit" className="chip primary" disabled={busy}>Save</button>
                    <button type="button" className="chip" onClick={() => setNaming(null)}>Cancel</button>
                  </form>
                ) : (
                  <div className="card row">
                    <button className="card-open" disabled={busy} onClick={() => void open(scan)}>
                      <span className="card-text">
                        <span className="card-name">
                          {name}
                          {solved.has(scan.puzzleId) && <span className="scan-solved" title="Solved"> ✓</span>}
                        </span>
                        <span className="card-blurb">{describeScanners(scan)}</span>
                      </span>
                      <RatingTag label={describeRating(scan)} />
                    </button>
                    {scan.mine && (
                      <button
                        className="chip"
                        title="Give it a name in your list"
                        onClick={() => setNaming({ puzzleId: scan.puzzleId, text: scan.label ?? '' })}
                      >
                        Name
                      </button>
                    )}
                    {scan.mine && (
                      <button
                        className="chip"
                        title="Take it out of your Scanned list"
                        disabled={busy}
                        onClick={() => void remove(scan)}
                      >
                        Delete
                      </button>
                    )}
                  </div>
                )}
              </li>
            );
          })}
        </ul>
      )}
    </>
  );
}

/** Who scanned it, for the line under its name: you, a friend, or both, and who was first. */
export function describeScanners(scan: ScannedPuzzle): string {
  const when = new Date(scan.scannedAt).toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
  const others = scan.mine ? scan.scannedBy.slice(1) : scan.scannedBy;
  const who = scan.mine
    ? others.length > 0 ? `You and ${others.join(', ')}` : 'You'
    : others.join(', ');
  const first = scan.firstScannedBy && !scan.scannedBy.includes(scan.firstScannedBy)
    ? ` · first by ${scan.firstScannedBy}`
    : '';
  return `${who} · ${when}${first}`;
}

// ---------------------------------------------------------------------------------------------
// What the reader saw
// ---------------------------------------------------------------------------------------------


function DebugView({ reading }: { reading: Reading }) {
  const ink = useRef<HTMLCanvasElement>(null);
  const patches = useRef<HTMLCanvasElement>(null);
  const inputs = useRef<HTMLCanvasElement>(null);
  const debug = reading.debug;

  useEffect(() => {
    if (!debug) return;
    const { found } = debug;
    paint(ink.current, found.width, found.height, (i) => (debug.ink[i] ? 0 : 255));
    if (debug.patches.length === 0) return;
    paint(patches.current, 9 * debug.patch, 9 * debug.patch, (i) => debug.patches[mosaic(i, debug.patch)]!);
    paint(inputs.current, 9 * debug.input, 9 * debug.input, (i) => 255 - debug.inputs[mosaic(i, debug.input)]!);
  }, [debug]);

  const t = reading.timings;
  return (
    <div className="pad-in scan-debug">
      <p className="muted">
        Frame {reading.frame.width}×{reading.frame.height}. Drawing it {t.scale.toFixed(1)} ms, finding the grid{' '}
        {t.find.toFixed(1)} ms, cutting the cells {t.cut.toFixed(1)} ms, reading them {t.classify.toFixed(1)} ms.
      </p>
      {debug ? (
        <>
          <p className="muted">The ink the grid was found in:</p>
          <canvas ref={ink} />
          {debug.patches.length > 0 && (
            <>
              <p className="muted">Every cell as cut, and what the reader was shown:</p>
              <canvas ref={patches} />
              <canvas ref={inputs} />
            </>
          )}
        </>
      ) : (
        <p className="muted">Open the photo again to see the cells as cut.</p>
      )}
      {reading.cells && (
        <table className="scan-classes">
          <tbody>
            {Array.from({ length: 9 }, (_, r) => (
              <tr key={r}>
                {reading.cells!.slice(r * 9, r * 9 + 9).map((cell, c) => (
                  <td key={c} className={cell.confidence < DOUBT ? 'doubt' : undefined}>
                    {CLASS_NAMES[cell.klass]}
                    <br />
                    {Math.round(cell.confidence * 100)}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}

/** How the camera is keeping up: the frame rate, and where each frame's time goes. */
function LiveDebug({ live }: { live: Live }) {
  const { frame } = live;
  const t = frame.timings;
  const undecided = live.cells?.filter((cell) => !cell.decided).length ?? 81;
  return (
    <div className="pad-in scan-debug">
      <p className="muted">
        Frame {frame.frame.width}×{frame.frame.height}, {live.rate.toFixed(1)} a second, budget rung {live.level}{' '}
        (finding at {EFFORTS[live.level]!.findSide}, cutting at {EFFORTS[live.level]!.readSide}, reading one frame in{' '}
        {EFFORTS[live.level]!.readEvery}). Grabbing it {frame.grab.toFixed(1)} ms,
        drawing it {t.scale.toFixed(1)} ms, finding the grid {t.find.toFixed(1)} ms
        {frame.steady
          ? `, cutting the cells ${t.cut.toFixed(1)} ms, reading ${frame.classified} of them ${t.classify.toFixed(1)} ms`
          : ', not steady'}
        . {undecided} undecided.
      </p>
      {live.cells && (
        <table className="scan-classes">
          <tbody>
            {Array.from({ length: 9 }, (_, r) => (
              <tr key={r}>
                {live.cells!.slice(r * 9, r * 9 + 9).map((cell, c) => (
                  <td key={c} className={cell.decided ? undefined : 'doubt'}>
                    {CLASS_NAMES[cell.klass]}
                    <br />
                    {Math.round(cell.confidence * 100)}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}

/** Where pixel `i` of a 9x9 mosaic of `side`-pixel tiles is in the tiles laid end to end. */
function mosaic(i: number, side: number): number {
  const width = 9 * side;
  const x = i % width;
  const y = Math.floor(i / width);
  const cell = Math.floor(y / side) * 9 + Math.floor(x / side);
  return cell * side * side + (y % side) * side + (x % side);
}

function paint(canvas: HTMLCanvasElement | null, width: number, height: number, value: (i: number) => number) {
  if (!canvas) return;
  canvas.width = width;
  canvas.height = height;
  const context = canvas.getContext('2d');
  if (!context) return;
  const image = context.createImageData(width, height);
  for (let i = 0; i < width * height; i++) {
    const v = value(i);
    image.data[i * 4] = image.data[i * 4 + 1] = image.data[i * 4 + 2] = v;
    image.data[i * 4 + 3] = 255;
  }
  context.putImageData(image, 0, 0);
}
