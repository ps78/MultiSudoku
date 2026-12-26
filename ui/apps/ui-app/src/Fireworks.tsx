import { useEffect, useRef } from 'react';
import { playSound } from './sound';

/**
 * A display over the finished board.
 *
 * Mounted only once a puzzle is solved and unmounted when the board is left, so there is no canvas
 * and no animation frame anywhere else in the app. One canvas rather than a few hundred elements:
 * a burst is two hundred particles and a display is several bursts at once, which is the one thing
 * on this app that the DOM would be the wrong tool for.
 *
 * Nothing here is interactive — `pointer-events: none` on the layer — so the board underneath can
 * still be looked at, scrolled and left while it plays.
 *
 * The sound comes from the same two moments the picture does — a shell going up, a shell bursting —
 * rather than from a recording laid alongside, so every bang lands on its burst, and from the side
 * of the screen it is on.
 */

/** How long shells keep being launched. The last burst then finishes on its own. */
const LAUNCH_MS = 4200;

/** Roughly how often a shell goes up, before the jitter that stops them arriving in a rhythm. */
const INTERVAL_MS = 460;

/** Downward pull, in canvas pixels per millisecond squared. Tuned by eye against a phone screen. */
const GRAVITY = 0.00019;

/** Fraction of speed kept per millisecond, which is what makes a burst open fast and then drift. */
const DRAG = 0.9985;

/**
 * The palette a burst draws from: the board's own symbol colours.
 *
 * Read off the document rather than written again here, so the display is in the same sixteen
 * colours the puzzle was, and so it follows the theme — the dark palette is its own search rather
 * than the light one lightened. Six of them, spread across the wheel, because a firework wants
 * separation more than it wants coverage.
 */
const PALETTE_VARS = ['--symbol-1', '--symbol-2', '--symbol-4', '--symbol-5', '--symbol-7', '--symbol-8'];

const FALLBACK = ['#ff5964', '#ffb02e', '#3ddc97', '#5bc8ff', '#b388ff', '#ff8ad4'];

interface Particle {
  x: number;
  y: number;
  vx: number;
  vy: number;
  /** Milliseconds of life left, counted down; the trail fades with it. */
  life: number;
  maxLife: number;
  color: string;
  size: number;
  /** A rising shell, which draws a thin tail and bursts when its fuse runs out. */
  shell: boolean;
}

