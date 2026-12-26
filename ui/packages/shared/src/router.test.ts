import { act, cleanup, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { navigate, useHashRoute, useRouteSegments } from './router';

beforeEach(() => {
  window.location.hash = '';
});

afterEach(cleanup);

/** Lets the queued hashchange event run. */
const flush = () => new Promise((resolve) => setTimeout(resolve, 0));

describe('useHashRoute', () => {
  it('is empty on the front page', () => {
    const { result } = renderHook(() => useHashRoute());

    expect(result.current).toBe('');
  });

  it('reads the hash without the marker', () => {
    window.location.hash = '#learn/x-wing';

    const { result } = renderHook(() => useHashRoute());

    expect(result.current).toBe('learn/x-wing');
  });

  it('trims the slashes a hand-written link tends to pick up', () => {
    window.location.hash = '#/learn/x-wing/';

    const { result } = renderHook(() => useHashRoute());

    expect(result.current).toBe('learn/x-wing');
  });

  it('follows a navigation', async () => {
    const { result } = renderHook(() => useHashRoute());

    // hashchange is dispatched asynchronously, in jsdom as in a browser, so the assertion has to
    // wait for the event rather than for the assignment
    await act(async () => {
      navigate('learn/xy-wing');
      await flush();
    });

    expect(result.current).toBe('learn/xy-wing');
  });

  it('follows the back button', () => {
    // navigate assigns the hash, which is what fires hashchange - so a route change made by the
    // browser reaches every listener the same way one made by a button does
    const { result } = renderHook(() => useHashRoute());

    act(() => {
      window.location.hash = '#learn';
      window.dispatchEvent(new HashChangeEvent('hashchange'));
    });

    expect(result.current).toBe('learn');
  });

  it('stops listening once unmounted', async () => {
    const { result, unmount } = renderHook(() => useHashRoute());
    unmount();

    await act(async () => {
      navigate('learn');
      await flush();
    });

    expect(result.current).toBe('');
  });
});

describe('useRouteSegments', () => {
  it('splits on slashes and drops the empties', () => {
    window.location.hash = '#/learn/x-wing';

    const { result } = renderHook(() => useRouteSegments());

    expect(result.current).toEqual(['learn', 'x-wing']);
  });

  it('is empty on the front page, so a route check is just an index lookup', () => {
    const { result } = renderHook(() => useRouteSegments());

    expect(result.current).toEqual([]);
  });

  it('decodes each segment', () => {
    window.location.hash = '#/learn/unique%20rectangle';

    const { result } = renderHook(() => useRouteSegments());

    expect(result.current).toEqual(['learn', 'unique rectangle']);
  });
});

describe('navigate', () => {
  it('accepts a route with or without the marker', () => {
    navigate('learn');
    expect(window.location.hash).toBe('#learn');

    navigate('#learn/x-wing');
    expect(window.location.hash).toBe('#learn/x-wing');
  });
});
