import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react';

/** How far in a board may be taken. Past this a 16x16 cell is bigger than a fingertip needs. */
const MAX_SCALE = 5;

/** How much one Shift+Numpad keystroke moves the scale. Chosen to feel like one wheel tick. */
const KEY_ZOOM_STEP = 1.2;

/** Below this much movement a two-finger gesture has not really started. */
const IDLE = { scale: 1, x: 0, y: 0 };

/**
 * How far inside the frame's edge something brought into view has to sit, in frame pixels. Enough
 * that a ring round an edge cell is clear of the frame rather than touching it.
 */
const REVEAL_MARGIN = 24;

/** How long the view takes to glide to something it is bringing into view. */
const GLIDE_MS = 320;

export interface View {
  scale: number;
  x: number;
  y: number;
}

/** What one pointer is doing, in the frame's own coordinates. */
interface Point {
  x: number;
  y: number;
}

/** A region of the board, in the unzoomed content's own pixels. */
export interface Box {
  left: number;
  top: number;
  right: number;
  bottom: number;
}

/**
 * Something on the board to bring into view.
 *
 * A selector rather than a list of cells because the frame knows nothing about what it zooms: it
 * measures whatever the selector finds inside it, as drawn. The key is what makes it happen — a new
 * key is a new request, so asking twice for the same cells moves the view twice if it has to.
 */
export interface Reveal {
  key: number;
  selector: string;
}

interface BoardZoomProps {
  /**
   * Resets the view whenever it changes. The puzzle's id: a new board is a new board, and coming
   * to it still zoomed into the corner somebody left the last one in would be a puzzle that opens
   * broken.
   */
  resetOn?: unknown;
  /** Brought into view, if it is not in view already, whenever its key changes. */
  reveal?: Reveal;
  children: ReactNode;
}

/**
 * Pinch to zoom and drag to pan — **the board, and nothing else on the screen**.
 *
 * A 16x16 on a phone is 256 cells across five inches, and reading it needs magnification. The
 * browser will happily provide that, and what it magnifies is the page: the pad and the row of
 * actions scale and slide with the grid, so the keys go off the bottom of the screen and the one
 * thing you zoomed in to do — put a number in a cell — becomes the thing you cannot do. That is
 * not a settings problem or a layout problem; it is the wrong element being zoomed.
 *
 * So this frame takes the gesture itself. `touch-action: none` is what stops the browser claiming
 * it first, and is the whole reason this cannot be done in CSS alone. Everything outside the frame
 * — the header, the pad, the actions — is untouched and stays exactly where it was put.
 *
 * **One finger selects, two fingers move.** Tapping a cell has to keep working at any zoom, and it
 * is the single most common thing anybody does here, so a one-finger drag is not a pan: the
 * pointer goes straight through to the grid underneath and selects. Two fingers pinch and drag
 * together, which is the gesture every map has taught, and which cannot be confused with a tap.
 * Panning with one finger would mean deciding mid-gesture whether a touch was a tap or a drag, and
 * getting that wrong puts a digit in a cell nobody chose.
 *
 * The scale and the offset move together, from the midpoint between the two fingers: the point of
 * the board under that midpoint stays under it for the whole gesture, which is what makes a pinch
 * feel like it is moving the paper rather than a number in a box.
 *
 * A mouse has no second finger, so it gets its own gestures rather than a worse imitation of
 * touch's: **Ctrl+left-drag pans**, and **Shift+Numpad +/- zooms**, a chord and a key pair neither
 * bound to anything else on this screen.
 */
