import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  ApiError,
  api,
  boardFromCells,
  marksAt,
  valueAt,
  withValue,
  type Board,
  type CoopCell,
  type CoopEvent,
  type CoopGame,
  type CoopHelpRequest,
  type CoopPlayer,
  type CoopStatus,
  type Layout,
  type PlayerResult,
} from '@multisudoku/shared';

/**
 * Playing a multi-grid puzzle with a friend: half the grids each, on one board the server keeps.
 *
 * **The server's board is the board.** What is drawn is what the server has said, in the order it
 * said it, with this player's own moves that have not been answered yet laid over the top — so a
 * key answers as fast as it does on a board of your own, and the other player's moves arrive as they
 * are made. Every event carries a version that counts every change the game has been through, which
 * is what puts the stream and the replies to this player's own requests into one order whichever
 * reaches the browser first: an event is applied only when it is the next one, one that has already
 * been seen is dropped, and one that has arrived early waits for the gap before it to fill.
 *
 * **A move is cells, not an intent.** The board's own rules — what a placement rubs out of the marks
 * around it, which is a player's setting — run here on the board as it is drawn, and what goes to the
 * server is the cells that came out different, as each should now stand. The server decides only
 * whether this player may touch them.
 *
 * **Undo is the server's**, because only the server knows whether the other player has written over
 * a cell since: it puts back the cells of this player's last move that still hold what that move
 * left, and nothing else. So it waits for the answer rather than guessing it.
 *
 * **Watching is being here.** The stream is open only while the page is in view, and the shared
 * clock runs while either of the two has it open — the same rule a board of your own keeps, which
 * stops counting when you look away.
 */

// ---- the pieces, which know nothing about React -------------------------------------------------

/** Every cell a player may write in: any cell one of whose grids is theirs. */
export function editableCells(layout: Layout, grids: readonly number[]): Set<number> {
  const mine = new Set(grids);

  return new Set(
    layout.cells.filter((cell) => cell.gridIds.some((grid) => mine.has(grid))).map((cell) => cell.id),
  );
}

/**
 * The cells that are a player's alone: every grid they are in is that player's. What the shared
 * board's Clear empties — the blocks the two halves overlap in are the other player's as much as
 * this one's, and clearing those would be clearing somebody else's work.
 */
export function ownCells(layout: Layout, grids: readonly number[]): Set<number> {
  const mine = new Set(grids);

  return new Set(
    layout.cells.filter((cell) => cell.gridIds.every((grid) => mine.has(grid))).map((cell) => cell.id),
  );
}

/**
 * Where a game together stands for one of the two in it: asked and not answered yet, left (and
 * free to come back while the other is still in it), or playing.
 */
export type TogetherState = 'invited' | 'left' | 'playing';

export function togetherState(game: CoopGame, playerId: string): TogetherState {
  if (game.status.left.includes(playerId)) return 'left';
  if (game.guest.id === playerId && !game.status.accepted) return 'invited';
  return 'playing';
}

/** The other one of the two. */
export function partnerOf(game: CoopGame, playerId: string): CoopPlayer {
  return game.host.id === playerId ? game.guest : game.host;
}

/** The board a game describes: its values, and its marks one entry per cell. */
export function boardOf(game: Pick<CoopGame, 'values' | 'marks'>): Board {
  return boardFromCells(game.values, game.marks);
}

/** One cell of a board as the server spells it. */
function cellOf(board: Board, id: number): CoopCell {
  return { id, value: valueAt(board.values, id) ?? '0', marks: marksAt(board, id).join('') };
}

/**
 * The cells that differ between two boards, as they stand on the second — only those in `within`,
 * when it is given. What a move sends.
 */
export function cellsBetween(before: Board, after: Board, within?: ReadonlySet<number>): CoopCell[] {
  const cells: CoopCell[] = [];

  for (let id = 0; id < after.values.length; id++) {
    if (within && !within.has(id)) continue;

    const was = cellOf(before, id);
    const now = cellOf(after, id);

    if (was.value !== now.value || was.marks !== now.marks) cells.push(now);
  }

  return cells;
}

/** A board with some cells set to what the server says they hold. */
export function withCells(board: Board, cells: readonly CoopCell[]): Board {
  if (cells.length === 0) return board;

  let values = board.values;
  const marks = new Map(board.marks);

  for (const cell of cells) {
    values = withValue(values, cell.id, cell.value === '0' ? null : cell.value);

    if (cell.marks.length > 0 && cell.value === '0') marks.set(cell.id, [...cell.marks]);
    else marks.delete(cell.id);
  }

  return { values, marks };
}

