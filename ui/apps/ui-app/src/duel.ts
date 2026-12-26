import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ApiError, api, countFilled, type Duel, type DuelPlayer, type DuelState } from '@multisudoku/shared';

/**
 * Racing a friend on one puzzle: each on a board of their own, each seeing how full the other's is.
 *
 * **The board is the player's; the race is the server's.** Nothing about how a cell is entered
 * changes — the board is this player's own, with its own undo — but as it changes it is reported,
 * and the server keeps how many cells each player has filled and judges the first board that equals
 * the answer. What comes back, down a stream and with every report, is the duel whole; the newest
 * version wins.
 *
 * **The start is a shared beat.** The server says how long until the start rather than when, and
 * the count is anchored to this device's clock the moment that arrives — so two phones whose clocks
 * disagree by minutes still say "go" within a network hop of each other.
 *
 * **Going is forfeiting.** Leaving the board, or closing the page, once the duel has been accepted
 * gives the other player the point. Before it has been accepted, it is declining or withdrawing.
 */

/** How long a report waits for the next keystroke before going, so a run of taps is one request. */
const REPORT_DELAY_MS = 150;

/** How often the count and the clock are redrawn while there is one to show. */
const TICK_MS = 200;

/** How a stream that dropped tries again: a little later each time, never more than this. */
const MAX_RETRY_MS = 10_000;

// ---- the pieces, which know nothing about React -------------------------------------------------

/** The two sides of a duel as one of them sees it: themselves, and the other. */
export function sidesOf(duel: Duel, playerId: string): { me: DuelPlayer; rival: DuelPlayer } {
  return duel.challenger.id === playerId
    ? { me: duel.challenger, rival: duel.opponent }
    : { me: duel.opponent, rival: duel.challenger };
}

/** Whether a duel is still to be played or being played — not over, in any of the ways it can be. */
export function isLive(duel: Duel): boolean {
  return duel.state !== 'over';
}

/** Whether a duel was raced at all: won on the board, or forfeited once it had begun. */
export function wasRaced(duel: Duel): boolean {
  return duel.outcome === 'solved' || duel.outcome === 'forfeit';
}

/**
 * Each friend's duel record against this player, and this player's duel points — one per duel won,
 * on the board or by the other player leaving. Only raced duels count: a declined or called-off one
 * was never a contest.
 */
export function duelRecord(duels: readonly Duel[], playerId: string) {
  const rivals = new Map<string, { id: string; name: string; wins: number; losses: number }>();
  let points = 0;

  for (const duel of duels) {
    if (!wasRaced(duel)) continue;

    const { rival } = sidesOf(duel, playerId);
    const line = rivals.get(rival.id) ?? { id: rival.id, name: rival.name, wins: 0, losses: 0 };

    if (duel.winnerId === playerId) {
      line.wins++;
      points++;
    } else if (duel.winnerId === rival.id) {
      line.losses++;
    }

    rivals.set(rival.id, line);
  }

  return { points, rivals: [...rivals.values()] };
}

/** What a home-screen line about an open duel says. */
export function describeDuel(duel: Duel, playerId: string): string {
  const { rival } = sidesOf(duel, playerId);

  if (duel.state === 'invited') {
    return duel.opponent.id === playerId
      ? `${rival.name} challenges you to a duel`
      : `Waiting for ${rival.name} to accept your duel`;
  }

  return `Your duel with ${rival.name} is on — back to it`;
}

/** The newer of two copies of one duel. Events and replies may arrive in either order. */
export function newer(current: Duel | null, next: Duel): Duel {
  return current && current.id === next.id && current.version > next.version ? current : next;
}

// ---- the hook -----------------------------------------------------------------------------------

export interface DuelView {
  duel: Duel;
  me: DuelPlayer;
  rival: DuelPlayer;
  /** Where the duel stands here: the server's word, except that the count reaching zero is "playing". */
  state: DuelState;
  /** Whole seconds left on the count, while there is a count. */
  countdown: number | null;
  /** Time since the start, frozen while `running` is false; zero before the start. */
  elapsedMs: number;
  /** Whether this player may write on the board: the race is on, or over and theirs to finish. */
  canPlay: boolean;
  won: boolean;
  lost: boolean;
  /** Something that went wrong talking to the server, to say on the status line. */
  error: string | null;
  /** Declines, withdraws or forfeits, whichever this is. */
  leave: () => Promise<void>;
}

/**
 * Keeps a duel in step with the server while its board is open: follows the stream, reports the
 * board as it changes, counts down to the start, and keeps the race's clock.
 *
 * @param initial The duel as it was when the board opened, or null for a board that is not one.
 * @param values This player's board, which is reported whenever it changes.
 * @param running Whether this player's clock is going: false once their board is finished.
 */
