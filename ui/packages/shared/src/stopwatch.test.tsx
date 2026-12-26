import { act, cleanup, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { formatDuration, useStopwatch } from './stopwatch';

/** Puts the window in or out of the front, the way switching tab or app does. */
function attend(here: boolean) {
  vi.spyOn(document, 'visibilityState', 'get').mockReturnValue(here ? 'visible' : 'hidden');
  vi.spyOn(document, 'hasFocus').mockReturnValue(here);
  act(() => {
    document.dispatchEvent(new Event('visibilitychange'));
    window.dispatchEvent(new Event(here ? 'focus' : 'blur'));
  });
}

describe('the puzzle clock', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.spyOn(document, 'hasFocus').mockReturnValue(true);
  });

  afterEach(() => {
    cleanup();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('counts while the puzzle is open', () => {
    const { result } = renderHook(() => useStopwatch(true));

    act(() => void vi.advanceTimersByTime(3_000));

    expect(result.current.running).toBe(true);
    expect(result.current.elapsedMs).toBeGreaterThanOrEqual(3_000);
  });

  it('does not count before a puzzle is open', () => {
    const { result } = renderHook(() => useStopwatch(false));

    act(() => void vi.advanceTimersByTime(5_000));

    expect(result.current.running).toBe(false);
    expect(result.current.elapsedMs).toBe(0);
  });

  it('stops when the window is left and picks up where it stopped', () => {
    const { result } = renderHook(() => useStopwatch(true));

    act(() => void vi.advanceTimersByTime(4_000));
    attend(false);
    const atDeparture = result.current.elapsedMs;

    // the time spent in another window is not time spent on the puzzle
    act(() => void vi.advanceTimersByTime(60_000));

    expect(result.current.running).toBe(false);
    expect(result.current.elapsedMs).toBe(atDeparture);

    attend(true);
    act(() => void vi.advanceTimersByTime(2_000));

    expect(result.current.running).toBe(true);
    expect(result.current.elapsedMs).toBeGreaterThanOrEqual(atDeparture + 2_000);
    expect(result.current.elapsedMs).toBeLessThan(atDeparture + 3_000);
  });

  it('resumes from a reading a saved game brought back', () => {
    const { result } = renderHook(() => useStopwatch(true));

    act(() => void vi.advanceTimersByTime(1_000));
    act(() => result.current.reset(90_000));

    expect(result.current.elapsedMs).toBe(90_000);

    // the second the clock had already counted must not be charged again
    act(() => void vi.advanceTimersByTime(2_000));

    expect(result.current.elapsedMs).toBeGreaterThanOrEqual(92_000);
    expect(result.current.elapsedMs).toBeLessThan(93_000);
  });
});

describe('a duration on screen', () => {
  it('reads as a clock, and stops changing width every ten seconds', () => {
    expect(formatDuration(0)).toBe('0:00');
    expect(formatDuration(7_400)).toBe('0:07');
    expect(formatDuration(65_000)).toBe('1:05');
    expect(formatDuration(600_000)).toBe('10:00');
  });

  it('grows an hours field only once there is one', () => {
    expect(formatDuration(3_599_000)).toBe('59:59');
    expect(formatDuration(3_600_000)).toBe('1:00:00');
    expect(formatDuration(3_723_000)).toBe('1:02:03');
  });

  it('never shows a negative reading', () => {
    expect(formatDuration(-5_000)).toBe('0:00');
  });
});