/** A board with the given cells emptied of values and marks alike. */
export function clearCells(board: Board, ids: Iterable<number>): Board {
  return withCells(board, [...ids].map((id) => ({ id, value: '0', marks: '' })));
}

/** What the server has said about a game, in the order it said it. */
export interface CoopState {
  /** Who is in it, which grids are whose, and the clues. The board in it is not kept up to date. */
  game: CoopGame;
  /** The board as of {@link status}. */
  board: Board;
  status: CoopStatus;
  /** When {@link status} arrived, by `Date.now()`, which is what the clock counts on from. */
  at: number;
  /** Events that arrived ahead of the one before them, by version, waiting for it. */
  early: ReadonlyMap<number, CoopEvent>;
  /** Who ended the game unsolved, once somebody has. */
  endedBy?: string;
}

/** The state a game starts from: the whole game, as it was fetched or as a stream began with it. */
export function stateOf(game: CoopGame, now = Date.now()): CoopState {
  return { game, board: boardOf(game), status: game.status, at: now, early: new Map() };
}

/**
 * Takes in one event, and whatever was waiting on it.
 *
 * A snapshot replaces everything — it is the stream starting over. An end is final. Anything else
 * is applied only when its version is the next one: an older one has been seen already, and a newer
 * one is kept until the ones before it arrive.
 */
export function receive(state: CoopState, event: CoopEvent, now = Date.now()): CoopState {
  if (event.kind === 'ended') return { ...state, endedBy: event.by ?? '' };

  if (event.kind === 'snapshot' && event.game) {
    const fresh = stateOf(event.game, now);
    const early = new Map([...state.early].filter(([version]) => version > fresh.status.version));

    return drain({ ...fresh, early, endedBy: state.endedBy }, now);
  }

  const version = event.status?.version;
  if (version === undefined || version <= state.status.version) return state;

  const early = new Map(state.early);
  early.set(version, event);

  return drain({ ...state, early }, now);
}

/** Applies every waiting event that is next in line. */
function drain(state: CoopState, now: number): CoopState {
  let current = state;

  for (;;) {
    const next = current.early.get(current.status.version + 1);
    if (!next?.status) return current;

    const early = new Map(current.early);
    early.delete(next.status.version);

    current = {
      ...current,
      board: withCells(current.board, next.cells ?? []),
      status: next.status,
      at: now,
      early,
    };
  }
}

// ---- the hook ----------------------------------------------------------------------------------

/** A move of this player's on its way to the server. */
interface Pending {
  cells: CoopCell[];
  /** The version the server gave it, once it has answered. Until the board reaches that, it is drawn from here. */
  version?: number;
}

/** A shared game as the board needs it. */
export interface CoopSession {
  game: CoopGame;
  me: CoopPlayer;
  partner: CoopPlayer;
  isHost: boolean;
  /** What to draw: the server's board with this player's unanswered moves over it. */
  board: Board;
  status: CoopStatus;
  /** The shared clock, counted on from the last status while it is running. */
  elapsedMs: number;
  /** The cells this player may write in. */
  editable: ReadonlySet<number>;
  /** The cells only the other player may write in, clues aside — the ones drawn set back. */
  foreign: ReadonlySet<number>;
  /** The cells that are this player's alone: what Clear empties. */
  own: ReadonlySet<number>;
  /** Whether the other player has the board in front of them right now. */
  partnerHere: boolean;
  /** Whether the other player has left the game. It goes on; they can come back. */
  partnerLeft: boolean;
  /**
   * Whether this player has left it — on another device, while this board was still open. Nothing
   * typed here goes anywhere until they rejoin, which opening the game again does.
   */
  iLeft: boolean;
  canUndo: boolean;
  /** `solved` once the two of them have finished it; `ended` once both of them have left it. */
  over: 'solved' | 'ended' | null;
  /** Who left last, ending it, when it ended that way. */
  endedBy?: string;
  /** The two records, once it is solved. */
  results?: PlayerResult[];
  /** Whether the stream is open. */
  connected: boolean;
  /** What went wrong with the last thing sent, if anything did. */
  error: string | null;
  clearError: () => void;
  /** Applies a change to the board as it is drawn, and sends the cells of it this player may touch. */
  edit: (transform: (board: Board) => Board) => void;
  undo: () => void;
  help: (request: CoopHelpRequest) => void;
}

