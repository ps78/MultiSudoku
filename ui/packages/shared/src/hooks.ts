import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { api, ApiError } from './client';
import { buildLayout, firstCell, neighbour, type Layout, type Side } from './layout';
import type { Geometry, PuzzlePage, PuzzleSummary } from './types';

/** State of an asynchronous read. */
export interface AsyncState<T> {
  data: T | null;
  error: string | null;
  loading: boolean;
}

/**
 * Runs an async read and tracks its state, re-running when `deps` change.
 *
 * Results that arrive after a newer request started are dropped, so switching puzzles quickly
 * cannot leave a stale one on screen.
 */
export function useAsync<T>(load: () => Promise<T>, deps: unknown[]): AsyncState<T> & { reload: () => void } {
  const [state, setState] = useState<AsyncState<T>>({ data: null, error: null, loading: true });
  const [nonce, setNonce] = useState(0);
  const generation = useRef(0);

  useEffect(() => {
    const mine = ++generation.current;
    setState((prev) => ({ ...prev, loading: true, error: null }));

    load()
      .then((data) => {
        if (generation.current === mine) setState({ data, error: null, loading: false });
      })
      .catch((err: unknown) => {
        if (generation.current !== mine) return;
        const message = err instanceof ApiError ? err.message : String(err);
        setState({ data: null, error: message, loading: false });
      });
    // the caller owns the dependency list, the same contract as useEffect
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...deps, nonce]);

  const reload = useCallback(() => setNonce((n) => n + 1), []);
  return { ...state, reload };
}

/** How many puzzles a listing reads at a time, and how many one press of Load more adds. */
export const PUZZLE_PAGE_SIZE = 100;

/** A listing read a page at a time, and the two things a reader can do about it. */
export interface PagedPuzzles {
  /** Every page read so far, in order. */
  puzzles: PuzzleSummary[];
  /** How many the filter matches altogether, which is what {@link hasMore} is measured against. */
  total: number;
  /** The first page is on its way and there is nothing to show yet. */
  loading: boolean;
  /** A further page is on its way; what has been read is still on screen. */
  loadingMore: boolean;
  error: string | null;
  /** Whether the server holds more than has been read. */
  hasMore: boolean;
  loadMore: () => void;
}

/**
 * A puzzle listing that grows by a page at a time.
 *
 * A collection can hold three million puzzles, so a listing has always been one page of a hundred
 * with a line underneath saying how many were left out. That line is honest and useless: the
 * hundred-and-first puzzle was unreachable except by narrowing the filter until it came into view.
 * Reading another page is the smallest thing that fixes it, and it keeps the property that made
 * paging necessary — nothing ever asks the server for three million rows.
 *
 * Changing the filter is a different listing, not more of this one, so what was read is dropped and
 * the count starts again from the first page. That is why the deps are compared by value: a caller
 * rebuilding the same filter object on every render must not be a new listing each time.
 */
