import { useCallback, useState } from 'react';

/**
 * How a practice board went, best first.
 *
 * `spotted` is found with no help; `helped` is found after a hint; `shown` is given up on. Only
 * the first says the player can find the technique on their own, which is the one thing the
 * offer to tick it as known is about.
 */
export type PracticeOutcome = 'spotted' | 'helped' | 'shown';

/** Every board a player has been through, by technique slug and then board id. */
export type PracticeProgress = Readonly<Record<string, Readonly<Record<string, PracticeOutcome>>>>;

/**
 * How many boards found unaided before the app offers to count a technique as known.
 *
 * Five rather than one: the first can be luck and the second a pattern remembered from the page,
 * and a tick feeds "within reach", which promises a whole puzzle can be finished with it. Fewer
 * than the twenty on offer, so the offer comes while there is still practice left to decline it
 * for.
 */
export const SPOTS_TO_KNOW = 5;

export const PRACTICE_STORAGE_KEY = 'multisudoku:practice';

const RANK: Record<PracticeOutcome, number> = { spotted: 0, helped: 1, shown: 2 };

/**
 * Which of two outcomes to keep for a board somebody has been through twice: the better one. A
 * board found unaided the second time round has been found unaided, and one given up on after that
 * does not undo it.
 */
export function better(a: PracticeOutcome | undefined, b: PracticeOutcome): PracticeOutcome {
  return a !== undefined && RANK[a] <= RANK[b] ? a : b;
}

/** How many of a technique's boards were found without help. */
export function spottedCount(progress: PracticeProgress, slug: string): number {
  return Object.values(progress[slug] ?? {}).filter((outcome) => outcome === 'spotted').length;
}

/** How many of a technique's boards have been through, however they went. */
export function doneCount(progress: PracticeProgress, slug: string): number {
  return Object.keys(progress[slug] ?? {}).length;
}

/**
 * The board to start on: the first not yet done, else the first not yet found unaided, else the
 * first. Ids rather than positions, because the ids survive a re-mine and the order may not.
 */
export function nextBoard(
  ids: readonly string[],
  outcomes: Readonly<Record<string, PracticeOutcome>> | undefined,
  after?: string,
): string | undefined {
  if (ids.length === 0) return undefined;

  // start looking just past the current board, so Next moves on rather than back to the top
  const start = after === undefined ? 0 : (ids.indexOf(after) + 1) % ids.length;
  const order = [...ids.slice(start), ...ids.slice(0, start)];

  return (
    order.find((id) => outcomes?.[id] === undefined) ??
    order.find((id) => outcomes?.[id] !== 'spotted' && id !== after) ??
    order.find((id) => id !== after) ??
    order[0]
  );
}

/** Reads the progress. Unreadable or unavailable storage is the same as none yet. */
export function readPracticeProgress(): PracticeProgress {
  try {
    const stored = localStorage.getItem(PRACTICE_STORAGE_KEY);
    const parsed: unknown = stored ? JSON.parse(stored) : null;
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return {};

    const progress: Record<string, Record<string, PracticeOutcome>> = {};
    for (const [slug, boards] of Object.entries(parsed as Record<string, unknown>)) {
      if (!boards || typeof boards !== 'object' || Array.isArray(boards)) continue;

      const kept: Record<string, PracticeOutcome> = {};
      for (const [id, outcome] of Object.entries(boards as Record<string, unknown>))
        if (outcome === 'spotted' || outcome === 'helped' || outcome === 'shown') kept[id] = outcome;

      progress[slug] = kept;
    }

    return progress;
  } catch {
    return {};
  }
}

function storePracticeProgress(progress: PracticeProgress): void {
  try {
    localStorage.setItem(PRACTICE_STORAGE_KEY, JSON.stringify(progress));
  } catch {
    /* storage unavailable; the progress lasts for this page only */
  }
}

export interface PracticeProgressState {
  progress: PracticeProgress;
  /** Records how one board went, keeping the better outcome if it was done before. */
  record: (slug: string, boardId: string, outcome: PracticeOutcome) => void;
}

/**
 * Owns the progress for the app, above both the practice list that shows it and the board that
 * writes it, for the same reason the known techniques are held there.
 *
 * In the browser rather than on the server, like the known techniques: it is a player's notes on
 * their own learning, not a record anybody else reads.
 */
export function usePracticeProgress(): PracticeProgressState {
  const [progress, setProgress] = useState<PracticeProgress>(readPracticeProgress);

  const record = useCallback((slug: string, boardId: string, outcome: PracticeOutcome) => {
    setProgress((current) => {
      const boards = current[slug] ?? {};
      const kept = better(boards[boardId], outcome);
      if (boards[boardId] === kept) return current;

      const next = { ...current, [slug]: { ...boards, [boardId]: kept } };
      storePracticeProgress(next);
      return next;
    });
  }, []);

  return { progress, record };
}
