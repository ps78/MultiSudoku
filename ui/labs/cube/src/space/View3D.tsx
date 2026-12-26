import { memo, useEffect, useRef, useState } from 'react';
import { fitDistance, orbitCamera, type Camera } from './camera';
import { Renderer } from './gl';
import { Scene, buildCube, buildSubcube, pick, pickHidden, type Palette, type RGB, type SceneState } from './scene';
import type { ViewStore } from './store';

/**
 * One 3D view — the whole cube or the selected sub-cube — on a canvas of its own.
 *
 * **React hands it a board; the canvas draws on its own clock.** A render of this component only
 * marks the picture stale. Drawing happens in a `requestAnimationFrame` loop that does nothing at
 * all unless something moved — the board, the orientation, the pointer, an animation still running
 * — so an idle page costs nothing, and turning the cube is a few hundred microseconds a frame that
 * React never hears about. The pointer's moves go to the shared `ViewStore`, not to state, for the
 * same reason.
 *
 * Pointer: drag to turn (both views turn together), wheel or pinch to zoom this one, and a press
 * that did not move is a click on the cell drawn under it. Two clicks on one cell in quick
 * succession are a double — counted here rather than left to `dblclick`, which a phone may not send.
 * A right click, or a click with Shift, is a strike. In the cube narrowed to a sub-cube, a click
 * inside the wire box of a sub-cube whose cells are hidden is a `box`, with that sub-cube's middle
 * cell; a click on nothing at all is `empty`, with -1.
 */

export type CellAction = 'click' | 'double' | 'strike' | 'box' | 'empty';

interface View3DProps {
  kind: 'cube' | 'subcube';
  state: SceneState;
  store: ViewStore;
  /** Whether the cube's sub-cubes are pulled apart. */
  spread: boolean;
  /** The resolved theme, so the colours are read again when it changes. */
  theme: string;
  label: string;
  onCell: (cell: number, action: CellAction) => void;
}

const DOUBLE_MS = 380;
const SPREAD_MS = 320;
/** How long the cells take to fade in or out when the cube is narrowed to a sub-cube or opened up. */
const FOCUS_MS = 280;