export function Fireworks() {
  const ref = useRef<HTMLCanvasElement>(null);

  useEffect(() => {
    const canvas = ref.current;
    if (!canvas) return;

    // Somebody who has asked for less movement has asked for this most of all: a full-screen
    // particle display is the loudest thing the app does. Less movement is not less sound, though,
    // and a finish that made none at all would sound like the sound had broken — so the chime a
    // check makes when it finds nothing wrong stands in for the bangs. On a timer, so that an effect
    // run twice over — as development does on purpose — is cancelled the first time, not heard twice.
    if (window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) {
      const chime = window.setTimeout(() => playSound('success'), 0);
      return () => window.clearTimeout(chime);
    }

    // jsdom and anything else without a 2d context: the celebration is decoration, and decoration
    // that throws is worse than decoration that does not appear.
    let ctx: CanvasRenderingContext2D | null = null;
    try {
      ctx = canvas.getContext('2d');
    } catch {
      return;
    }
    if (!ctx) return;

    const colors = readPalette();
    const dpr = Math.min(window.devicePixelRatio || 1, 2);

    /*
     * How sparks pile up where they overlap.
     *
     * Additive on a dark board, which is what a firework does: two sparks crossing are brighter
     * than one, and a dense burst has a white heart. Over the light theme's near-white board that
     * same rule sends everything towards the page's own colour and the display disappears into it,
     * so there it is plain painting instead. The rule is about the canvas's own pixels and not
     * about the page behind it, which is why it has to be chosen rather than looked up.
     */
    const stacking: GlobalCompositeOperation =
      document.documentElement.dataset.theme === 'light' ? 'source-over' : 'lighter';

    let width = 0;
    let height = 0;

    const resize = () => {
      width = canvas.clientWidth;
      height = canvas.clientHeight;
      canvas.width = Math.round(width * dpr);
      canvas.height = Math.round(height * dpr);
      ctx!.setTransform(dpr, 0, 0, dpr, 0, 0);
    };

    resize();
    window.addEventListener('resize', resize);

    // Left of the screen is left of the stereo, but not hard left: a bang entirely in one ear is
    // startling in headphones in a way it never is on a phone's speaker.
    const panFor = (x: number) => (width > 0 ? (x / width - 0.5) * 1.2 : 0);

    const particles: Particle[] = [];
    const started = performance.now();
    let nextLaunch = started + 120;
    let last = started;
    let frame = 0;

    /** A shell, thrown from somewhere along the bottom towards a point in the upper half. */
    const launch = (now: number) => {
      const x = width * (0.15 + Math.random() * 0.7);
      const apex = height * (0.16 + Math.random() * 0.34);
      const fuse = 620 + Math.random() * 360;

      // The speed that reaches the apex in exactly the fuse, so the burst happens where it was
      // aimed rather than wherever the shell has got to. `s = ut + ½at²`, solved for u.
      const rise = height - apex;
      const vy = -(rise / fuse + (GRAVITY * fuse) / 2);

      particles.push({
        x,
        y: height,
        vx: (Math.random() - 0.5) * 0.04,
        vy,
        life: fuse,
        maxLife: fuse,
        color: colors[Math.floor(Math.random() * colors.length)]!,
        size: 1.9,
        shell: true,
      });

      playSound('launch', { pan: panFor(x) });

      nextLaunch = now + INTERVAL_MS * (0.55 + Math.random() * 0.9);
    };

    /**
     * A shell becoming a burst.
     *
     * The speeds are spread over a disc rather than fixed on a ring: a ring of identical speeds is
     * a wire circle, and what a firework actually looks like is dense in the middle and ragged at
     * the edge. The angles are evenly stepped with jitter, for the same reason — evenly spaced is
     * too neat, random alone leaves gaps.
     */
    const burst = (shell: Particle) => {
      const count = 70 + Math.floor(Math.random() * 50);
      const power = 0.18 + Math.random() * 0.12;
      // Every so often one goes up in two colours, which is what stops six bursts looking like one
      // burst repeated.
      const second = Math.random() < 0.35
        ? colors[Math.floor(Math.random() * colors.length)]!
        : shell.color;

      playSound('burst', { pan: panFor(shell.x) });

      for (let i = 0; i < count; i++) {
        const angle = (i / count) * Math.PI * 2 + Math.random() * 0.3;
        const speed = power * (0.35 + Math.sqrt(Math.random()) * 0.65);
        const life = 900 + Math.random() * 900;

        particles.push({
          x: shell.x,
          y: shell.y,
          vx: Math.cos(angle) * speed,
          vy: Math.sin(angle) * speed,
          life,
          maxLife: life,
          color: i % 2 === 0 ? shell.color : second,
          size: 1.1 + Math.random() * 1.5,
          shell: false,
        });
      }
    };

    const step = (now: number) => {
      // Clamped, so a tab that was in the background for a minute does not resume with every
      // particle a screen away from where it was.
      const dt = Math.min(now - last, 34);
      last = now;

      if (now < started + LAUNCH_MS && now >= nextLaunch) launch(now);

      // The trail: instead of clearing the canvas, the previous frame is eaten into. On a
      // transparent overlay that has to be `destination-out` — painting a translucent background
      // colour over it would show as a pane of glass over the board.
      ctx!.globalCompositeOperation = 'destination-out';
      ctx!.fillStyle = `rgba(0, 0, 0, ${1 - Math.pow(0.86, dt / 16)})`;
      ctx!.fillRect(0, 0, width, height);

      ctx!.globalCompositeOperation = stacking;

      for (let i = particles.length - 1; i >= 0; i--) {
        const p = particles[i]!;

        p.life -= dt;

        if (p.life <= 0) {
          if (p.shell) burst(p);
          particles.splice(i, 1);
          continue;
        }

        p.vy += GRAVITY * dt;
        if (!p.shell) {
          const kept = Math.pow(DRAG, dt);
          p.vx *= kept;
          p.vy *= kept;
        }
        p.x += p.vx * dt;
        p.y += p.vy * dt;

        // Sparks fade over their whole life; a shell stays bright, because a rising streak that
        // dims on the way up reads as one that is going out rather than one about to go off.
        const fade = p.shell ? 0.9 : Math.min(1, (p.life / p.maxLife) * 1.6);

        ctx!.globalAlpha = fade;
        ctx!.fillStyle = p.color;
        ctx!.beginPath();
        ctx!.arc(p.x, p.y, p.size, 0, Math.PI * 2);
        ctx!.fill();
      }

      ctx!.globalAlpha = 1;
      ctx!.globalCompositeOperation = 'source-over';

      // Stops itself once the last spark has gone out rather than running for ever behind a board
      // nobody is looking at any more.
      if (particles.length > 0 || now < started + LAUNCH_MS) {
        frame = requestAnimationFrame(step);
      }
    };

    frame = requestAnimationFrame(step);

    return () => {
      cancelAnimationFrame(frame);
      window.removeEventListener('resize', resize);
    };
  }, []);

  return <canvas ref={ref} className="fireworks" aria-hidden="true" />;
}

/** The six hues, off the document's own custom properties, with literals for where there are none. */
function readPalette(): string[] {
  try {
    const style = getComputedStyle(document.documentElement);
    const read = PALETTE_VARS.map((name) => style.getPropertyValue(name).trim()).filter(Boolean);

    return read.length === PALETTE_VARS.length ? read : FALLBACK;
  } catch {
    return FALLBACK;
  }
}
