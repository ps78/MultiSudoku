import { useEffect, useMemo, useReducer, useRef, useState } from 'react';
import { formatDuration } from '@multisudoku/shared';

/**
 * The game's clock, kept out of React's state.
 *
 * The shared `useStopwatch` holds its reading in state and ticks twice a second, which re-renders
 * whoever owns it. In the player that is a board of 81 cells; here it was the whole lab — three
 * planes, the navigator and the 3D cube — twice a second, for as long as the clock ran, and every
 * one of those renders queued in front of whatever the player did next. So this one keeps the
 * reading in a ref: `read()` is the time now, and only `ClockText` — a few characters — redraws on
 * the tick.
 *
 * It keeps the shared one's rule about what counts: time only while the game is open (`active`)
 * and the window is the one being looked at, by visibility and by focus, since each misses a case
 * the other catches.
 */
export interface Clock {
  /** Milliseconds counted so far. */
  read: () => number;
  /** Start again from a reading: a resumed game picks up its own clock. */
  reset: (ms?: number) => void;
}

function attending(): boolean {
  if (typeof document === 'undefined') return false;
  return document.visibilityState !== 'hidden' && (!document.hasFocus || document.hasFocus());
}

export function useClock(active: boolean): Clock {
  const [here, setHere] = useState(attending);
  useEffect(() => {
    const update = () => setHere(attending());
    document.addEventListener('visibilitychange', update);
    window.addEventListener('focus', update);
    window.addEventListener('blur', update);
    return () => {
      document.removeEventListener('visibilitychange', update);
      window.removeEventListener('focus', update);
      window.removeEventListener('blur', update);
    };
  }, []);

  // The reading is what was counted before the current stretch, plus the stretch so far.
  const counted = useRef({ before: 0, since: null as number | null });
  const running = active && here;
  useEffect(() => {
    if (!running) return;
    const c = counted.current;
    c.since = Date.now();
    return () => {
      if (c.since !== null) c.before += Date.now() - c.since;
      c.since = null;
    };
  }, [running]);

  return useMemo<Clock>(
    () => ({
      read: () => {
        const c = counted.current;
        return c.before + (c.since === null ? 0 : Date.now() - c.since);
      },
      reset: (ms = 0) => {
        const c = counted.current;
        c.before = ms;
        if (c.since !== null) c.since = Date.now();
      },
    }),
    [],
  );
}

/** The reading as text, redrawn on its own every half second. */
export function ClockText({ clock, className, title }: { clock: Clock; className?: string; title?: string }) {
  const [, tick] = useReducer((n: number) => n + 1, 0);
  useEffect(() => {
    const timer = window.setInterval(tick, 500);
    return () => window.clearInterval(timer);
  }, []);
  return (
    <span className={className} title={title}>
      {formatDuration(clock.read())}
    </span>
  );
}