function View3DImpl(props: View3DProps) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const latest = useRef(props);
  latest.current = props;
  // a render means something it draws has changed
  const stale = useRef(true);
  stale.current = true;
  const [failed, setFailed] = useState<string | null>(null);

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    let renderer: Renderer | null = null;
    try {
      renderer = new Renderer(canvas);
    } catch (error) {
      setFailed(error instanceof Error ? error.message : String(error));
      return;
    }

    const scene = new Scene();
    let palette = readPalette(canvas);
    let paletteTheme = latest.current.theme;
    let width = 0;
    let height = 0;
    let dpr = 1;
    const resize = () => {
      width = canvas.clientWidth;
      height = canvas.clientHeight;
      dpr = Math.min(window.devicePixelRatio || 1, 2);
      canvas.width = Math.max(1, Math.round(width * dpr));
      canvas.height = Math.max(1, Math.round(height * dpr));
      stale.current = true;
    };
    resize();
    const observer = new ResizeObserver(resize);
    observer.observe(canvas);

    let zoom = 1;
    let spread = latest.current.spread ? 1 : 0;
    let focus = latest.current.state.focus;
    let focusFrom = focus;
    let focusAt = -Infinity;
    let drawnVersion = -1;
    let drawnAnim = -1;
    let camera: Camera | null = null;
    const reused = orbitCamera(0, 0, 1, 1, 1);
    let last = performance.now();
    let frame = 0;

    const draw = (now: number) => {
      frame = requestAnimationFrame(draw);
      const dt = Math.min(64, now - last);
      last = now;
      const p = latest.current;
      const store = p.store;
      store.tick(now);
      if (p.theme !== paletteTheme) {
        palette = readPalette(canvas);
        paletteTheme = p.theme;
        stale.current = true;
      }
      const target = p.kind === 'cube' && p.spread ? 1 : 0;
      const moving = spread !== target;
      if (moving) spread = target > spread ? Math.min(target, spread + dt / SPREAD_MS) : Math.max(target, spread - dt / SPREAD_MS);

      if (p.state.focus !== focus) {
        focusFrom = focus;
        focus = p.state.focus;
        focusAt = now;
      }
      const focusT = Math.min(1, (now - focusAt) / FOCUS_MS);

      const busy = moving || focusT < 1 || now < scene.busyUntil;
      if (!stale.current && store.version === drawnVersion && p.state.anim.version === drawnAnim && !busy) return;
      if (width === 0 || height === 0 || !renderer || renderer.lost) return;
      stale.current = false;
      drawnVersion = store.version;
      drawnAnim = p.state.anim.version;

      const hover = store.hover >= 0 ? store.hover : store.coarse ? p.state.selected : -1;
      const f = { now, hover, spread, pal: palette, focusFrom, focusT };
      if (p.kind === 'cube') buildCube(scene, p.state, f);
      else buildSubcube(scene, p.state, f);
      camera = orbitCamera(store.yaw, store.pitch, fitDistance(scene.radius) * zoom, width, height, reused);
      renderer.draw(scene, camera, dpr);
    };
    frame = requestAnimationFrame(draw);

    // ---- the pointer ----
    const pointers = new Map<number, { x: number; y: number }>();
    let down: { x: number; y: number; lastX: number; lastY: number; moved: boolean } | null = null;
    let pinch: { distance: number; zoom: number } | null = null;
    let lastClick = { cell: -1, at: 0 };
    let ownHover = false;

    const local = (e: PointerEvent | MouseEvent | WheelEvent) => {
      const rect = canvas.getBoundingClientRect();
      return [e.clientX - rect.left, e.clientY - rect.top] as const;
    };
    const cellAt = (x: number, y: number) => (camera ? pick(scene, camera, x, y) : -1);
    const spanOf = () => {
      const [a, b] = [...pointers.values()];
      return a && b ? Math.hypot(a.x - b.x, a.y - b.y) : 0;
    };

    const onDown = (e: PointerEvent) => {
      if (e.pointerType === 'mouse' && e.button !== 0) return;
      try {
        canvas.setPointerCapture(e.pointerId);
      } catch {
        /* a pointer already gone: the drag still works while it stays over the canvas */
      }
      const [x, y] = local(e);
      pointers.set(e.pointerId, { x, y });
      if (pointers.size >= 2) {
        pinch = { distance: Math.max(1, spanOf()), zoom };
        down = null;
      } else {
        down = { x, y, lastX: x, lastY: y, moved: false };
      }
      latest.current.store.drag(true);
    };
    const onMove = (e: PointerEvent) => {
      const [x, y] = local(e);
      const store = latest.current.store;
      if (pointers.has(e.pointerId)) pointers.set(e.pointerId, { x, y });
      if (pinch && pointers.size >= 2) {
        zoom = clampZoom((pinch.zoom * pinch.distance) / Math.max(1, spanOf()));
        stale.current = true;
        return;
      }
      if (down) {
        if (!down.moved && Math.abs(x - down.x) + Math.abs(y - down.y) > 5) down.moved = true;
        if (down.moved) {
          store.turn((x - down.lastX) * 0.0085, (y - down.lastY) * 0.0085);
          down.lastX = x;
          down.lastY = y;
        }
        return;
      }
      if (e.pointerType !== 'touch') {
        store.setHover(cellAt(x, y));
        ownHover = true;
      }
    };
    const onUp = (e: PointerEvent) => {
      pointers.delete(e.pointerId);
      if (pointers.size < 2) pinch = null;
      const store = latest.current.store;
      if (down && !down.moved && e.type === 'pointerup') {
        const [x, y] = local(e);
        const cell = cellAt(x, y);
        if (cell >= 0) {
          const double = cell === lastClick.cell && e.timeStamp - lastClick.at < DOUBLE_MS;
          lastClick = double ? { cell: -1, at: 0 } : { cell, at: e.timeStamp };
          latest.current.onCell(cell, e.shiftKey ? 'strike' : double ? 'double' : 'click');
        } else {
          lastClick = { cell: -1, at: 0 };
          const geo = latest.current.state.geo;
          const hidden = camera ? pickHidden(scene, camera, geo, x, y) : -1;
          if (hidden >= 0) latest.current.onCell(geo.subcubes[hidden]!.cells[13]!, 'box');
          else latest.current.onCell(-1, 'empty');
        }
      }
      down = null;
      if (pointers.size === 0) store.drag(false);
    };
    const onContext = (e: MouseEvent) => {
      e.preventDefault();
      const [x, y] = local(e);
      const cell = cellAt(x, y);
      if (cell >= 0) latest.current.onCell(cell, 'strike');
    };
    const onEnter = () => latest.current.store.enter();
    const onLeave = () => {
      const store = latest.current.store;
      store.leave();
      if (ownHover) store.setHover(-1);
      ownHover = false;
    };
    const onWheel = (e: WheelEvent) => {
      e.preventDefault();
      zoom = clampZoom(zoom * (1 + e.deltaY * 0.0012));
      latest.current.store.touch();
      stale.current = true;
    };
    const onLost = (e: Event) => e.preventDefault();
    const onRestored = () => {
      try {
        renderer = new Renderer(canvas);
        stale.current = true;
      } catch {
        renderer = null;
      }
    };

    canvas.addEventListener('pointerdown', onDown);
    canvas.addEventListener('pointermove', onMove);
    canvas.addEventListener('pointerup', onUp);
    canvas.addEventListener('pointercancel', onUp);
    canvas.addEventListener('pointerenter', onEnter);
    canvas.addEventListener('pointerleave', onLeave);
    canvas.addEventListener('contextmenu', onContext);
    canvas.addEventListener('wheel', onWheel, { passive: false });
    canvas.addEventListener('webglcontextlost', onLost);
    canvas.addEventListener('webglcontextrestored', onRestored);

    return () => {
      cancelAnimationFrame(frame);
      observer.disconnect();
      canvas.removeEventListener('pointerdown', onDown);
      canvas.removeEventListener('pointermove', onMove);
      canvas.removeEventListener('pointerup', onUp);
      canvas.removeEventListener('pointercancel', onUp);
      canvas.removeEventListener('pointerenter', onEnter);
      canvas.removeEventListener('pointerleave', onLeave);
      canvas.removeEventListener('contextmenu', onContext);
      canvas.removeEventListener('wheel', onWheel);
      canvas.removeEventListener('webglcontextlost', onLost);
      canvas.removeEventListener('webglcontextrestored', onRestored);
      renderer?.dispose();
    };
  }, []);

  if (failed) {
    return (
      <div className="space-nogl" role="img" aria-label={props.label}>
        This view needs WebGL2, which this browser did not give: {failed}.
      </div>
    );
  }
  return <canvas ref={canvasRef} className={`space-canvas space-canvas-${props.kind}`} aria-label={props.label} />;
}

