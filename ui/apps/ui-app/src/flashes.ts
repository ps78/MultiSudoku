import { useCallback, useEffect, useRef, useState } from 'react';
import { flashLifetime, type BoardFlash } from '@multisudoku/shared';

/** A flash as it is asked for: everything but its key, which is handed out here. */
export type FlashRequest = Omit<BoardFlash, 'key'>;

/** A little past the end of the animation, so a flash is never taken away on its last frame. */
const SLACK_MS = 60;

/**
 * The flashes playing on the board, and the way to set one off.
 *
 * Each is taken away again once it has played, rather than left until the next of its kind replaces
 * it. Values go in faster than a flash fades, and a flash cut short by the one after it looks like
 * a glitch rather than a flash — so several can be on the board at once, each finishing in its own
 * time, and the list is never longer than what is actually showing.
 *
 * The key is a running count, never reused, because a key is what restarts the animation: the
 * same cell flashing again is a new element, not the old one asked to start over.
 */
export function useFlashes() {
  const [flashes, setFlashes] = useState<readonly BoardFlash[]>([]);
  const next = useRef(0);
  const timers = useRef(new Set<number>());

  useEffect(() => {
    const pending = timers.current;
    return () => {
      for (const timer of pending) window.clearTimeout(timer);
      pending.clear();
    };
  }, []);

  /** Starts these flashes together, and takes them off the board together once the last is done. */
  const flash = useCallback((...requests: FlashRequest[]) => {
    if (requests.length === 0) return;

    const added = requests.map((request) => ({ ...request, key: next.current++ }));
    setFlashes((current) => [...current, ...added]);

    const timer = window.setTimeout(() => {
      timers.current.delete(timer);
      setFlashes((current) => current.filter((flash) => !added.includes(flash)));
    }, Math.max(...added.map(flashLifetime)) + SLACK_MS);
    timers.current.add(timer);
  }, []);

  /** Takes every flash off at once — for a board that has just been replaced by another. */
  const clear = useCallback(() => {
    for (const timer of timers.current) window.clearTimeout(timer);
    timers.current.clear();
    setFlashes([]);
  }, []);

  return { flashes, flash, clear };
}