export function BoardZoom({ resetOn, reveal, children }: BoardZoomProps) {
  const [view, setView] = useState<View>(IDLE);
  // Only for the cursor — the pan itself reads and writes `mousePan.current` directly, a ref rather
  // than state because it changes on every pointermove and has no reason to trigger a render.
  const [panning, setPanning] = useState(false);
  // Whether the view is easing towards something it is bringing into view. Only then: a gesture
  // has to track the fingers exactly, and an eased pinch is one that lags behind them.
  const [gliding, setGliding] = useState(false);
  const frame = useRef<HTMLDivElement>(null);
  const content = useRef<HTMLDivElement>(null);

  // The view as last rendered, for the one reader that must not re-run every time it changes.
  const shown = useRef(view);
  shown.current = view;

  /** Every pointer currently down on the frame, by id. Two of them is a gesture. */
  const pointers = useRef(new Map<number, Point>());

  /** Where the gesture started: what the fingers were doing, and what the view was. */
  const from = useRef<{ gap: number; centre: Point; anchor: Point; view: View } | null>(null);

  /** Where a Ctrl+left-drag pan started: the pointer's position, and the view under it. */
  const mousePan = useRef<{ x: number; y: number; view: View } | null>(null);

  useEffect(() => setView(IDLE), [resetOn]);

  // A glide is over once it has had its time, whether or not a transition ever ran: one left on
  // would ease the next pinch.
  useEffect(() => {
    if (!gliding) return;

    const timer = setTimeout(() => setGliding(false), GLIDE_MS);
    return () => clearTimeout(timer);
  }, [gliding]);

  /**
   * Keeps the frame covered.
   *
   * At scale 1 there is nothing to pan and the offset is pinned to zero; above it the content is
   * `scale` frames wide, so the offset may run from the far edge back to the near one. Without
   * this a board can be flicked off the screen entirely, and what is left is a blank rectangle
   * with no way back to the puzzle.
   */
  const settle = useCallback((next: View): View => {
    const box = frame.current?.getBoundingClientRect();
    if (!box || next.scale <= 1) return IDLE;

    /** An offset is at most 0 — the near edge — and at least the far edge, a scale of frames back. */
    const held = (offset: number, span: number) =>
      Math.min(0, Math.max(-(next.scale - 1) * span, offset));

    return {
      scale: next.scale,
      x: held(next.x, box.width),
      y: held(next.y, box.height),
    };
  }, []);

  /**
   * Brings `reveal` into view when it asks.
   *
   * A hint rings its cells wherever they are, and on a board somebody has zoomed into a corner of
   * that is often off the edge — the ring is drawn, in the right place, where nobody can see it. So
   * the view goes to it: panned until it is inside the frame, and zoomed out only as far as it takes
   * to fit. Nothing moves when it is already in view, because moving a board the player was looking
   * at is a cost, and nothing moves at all on a board that is not zoomed, where everything is.
   *
   * Measured against the moving part itself rather than the view in state: what is on screen may
   * still be gliding towards that view, and its drawn size says what scale it is drawn at now.
   */
  useLayoutEffect(() => {
    const inner = content.current;
    const box = frame.current?.getBoundingClientRect();
    if (!reveal || !inner || !box || inner.offsetWidth === 0) return;

    const drawn = inner.getBoundingClientRect();
    const scale = drawn.width / inner.offsetWidth;
    let target: Box | null = null;

    for (const element of inner.querySelectorAll(reveal.selector)) {
      const r = element.getBoundingClientRect();
      const left = (r.left - drawn.left) / scale;
      const top = (r.top - drawn.top) / scale;
      const right = (r.right - drawn.left) / scale;
      const bottom = (r.bottom - drawn.top) / scale;

      target = target
        ? {
            left: Math.min(target.left, left),
            top: Math.min(target.top, top),
            right: Math.max(target.right, right),
            bottom: Math.max(target.bottom, bottom),
          }
        : { left, top, right, bottom };
    }
    if (!target) return;

    const next = revealing(shown.current, { width: box.width, height: box.height }, target);
    if (!next) return;

    setGliding(true);
    setView(settle(next));
    // The key is the request; the selector only changes with it.
  }, [reveal?.key, reveal?.selector, settle]);

  /** A pointer's position inside the frame, which is the space the transform is written in. */
  const at = (event: React.PointerEvent): Point => {
    const box = frame.current?.getBoundingClientRect();

    return { x: event.clientX - (box?.left ?? 0), y: event.clientY - (box?.top ?? 0) };
  };

  /**
   * Starts a Ctrl+left-drag pan. Capture phase, and deliberately: `SudokuGrid` selects on
   * `pointerdown`, not on click, so by the time this same event reaches the ordinary bubble-phase
   * handler below the cell under the cursor would already be selected. Running first and calling
   * `stopPropagation` is what keeps a pan from also being a stray tap.
   */
  const onPointerDownCapture = (event: React.PointerEvent) => {
    if (event.pointerType !== 'mouse' || event.button !== 0 || !event.ctrlKey) return;

    event.stopPropagation();
    event.preventDefault();
    // Keeps the drag going even once the cursor leaves the frame, the way a mouse drag should.
    frame.current?.setPointerCapture(event.pointerId);

    setView((current) => {
      mousePan.current = { x: event.clientX, y: event.clientY, view: current };
      return current;
    });
    setPanning(true);
  };

  const onPointerDown = (event: React.PointerEvent) => {
    // a finger on the board takes over from a glide still easing towards a hint
    setGliding(false);
    pointers.current.set(event.pointerId, at(event));

    // Only on the second finger, and deliberately without capturing the first: the one-finger case
    // has to reach the grid underneath, because that is how a cell is chosen.
    if (pointers.current.size === 2) begin();
  };

  const onPointerMove = (event: React.PointerEvent) => {
    const pan = mousePan.current;
    if (pan) {
      setView(
        settle({
          scale: pan.view.scale,
          x: pan.view.x + (event.clientX - pan.x),
          y: pan.view.y + (event.clientY - pan.y),
        }),
      );
      return;
    }

    if (!pointers.current.has(event.pointerId)) return;

    pointers.current.set(event.pointerId, at(event));

    const start = from.current;
    if (!start || pointers.current.size !== 2) return;

    const [a, b] = [...pointers.current.values()];
    const gap = distance(a!, b!);
    const centre = { x: (a!.x + b!.x) / 2, y: (a!.y + b!.y) / 2 };

    const scale = clamp((start.gap > 0 ? gap / start.gap : 1) * start.view.scale);

    // The anchor is the board point the fingers took hold of; it stays under them, which is what
    // makes the pinch move the paper rather than resize a picture of it.
    setView(settle({ scale, x: centre.x - start.anchor.x * scale, y: centre.y - start.anchor.y * scale }));
  };

  const onPointerUp = (event: React.PointerEvent) => {
    if (mousePan.current) {
      mousePan.current = null;
      setPanning(false);
      return;
    }

    pointers.current.delete(event.pointerId);

    // A finger lifted ends the gesture, and a finger put back down starts a fresh one from where
    // the view now is — so a pinch, a re-grip and another pinch is continuous rather than a jump.
    from.current = null;
    if (pointers.current.size === 2) begin();
  };

  function begin() {
    const [a, b] = [...pointers.current.values()];
    if (!a || !b) return;

    const centre = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };

    setView((current) => {
      from.current = {
        gap: distance(a, b),
        centre,
        anchor: {
          x: (centre.x - current.x) / current.scale,
          y: (centre.y - current.y) / current.scale,
        },
        view: current,
      };

      return current;
    });
  }

  /** Scales by `factor` around `point`, which stays under it — the wheel's anchor and the keyboard's. */
  const zoomAt = useCallback(
    (point: Point, factor: number) => {
      setView((current) => {
        const scale = clamp(current.scale * factor);
        const anchor = { x: (point.x - current.x) / current.scale, y: (point.y - current.y) / current.scale };

        return settle({ scale, x: point.x - anchor.x * scale, y: point.y - anchor.y * scale });
      });
    },
    [settle],
  );

  /**
   * The wheel, so this is reachable without a touchscreen.
   *
   * Not `ctrl`-wheel, which is the browser's own page zoom and is a passive listener's to refuse
   * rather than ours. There is nothing to scroll on the board screen, so a plain wheel over it
   * has no other job.
   */
  const onWheel = (event: React.WheelEvent) => {
    const box = frame.current?.getBoundingClientRect();
    if (!box || event.ctrlKey) return;

    zoomAt({ x: event.clientX - box.left, y: event.clientY - box.top }, event.deltaY < 0 ? 1.15 : 1 / 1.15);
  };

  /**
   * Shift+Numpad +/-, so zooming is reachable without a pointer at all. Chosen because it was
   * unbound: no other chord on this screen uses the numeric keypad, Shift included.
   *
   * Anchored on the frame's own centre rather than a cursor position — a keystroke has no cursor
   * to speak of, and the middle of the view is the nearest thing to "where you are looking".
   */
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (!event.shiftKey || event.ctrlKey || event.metaKey || event.altKey) return;
      if (event.code !== 'NumpadAdd' && event.code !== 'NumpadSubtract') return;

      const box = frame.current?.getBoundingClientRect();
      if (!box) return;

      event.preventDefault();
      zoomAt({ x: box.width / 2, y: box.height / 2 }, event.code === 'NumpadAdd' ? KEY_ZOOM_STEP : 1 / KEY_ZOOM_STEP);
    };

    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [zoomAt]);

  return (
    <div
      className={panning ? 'boardzoom panning' : 'boardzoom'}
      ref={frame}
      onPointerDownCapture={onPointerDownCapture}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={onPointerUp}
      onPointerCancel={onPointerUp}
      onWheel={onWheel}
    >
      <div
        className={gliding ? 'boardzoom-inner gliding' : 'boardzoom-inner'}
        ref={content}
        style={{
          transform: `translate(${view.x}px, ${view.y}px) scale(${view.scale})`,
          transitionDuration: gliding ? `${GLIDE_MS}ms` : undefined,
        }}
      >
        {children}
      </div>

      {/*
        The way back, and it only exists when there is somewhere to come back from. Pinching out
        again works, but a board dragged to a corner is exactly when somebody has lost their place,
        and "pinch until it looks right" is a poor answer to that.
      */}
      {view.scale > 1 && (
        <button className="chip fit" onClick={() => setView(IDLE)}>
          Fit
        </button>
      )}
    </div>
  );
}

