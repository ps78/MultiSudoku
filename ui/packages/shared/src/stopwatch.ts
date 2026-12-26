import { useCallback, useEffect, useRef, useState } from 'react';

/**
 * A clock that runs only while the player is actually at the puzzle.
 *
 * "How long did this take me" has to mean time spent solving, not wall-clock time since the puzzle
 * was opened — a board left open in a background tab overnight did not take eleven hours. So the
 * clock stops on both of the ways a puzzle can be left: navigating away from it inside the app,
 * which the caller says with `active`, and leaving the window itself, which this watches for.
 *
 * Both signals are needed. `visibilitychange` alone misses the desktop case where another window
 * is on top and the tab is still "visible"; focus alone misses the phone case, where a
 * backgrounded page does not always report a blur.
 */
export interface Stopwatch {
  /** Milliseconds counted so far. */
  elapsedMs: number;
  /** Whether it is counting right now. */
  running: boolean;
  /** Restart from a given reading — how a resumed puzzle picks up its own clock. */
  reset: (ms?: number) => void;
}

/** Whether this window is the one being looked at. */
function attending(): boolean {
  if (typeof document === 'undefined') return false;

  return document.visibilityState !== 'hidden' && (!document.hasFocus || document.hasFocus());
}

export function useStopwatch(active: boolean): Stopwatch {
  const [elapsedMs, setElapsedMs] = useState(0);
  const [here, setHere] = useState(attending);
  // the reading the clock was at when it last stopped; the interval adds to this rather than
  // counting ticks, so a throttled background timer cannot make the total drift
  const accumulated = useRef(0);
  // bumped by reset, so a segment that a reset interrupted knows not to add itself to the new
  // reading — without it, resuming a saved game charged it again for the seconds since it opened
  const epoch = useRef(0);
  const [restarts, setRestarts] = useState(0);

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

  const running = active && here;

  useEffect(() => {
    if (!running) return;

    const mine = epoch.current;
    const from = Date.now();
    const tick = () => setElapsedMs(accumulated.current + (Date.now() - from));
    const timer = window.setInterval(tick, 500);
    tick();

    return () => {
      window.clearInterval(timer);
      if (epoch.current !== mine) return;

      accumulated.current += Date.now() - from;
      setElapsedMs(accumulated.current);
    };
  }, [running, restarts]);

  const reset = useCallback((ms = 0) => {
    epoch.current += 1;
    accumulated.current = ms;
    setElapsedMs(ms);
    // and start the interval over, so the stretch before the reset is not counted into it
    setRestarts((n) => n + 1);
  }, []);

  return { elapsedMs, running, reset };
}

/**
 * A duration as a clock reads it: `4:07`, and `1:02:07` once there is an hour to show.
 *
 * Minutes are not zero-padded at the front, so the common case is as short as it can be, and
 * seconds always are, so the number stops changing width and the header stops twitching.
 */
export function formatDuration(ms: number): string {
  const total = Math.max(0, Math.floor(ms / 1000));
  const seconds = total % 60;
  const minutes = Math.floor(total / 60) % 60;
  const hours = Math.floor(total / 3600);

  return hours > 0
    ? `${hours}:${String(minutes).padStart(2, '0')}:${String(seconds).padStart(2, '0')}`
    : `${minutes}:${String(seconds).padStart(2, '0')}`;
}
