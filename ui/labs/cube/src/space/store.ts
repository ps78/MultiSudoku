/**
 * What the two 3D views share and React does not hold: which way the cube is turned, and which cell
 * is under the pointer.
 *
 * Both change at the pointer's rate — sixty to a hundred and twenty times a second while it moves —
 * and keeping them in React's state would re-render the page that often. So they live here, in a
 * plain object both views read on every frame, with a version number that tells a view something
 * changed and it should draw again.
 *
 * The slow turn while nobody is touching it is the cheapest depth cue there is — a still lattice of
 * dots reads as flat — and it stops the moment a pointer is over either view, so it is never in the
 * way of aiming.
 */

/** Radians a millisecond: a turn a minute, near enough. */
const SPIN_RATE = 0.00011;
/** How long after the last touch the turning starts again. */
const SPIN_AFTER_MS = 3500;

export class ViewStore {
  yaw = 0.68;
  pitch = 0.42;
  hover = -1;
  /**
   * A touch screen has no hover, so there the selected cell stands in for the one under the
   * pointer: its lines and its reach are what a finger has to go on.
   */
  readonly coarse = typeof window !== 'undefined' && !!window.matchMedia?.('(pointer: coarse)').matches;
  /** Bumped whenever the orientation or the hover changes. */
  version = 0;
  spin = true;
  private inside = 0;
  private dragging = false;
  private lastTouch = -Infinity;
  private lastTick = 0;
  private readonly still =
    typeof window !== 'undefined' && !!window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

  turn(dYaw: number, dPitch: number): void {
    this.yaw += dYaw;
    this.pitch = Math.max(-1.45, Math.min(1.45, this.pitch + dPitch));
    this.touch();
    this.version++;
  }

  setHover(cell: number): void {
    if (cell === this.hover) return;
    this.hover = cell;
    this.version++;
  }

  enter(): void {
    this.inside++;
  }

  leave(): void {
    this.inside = Math.max(0, this.inside - 1);
    this.touch();
  }

  drag(on: boolean): void {
    this.dragging = on;
    this.touch();
  }

  touch(): void {
    this.lastTick = 0;
    this.lastTouch = typeof performance === 'undefined' ? 0 : performance.now();
  }

  /** Whether the cube is turning by itself right now, and so has to be drawn every frame. */
  turning(now: number): boolean {
    return this.spin && !this.still && !this.dragging && this.inside === 0 && now - this.lastTouch > SPIN_AFTER_MS;
  }

  /** Advances the slow turn. Both views call it every frame; only the first call of a frame counts. */
  tick(now: number): void {
    if (now <= this.lastTick) return;
    const dt = this.lastTick ? Math.min(64, now - this.lastTick) : 0;
    this.lastTick = now;
    if (dt > 0 && this.turning(now)) {
      this.yaw += dt * SPIN_RATE;
      this.version++;
    }
  }
}