export function usePuzzlePages(
  load: ((page: number, pageSize: number) => Promise<PuzzlePage | null>) | null,
  deps: unknown[],
  pageSize: number = PUZZLE_PAGE_SIZE,
): PagedPuzzles {
  const key = JSON.stringify(deps);

  const [pages, setPages] = useState<PuzzleSummary[][]>([]);
  const [total, setTotal] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  /** Which listing, and how many of its pages have been asked for. */
  const [cursor, setCursor] = useState({ key, wanted: 1 });
  const generation = useRef(0);

  // Adjusted during the render rather than in an effect: an effect would leave one pass in which
  // the old listing's pages are on screen under the new filter, and would fire a request for the
  // old page count that the next pass immediately replaces.
  if (cursor.key !== key) {
    setCursor({ key, wanted: 1 });
    setPages([]);
    setTotal(0);
  }

  useEffect(() => {
    if (!load) {
      setPages([]);
      setTotal(0);
      setLoading(false);
      return;
    }

    const mine = ++generation.current;
    setLoading(true);
    setError(null);

    load(cursor.wanted, pageSize)
      .then((page) => {
        if (generation.current !== mine) return;

        setLoading(false);
        setTotal(page?.total ?? 0);
        setPages((previous) => {
          // Everything past the page just read is dropped, so a reply that arrives out of order
          // cannot leave a hole or a duplicate in the middle of the listing.
          const next = previous.slice(0, cursor.wanted - 1);
          next[cursor.wanted - 1] = page?.puzzles ?? [];
          return next;
        });
      })
      .catch((err: unknown) => {
        if (generation.current !== mine) return;
        setError(err instanceof ApiError ? err.message : String(err));
        setLoading(false);
      });
    // the caller owns the dependency list, the same contract as useAsync
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [cursor.key, cursor.wanted, pageSize, load !== null]);

  const puzzles = useMemo(() => pages.flat(), [pages]);
  const loadMore = useCallback(() => setCursor((c) => ({ ...c, wanted: c.wanted + 1 })), []);

  return {
    puzzles,
    total,
    loading: loading && puzzles.length === 0,
    loadingMore: loading && puzzles.length > 0,
    error,
    hasMore: puzzles.length < total,
    loadMore,
  };
}

/**
 * Loads a geometry and prepares it for drawing.
 *
 * @param reloadToken Change it to re-read the same geometry. A geometry used to be a fixed thing
 *   that only had to be fetched when the id changed; a shape can now be edited under the id it
 *   already has, and the board drawing it is the one thing that would go on showing the old figure.
 */
export function useLayout(geometryId: string | null, reloadToken: unknown = null): AsyncState<Layout> {
  const geometry = useAsync<Geometry | null>(
    () => (geometryId ? api.getGeometry(geometryId) : Promise.resolve(null)),
    [geometryId, reloadToken],
  );

  const layout = useMemo(
    () => (geometry.data ? buildLayout(geometry.data) : null),
    [geometry.data],
  );

  return { data: layout, error: geometry.error, loading: geometry.loading };
}

const ARROW_SIDES: Record<string, Side> = {
  ArrowUp: 'top',
  ArrowDown: 'bottom',
  ArrowLeft: 'left',
  ArrowRight: 'right',
};

/** Erase keys, minus anything the puzzle's own alphabet claims. */
const ERASE_KEYS = ['Backspace', 'Delete', '0', '.'];

/**
 * The symbol a Shift+digit chord means, or null.
 *
 * `event.key` is the *shifted* character — Shift+5 reports `%` on a US layout and something else
 * again elsewhere — so the physical key has to come from `event.code`, which is layout-independent
 * for the digit row.
 *
 * The number pad needs more than that, because Shift does something else there. With Num Lock on,
 * Shift turns a pad key back into the navigation key printed under its digit — Shift+8 arrives as
 * ArrowUp, Shift+5 as Clear — and Windows goes further and lets go of Shift for the length of the
 * keystroke, so the event does not even say Shift was down. What survives is `code`, still
 * `Numpad8`, and the fact that a pad key typed something other than its digit while Num Lock is
 * on, which nothing but Shift makes it do. With Num Lock off the pad is a set of arrows on purpose,
 * and is left as one.
 *
 * Only digits are handled. On a 16x16 puzzle the symbols above 9 are capital letters, which need
 * Shift to type at all, so Shift+letter cannot mean anything but "the letter". Marks mode is the
 * way to write letter marks.
 */
function shiftedDigit(event: KeyboardEvent): string | null {
  const digit = /^(?:Digit|Numpad)([0-9])$/.exec(event.code)?.[1];
  if (digit === undefined) return null;
  if (event.shiftKey) return digit;

  const invertedByShift =
    event.code.startsWith('Numpad') && event.key !== digit && event.getModifierState('NumLock');
  return invertedByShift ? digit : null;
}

/**
 * Whether the event came from somewhere the user is typing, in which case the keyboard belongs to
 * that control. Without this, the arrow keys would move the grid selection while the user is
 * changing the geometry dropdown.
 */
function isTypingTarget(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false;
  if (target.isContentEditable) return true;
  return ['INPUT', 'SELECT', 'TEXTAREA', 'OPTION'].includes(target.tagName);
}

export interface GridKeyboardOptions {
  layout: Layout | null;
  selectedId: number | null;
  /** Move the selection to this cell. */
  onSelect: (cellId: number) => void;
  /** Write a symbol into the selected cell. */
  onPlace?: (symbol: string) => void;
  /** Clear the selected cell. */
  onErase?: () => void;
  /** Add or remove one mark on the selected cell (Shift+digit). */
  onToggleMark?: (symbol: string) => void;
  /** Flip sticky marks mode (M). */
  onToggleMarksMode?: () => void;
  /** Fill marks from the engine's candidates (Space, or Shift+Space for the whole grid). */
  onFillMarks?: (scope: 'cell' | 'all') => void;
  /**
   * Mark or unmark the selected cell itself (Space), as opposed to a mark for one symbol.
   * The builder uses it to say where the next clues should go.
   *
   * Only consulted when there is no `onFillMarks`: the two want the same key, and an app has one
   * meaning for it or the other, never both.
   */
  onToggleCellMark?: () => void;
  /** Set false to detach the listener, e.g. while no puzzle is open. */
  enabled?: boolean;
}

/**
 * Keyboard control of the grid, shared by both UIs so they behave identically.
 *
 * Arrow keys move the selection in that direction, skipping the gaps in a non-rectangular figure.
 * Pressing one with nothing selected starts at the top-left. A symbol key writes that symbol;
 * Backspace, Delete and 0 clear the cell. Shift+digit toggles a mark, M flips sticky marks mode,
 * and Space fills a cell's marks from the engine's candidates — Shift+Space the whole grid.
 * Where an app has no use for that, as the builder does not, Space marks the selected cell instead.
 *
 * The listener sits on the window rather than on a focusable container, so it works no matter what
 * the user last clicked, and bows out when the event came from a form control.
 */
export function useGridKeyboard({
  layout,
  selectedId,
  onSelect,
  onPlace,
  onErase,
  onToggleMark,
  onToggleMarksMode,
  onFillMarks,
  onToggleCellMark,
  enabled = true,
}: GridKeyboardOptions): void {
  useEffect(() => {
    if (!enabled || !layout) return;

    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented) return;
      // leave shortcuts to the browser and the OS
      if (event.ctrlKey || event.metaKey || event.altKey) return;
      if (isTypingTarget(event.target)) return;

      // Asked before the arrows: Shift+8 on the number pad arrives as ArrowUp, and is still a mark.
      // One the puzzle has no symbol for does nothing, rather than falling through to the arrow it
      // happens to look like.
      const marked = shiftedDigit(event);
      if (marked !== null) {
        if (selectedId !== null && layout.geometry.symbols.includes(marked)) {
          onToggleMark?.(marked);
          event.preventDefault();
        }
        return;
      }

      const side = ARROW_SIDES[event.key];
      if (side) {
        const next =
          selectedId === null ? firstCell(layout) : neighbour(layout, selectedId, side);
        if (next) onSelect(next.id);
        // arrows would otherwise scroll the side panels out from under the user
        event.preventDefault();
        return;
      }

      // Space would otherwise both activate a focused button and run the fill. Let the button win;
      // the ordinary flow has focus on the board, not on a control.
      const onButton = document.activeElement?.tagName === 'BUTTON';

      if (event.key === ' ' && !onButton) {
        if (onFillMarks) {
          onFillMarks(event.shiftKey ? 'all' : 'cell');
          event.preventDefault();
        } else if (onToggleCellMark && selectedId !== null) {
          onToggleCellMark();
          event.preventDefault();
        }
        return;
      }

      if (event.key.toLowerCase() === 'm' && !layout.geometry.symbols.includes(event.key)) {
        if (onToggleMarksMode) {
          onToggleMarksMode();
          event.preventDefault();
        }
        return;
      }

      if (selectedId === null) return;

      // the alphabet wins over the erase keys: a puzzle whose symbols include '0' must still be
      // able to enter it
      if (layout.geometry.symbols.includes(event.key)) {
        onPlace?.(event.key);
        event.preventDefault();
        return;
      }

      if (ERASE_KEYS.includes(event.key)) {
        onErase?.();
        event.preventDefault();
      }
    };

    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [
    enabled,
    layout,
    selectedId,
    onSelect,
    onPlace,
    onErase,
    onToggleMark,
    onToggleMarksMode,
    onFillMarks,
    onToggleCellMark,
  ]);
}