/**
 * Where the view has to go for `target` to be seen, or null when it is seen already.
 *
 * Within the frame by {@link REVEAL_MARGIN} on every side counts as seen. Otherwise the target is
 * centred, at the scale it is already at if it fits there and smaller if it does not — never
 * larger, because the player chose how far in to be and the target being small is no reason to
 * overrule them. The result is not yet held to the frame's edges; `settle` does that, and a target
 * by the board's edge then ends up by the frame's edge rather than in its middle, still in view.
 */
export function revealing(
  view: View,
  frame: { width: number; height: number },
  target: Box,
): View | null {
  if (view.scale <= 1) return null;

  const margin = Math.min(REVEAL_MARGIN, frame.width / 6, frame.height / 6);
  const seen =
    target.left * view.scale + view.x >= margin &&
    target.top * view.scale + view.y >= margin &&
    target.right * view.scale + view.x <= frame.width - margin &&
    target.bottom * view.scale + view.y <= frame.height - margin;
  if (seen) return null;

  const scale = clamp(
    Math.min(
      view.scale,
      (frame.width - margin * 2) / Math.max(1, target.right - target.left),
      (frame.height - margin * 2) / Math.max(1, target.bottom - target.top),
    ),
  );

  return {
    scale,
    x: frame.width / 2 - ((target.left + target.right) / 2) * scale,
    y: frame.height / 2 - ((target.top + target.bottom) / 2) * scale,
  };
}

function distance(a: Point, b: Point): number {
  return Math.hypot(a.x - b.x, a.y - b.y);
}

function clamp(scale: number): number {
  return Math.min(MAX_SCALE, Math.max(1, scale));
}
