import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { usePuzzlePages } from './hooks';
import type { PuzzlePage, PuzzleSummary } from './types';

/** A page of made-up puzzles, numbered so a test can say which page a row came from. */
function page(pageNumber: number, pageSize: number, total: number): PuzzlePage {
  const first = (pageNumber - 1) * pageSize;
  const count = Math.max(0, Math.min(pageSize, total - first));

  const puzzles: PuzzleSummary[] = Array.from({ length: count }, (_unused, i) => ({
    id: `p${first + i}`,
    puzzleTypeId: 'classic-9x9',
    geometryId: 'standard-9x9',
    givenCount: 30,
  }));

  return { puzzles, total, page: pageNumber, pageSize };
}

/** A server holding `total` puzzles, which records what it was asked for. */
function server(total: number) {
  const asked: number[] = [];

  const load = vi.fn((pageNumber: number, pageSize: number) => {
    asked.push(pageNumber);
    return Promise.resolve(page(pageNumber, pageSize, total));
  });

  return { asked, load };
}

afterEach(cleanup);

describe('usePuzzlePages', () => {
  it('reads the first page and says how many there are altogether', async () => {
    const { load } = server(250);
    const { result } = renderHook(() => usePuzzlePages(load, ['c'], 100));

    await waitFor(() => expect(result.current.loading).toBe(false));

    expect(result.current.puzzles).toHaveLength(100);
    expect(result.current.total).toBe(250);
    expect(result.current.hasMore).toBe(true);
  });

  it('adds a page without dropping what was already read', async () => {
    const { load } = server(250);
    const { result } = renderHook(() => usePuzzlePages(load, ['c'], 100));

    await waitFor(() => expect(result.current.puzzles).toHaveLength(100));
    act(() => result.current.loadMore());
    await waitFor(() => expect(result.current.puzzles).toHaveLength(200));

    // in order, and each puzzle once: a page appended rather than a listing re-read
    expect(result.current.puzzles[0]!.id).toBe('p0');
    expect(result.current.puzzles[199]!.id).toBe('p199');
    expect(new Set(result.current.puzzles.map((p) => p.id)).size).toBe(200);

    expect(load).toHaveBeenCalledTimes(2);
  });

  it('stops offering more once everything has been read', async () => {
    const { result } = renderHook(() => usePuzzlePages(server(150).load, ['c'], 100));

    await waitFor(() => expect(result.current.puzzles).toHaveLength(100));
    act(() => result.current.loadMore());
    await waitFor(() => expect(result.current.puzzles).toHaveLength(150));

    expect(result.current.hasMore).toBe(false);
  });

  /**
   * A different filter is a different listing, not more of this one. Keeping the pages would leave
   * the first hundred of the old listing above the first hundred of the new one.
   */
  it('starts again from the first page when the filter changes', async () => {
    const { asked, load } = server(250);
    const { result, rerender } = renderHook(({ deps }) => usePuzzlePages(load, deps, 100), {
      initialProps: { deps: ['easy'] },
    });

    await waitFor(() => expect(result.current.puzzles).toHaveLength(100));
    act(() => result.current.loadMore());
    await waitFor(() => expect(result.current.puzzles).toHaveLength(200));

    rerender({ deps: ['hard'] });
    await waitFor(() => expect(result.current.puzzles).toHaveLength(100));

    expect(asked).toEqual([1, 2, 1]);
  });

  /** Deps compared by value, or a caller rebuilding the same filter would re-read on every render. */
  it('does not re-read when the same filter arrives as a new array', async () => {
    const { load } = server(250);
    const { result, rerender } = renderHook(({ deps }) => usePuzzlePages(load, deps, 100), {
      initialProps: { deps: ['easy'] },
    });

    await waitFor(() => expect(result.current.puzzles).toHaveLength(100));
    rerender({ deps: ['easy'] });

    expect(load).toHaveBeenCalledTimes(1);
  });

  it('shows nothing and asks for nothing when there is no listing to read', async () => {
    const { result } = renderHook(() => usePuzzlePages(null, [null], 100));

    await waitFor(() => expect(result.current.loading).toBe(false));

    expect(result.current.puzzles).toHaveLength(0);
    expect(result.current.hasMore).toBe(false);
  });

  it('reports a failed read rather than an empty listing', async () => {
    const load = vi.fn(() => Promise.reject(new Error('no')));
    const { result } = renderHook(() => usePuzzlePages(load, ['c'], 100));

    await waitFor(() => expect(result.current.error).toContain('no'));
    expect(result.current.loading).toBe(false);
  });
});