/**
 * A shared game, kept in step with the server for as long as it is open. Null when there is none.
 *
 * `onPartner` is told about the other player's changes as they arrive, for the board to light them
 * up — once each, whichever way they reached this browser.
 */
export function useCoop(
  initial: CoopGame | null,
  playerId: string | null,
  layout: Layout | null,
  onPartner?: (cells: CoopCell[]) => void,
): CoopSession | null {
  const [state, setState] = useState<CoopState | null>(() => (initial ? stateOf(initial) : null));
  const [connected, setConnected] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Own moves still on their way, and a counter to redraw when the list changes: the list is read
  // and written from inside requests, where a piece of state would be a closure out of date.
  const pending = useRef<Pending[]>([]);
  const [pendingTick, setPendingTick] = useState(0);
  const touchPending = useCallback(() => setPendingTick((n) => n + 1), []);

  const gameId = initial?.id ?? null;

  // the latest of everything a callback made once needs to read
  const latest = useRef({ state, playerId, onPartner, editable: new Set<number>() as ReadonlySet<number>, board: null as Board | null });

  // the highest version whose change has been handed to onPartner, so a change that arrives both
  // down the stream and in a reply lights the board once
  const told = useRef(0);

  // the game is over: nothing more to send, and no stream to open again
  const over = useRef(false);

  // one request at a time, in the order they were made, so the server applies them in that order
  const queue = useRef<Promise<void>>(Promise.resolve());

  useEffect(() => {
    setState(initial ? stateOf(initial) : null);
    setError(null);
    pending.current = [];
    told.current = initial?.status.version ?? 0;
    over.current = false;
    queue.current = Promise.resolve();
    touchPending();
    // a new game is a new id; the same game handed in again is not a reason to start over
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [gameId]);

  /** Takes in an event from either source. */
  const take = useCallback((event: CoopEvent) => {
    if (event.kind === 'ended' || event.status?.results) over.current = true;

    const version = event.status?.version ?? 0;
    const { playerId: me, onPartner: tell } = latest.current;

    if (event.kind === 'change' && event.by !== me && version > told.current && event.cells?.length) {
      told.current = version;
      tell?.(event.cells);
    }

    setState((current) => (current ? receive(current, event) : current));
  }, []);

  /** Runs one request after the ones before it, saying what went wrong if it does. */
  const enqueue = useCallback((work: () => Promise<void>) => {
    queue.current = queue.current.then(work).catch((err: unknown) => {
      setError(err instanceof ApiError ? err.message : String(err));
    });
  }, []);

  // ---- the stream ----

  useEffect(() => {
    if (!gameId || !playerId) return;

    let stopped = false;
    let controller: AbortController | null = null;
    let timer: number | undefined;
    let attempt = 0;

    const inView = () => typeof document === 'undefined' || document.visibilityState !== 'hidden';

    const connect = async () => {
      if (stopped || over.current || !inView() || controller) return;

      const mine = new AbortController();
      controller = mine;

      try {
        await api.followCoop(
          playerId,
          gameId,
          (event) => {
            attempt = 0;
            setConnected(true);
            take(event);
          },
          mine.signal,
        );
      } catch (err) {
        if (mine.signal.aborted) return;

        // Not there any more: solved, or left by both of them while this board was away. There
        // is nothing to reconnect to, and the board says so rather than retrying for ever.
        if (err instanceof ApiError && err.status === 404) {
          over.current = true;
          setState((current) => (current && !current.status.results ? { ...current, endedBy: current.endedBy ?? '' } : current));
          return;
        }
      } finally {
        if (controller === mine) controller = null;
        setConnected(false);
      }

      if (stopped || over.current || !inView()) return;

      // Dropped, or cut off for falling behind: again, a little later each time, and from the whole
      // game — the first thing a stream sends is the board as it stands.
      timer = window.setTimeout(() => void connect(), Math.min(10_000, 500 * 2 ** attempt++));
    };

    const onVisibility = () => {
      if (inView()) {
        window.clearTimeout(timer);
        attempt = 0;
        void connect();
      } else {
        // Out of view is away from the board: the clock stops counting this player.
        controller?.abort();
        controller = null;
        window.clearTimeout(timer);
      }
    };

    document.addEventListener('visibilitychange', onVisibility);
    void connect();

    return () => {
      stopped = true;
      controller?.abort();
      window.clearTimeout(timer);
      document.removeEventListener('visibilitychange', onVisibility);
    };
  }, [gameId, playerId, take]);

  // ---- what is drawn ----

  const me = state && playerId
    ? state.game.host.id === playerId ? state.game.host : state.game.guest
    : null;
  const partner = state && me ? (me === state.game.host ? state.game.guest : state.game.host) : null;

  const editable = useMemo(
    () => (layout && me ? editableCells(layout, me.grids) : new Set<number>()),
    [layout, me],
  );
  const own = useMemo(() => (layout && me ? ownCells(layout, me.grids) : new Set<number>()), [layout, me]);
  const foreign = useMemo(() => {
    const cells = new Set<number>();
    if (!layout || !state) return cells;

    for (const cell of layout.cells) {
      if (!editable.has(cell.id) && valueAt(state.game.clues, cell.id) === null) cells.add(cell.id);
    }
    return cells;
  }, [editable, layout, state?.game]);

  // A move the server has answered stays drawn from here until the board it was answered with has
  // arrived; after that the board has it, and the move goes. Asked again when an answer comes in as
  // well as when the board moves on, because a move that changed nothing is answered with the
  // version the board already has.
  const version = state?.status.version ?? 0;
  useEffect(() => {
    const before = pending.current.length;
    pending.current = pending.current.filter((move) => move.version === undefined || move.version > version);
    if (pending.current.length !== before) touchPending();
  }, [pendingTick, touchPending, version]);

  const board = useMemo(
    () => (state ? pending.current.reduce((drawn, move) => withCells(drawn, move.cells), state.board) : null),
    // the counter is what says the list of pending moves changed
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [state, pending.current],
  );

  latest.current = { state, playerId, onPartner, editable, board };

  // ---- the clock ----

  const running = Boolean(state?.status.running) && !state?.status.results && state?.endedBy === undefined;
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    if (!running) return;

    const timer = window.setInterval(() => setNow(Date.now()), 500);
    return () => window.clearInterval(timer);
  }, [running]);

  // ---- what can be done ----

  const edit = useCallback(
    (transform: (board: Board) => Board) => {
      const { board: drawn, editable: mine, playerId: player } = latest.current;
      if (!drawn || !player || !gameId || over.current) return;

      const cells = cellsBetween(drawn, transform(drawn), mine);
      if (cells.length === 0) return;

      const move: Pending = { cells };
      pending.current = [...pending.current, move];
      touchPending();

      enqueue(async () => {
        try {
          const answer = await api.coopMove(player, gameId, cells);
          move.version = answer.status?.version;
          take(answer);
        } finally {
          // Answered: kept until the board catches up with it. Refused: gone, and the board shows
          // what the server has instead.
          if (move.version === undefined) pending.current = pending.current.filter((p) => p !== move);
          touchPending();
        }
      });
    },
    [enqueue, gameId, take, touchPending],
  );

  const undo = useCallback(() => {
    const player = latest.current.playerId;
    if (!player || !gameId || over.current) return;

    enqueue(async () => take(await api.coopUndo(player, gameId)));
  }, [enqueue, gameId, take]);

  const help = useCallback(
    (request: CoopHelpRequest) => {
      const player = latest.current.playerId;
      if (!player || !gameId || over.current) return;

      enqueue(async () => take(await api.coopHelp(player, gameId, request)));
    },
    [enqueue, gameId, take],
  );

  const clearError = useCallback(() => setError(null), []);

  // the render between being handed another game and the reset above is still the last one's
  if (!state || state.game.id !== gameId || !me || !partner || !board) return null;

  const isHost = me === state.game.host;
  const stack = isHost ? state.status.hostUndo : state.status.guestUndo;
  const results = state.status.results;

  return {
    game: state.game,
    me,
    partner,
    isHost,
    board,
    status: state.status,
    elapsedMs: state.status.elapsedMs + (running ? Math.max(0, now - state.at) : 0),
    editable,
    foreign,
    own,
    partnerHere: state.status.present.includes(partner.id),
    partnerLeft: state.status.left.includes(partner.id),
    iLeft: state.status.left.includes(me.id),
    canUndo:
      !results &&
      state.endedBy === undefined &&
      !state.status.left.includes(me.id) &&
      stack + pending.current.length > 0,
    over: results ? 'solved' : state.endedBy !== undefined ? 'ended' : null,
    endedBy: state.endedBy,
    results,
    connected,
    error,
    clearError,
    edit,
    undo,
    help,
  };
}