export function useDuel(
  initial: Duel | null,
  playerId: string | null,
  values: string,
  running: boolean,
): DuelView | null {
  const [duel, setDuel] = useState<Duel | null>(initial);
  const [error, setError] = useState<string | null>(null);
  const [now, setNow] = useState(() => Date.now());

  /** This device's time of the start, set from the first copy that knows it. */
  const startAt = useRef<number | null>(null);

  const duelId = initial?.id ?? null;

  useEffect(() => {
    setDuel(initial);
    setError(null);
    startAt.current = null;
    // a new duel, not a new copy of this one
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [duelId]);

  const take = useCallback((next: Duel) => {
    if (startAt.current === null && next.startsInMs !== undefined && next.startsInMs !== null) {
      startAt.current = Date.now() + next.startsInMs;
    }
    setDuel((current) => newer(current, next));
  }, []);

  if (duel && startAt.current === null && duel.startsInMs !== undefined && duel.startsInMs !== null) {
    startAt.current = Date.now() + duel.startsInMs;
  }

  // ---- following ----

  useEffect(() => {
    if (!duelId || !playerId) return;

    let stopped = false;
    let attempt = 0;
    let timer = 0;
    const controller = new AbortController();

    const connect = async () => {
      try {
        await api.followDuel(playerId, duelId, (event) => {
          attempt = 0;
          take(event);
        }, controller.signal);
      } catch (err) {
        if (controller.signal.aborted) return;
        if (err instanceof ApiError && err.status === 404) return;
      }

      if (stopped) return;
      timer = window.setTimeout(() => void connect(), Math.min(MAX_RETRY_MS, 500 * 2 ** attempt++));
    };

    void connect();

    return () => {
      stopped = true;
      window.clearTimeout(timer);
      controller.abort();
    };
  }, [duelId, playerId, take]);

  // ---- the beat ----

  const counting = duel !== null && (duel.state === 'countdown' || duel.state === 'playing') && running;
  const overButRunning = duel !== null && duel.state === 'over' && running && wasRaced(duel);

  useEffect(() => {
    if (!counting && !overButRunning) return;

    const timer = window.setInterval(() => setNow(Date.now()), TICK_MS);
    return () => window.clearInterval(timer);
  }, [counting, overButRunning]);

  /** The clock, frozen where it stood when `running` went false. */
  const frozen = useRef<number | null>(null);
  if (running) frozen.current = null;

  const sinceStart = startAt.current === null ? 0 : Math.max(0, now - startAt.current);
  if (!running && frozen.current === null) frozen.current = sinceStart;
  const elapsedMs = running ? sinceStart : frozen.current ?? sinceStart;

  const state: DuelState =
    duel?.state === 'countdown' && startAt.current !== null && now >= startAt.current ? 'playing' : duel?.state ?? 'invited';

  const countdown =
    state === 'countdown' && startAt.current !== null ? Math.max(1, Math.ceil((startAt.current - now) / 1000)) : null;

  const left = duel?.leftBy === playerId;
  const raced = duel !== null && wasRaced(duel);
  const canPlay = state === 'playing' || (state === 'over' && raced && !left);

  // ---- reporting ----

  /** The board last sent, and whether a report is out: only one ever is, so they land in order. */
  const sent = useRef<string | null>(null);
  const inFlight = useRef(false);
  const latest = useRef(values);
  latest.current = values;

  const report = useCallback(async () => {
    if (!duelId || !playerId || inFlight.current) return;

    while (latest.current !== sent.current) {
      const board = latest.current;
      inFlight.current = true;

      try {
        take(await api.reportDuel(playerId, duelId, board));
        setError(null);
        sent.current = board;
      } catch (err) {
        setError(err instanceof ApiError ? err.message : String(err));
        break;
      } finally {
        inFlight.current = false;
      }
    }
  }, [duelId, playerId, take]);

  useEffect(() => {
    sent.current = initial?.clues ?? null;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [duelId]);

  useEffect(() => {
    if (!canPlay || values === sent.current) return;

    const timer = window.setTimeout(() => void report(), REPORT_DELAY_MS);
    return () => window.clearTimeout(timer);
  }, [canPlay, report, values]);

  // ---- leaving ----

  const leave = useCallback(async () => {
    if (!duelId || !playerId) return;

    try {
      take(await api.leaveDuel(playerId, duelId));
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  }, [duelId, playerId, take]);

  // Closing the page is leaving too: the request is made to outlive the page, which an ordinary
  // one would not.
  const live = duel !== null && isLive(duel);
  useEffect(() => {
    if (!live || !duelId || !playerId) return;

    const away = () => void api.leaveDuel(playerId, duelId, { keepalive: true }).catch(() => undefined);

    window.addEventListener('pagehide', away);
    return () => window.removeEventListener('pagehide', away);
  }, [duelId, live, playerId]);

  return useMemo(() => {
    if (!duel || !playerId) return null;

    const { me, rival } = sidesOf(duel, playerId);

    return {
      duel,
      me,
      rival,
      state,
      countdown,
      elapsedMs,
      canPlay,
      won: raced && duel.winnerId === playerId,
      lost: raced && duel.winnerId === rival.id,
      error,
      leave,
    };
  }, [canPlay, countdown, duel, elapsedMs, error, leave, playerId, raced, state]);
}

/** This player's progress on their own board: the cells the clues left empty that now hold something. */
export function ownFilled(values: string, clues: string): number {
  return countFilled(values) - countFilled(clues);
}