export const View3D = memo(View3DImpl);

function clampZoom(z: number): number {
  return Math.max(0.4, Math.min(2.4, z));
}

// ---- colours ------------------------------------------------------------------------------------

/** The stylesheet's colours as the GPU wants them: three floats from 0 to 1. */
function readPalette(canvas: HTMLCanvasElement): Palette {
  // read inside the lab: the tokens are on its shadow host, not on the document
  const style = getComputedStyle(canvas);
  const get = (name: string, fallback: string): RGB => parseColour(style.getPropertyValue(name).trim() || fallback);
  const dark = ['#de5956', '#fca00c', '#f8f676', '#4dbb91', '#a6ebff', '#0174c7', '#a57cff', '#ff98cc', '#835a00'];
  return {
    digits: dark.map((fallback, i) => get(`--symbol-${i + 1}`, fallback)),
    bg: get('--bg', '#090c11'),
    text: get('--text', '#e6eaf0'),
    muted: get('--muted', '#8b95a7'),
    accent: get('--accent', '#6aa4f5'),
    gold: get('--gold', '#ffcf5a'),
    bad: get('--bad', '#ff5c6c'),
    lime: get('--tier-5', '#c6f432'),
    axis: [get('--axis-x', '#ff6b6b'), get('--axis-y', '#51cf66'), get('--axis-z', '#4dabf7')],
    line: get('--line-thick', '#5d6879'),
  };
}

let probe: CanvasRenderingContext2D | null = null;

export function parseColour(text: string): RGB {
  const hex = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(text);
  if (hex) {
    let h = hex[1]!;
    if (h.length === 3) h = [...h].map((c) => c + c).join('');
    const n = parseInt(h, 16);
    return [((n >> 16) & 255) / 255, ((n >> 8) & 255) / 255, (n & 255) / 255];
  }
  // anything else the stylesheet might say, normalised by a canvas
  probe ??= document.createElement('canvas').getContext('2d');
  if (probe) {
    probe.fillStyle = '#000';
    probe.fillStyle = text;
    const normal = probe.fillStyle;
    if (normal.startsWith('#')) return parseColour(normal);
    const m = /rgba?\(([^)]+)\)/.exec(normal);
    if (m) {
      const [r, g, b] = m[1]!.split(',').map((v) => Number(v.trim()));
      return [(r ?? 0) / 255, (g ?? 0) / 255, (b ?? 0) / 255];
    }
  }
  return [0.5, 0.5, 0.5];
}
