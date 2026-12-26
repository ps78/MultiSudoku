import { useCallback, useState } from 'react';
import { ApiError, api, useAsync, type Puzzle } from '@multisudoku/shared';
import {
  describeDay,
  difficultyBlurb,
  difficultyName,
  difficultyWordOf,
  formatDateLabel,
} from './challenges';
import { BackIcon, ChevronIcon, DuelIcon, FriendsIcon, TickIcon } from './Icons';

/**
 * The three things every challenge screen is made of: pick a day, pick a difficulty, open what
 * those two name.
 *
 * Shared because the daily and the two weekly screens differ only in what the words mean. Three
 * copies of "step through the dates I was given" is three chances for one of them to let somebody
 * step past the end of the list.
 */

// ---- picking a day ----------------------------------------------------------------------------

interface DayStripProps {
  /** Every entry on offer, earliest first. Never contains one nothing is behind. */
  days: string[];
  value: string;
  onChange: (day: string) => void;
  /**
   * How an entry is written out. A date by default, which is what the daily challenge wants and
   * what a week is named for; the monthly challenge passes its own, because `2026 March` is not a
   * date and does not read as one.
   */
  format?: (label: string) => string;
  /** The relative line beside it. Today / Yesterday / how long ago, by default. */
  describe?: (label: string) => string | null;
  /** What the two arrows and the list are called, for a screen reader. */
  names?: { back: string; forward: string; pick: string };
}

/** What the controls are called when nobody says otherwise: a strip of days. */
const DAY_NAMES = { back: 'The day before', forward: 'The day after', pick: 'Which day' };

/**
 * The entry being looked at, with a step either side and the whole list behind it.
 *
 * Both, rather than one or the other. The arrows are for what people actually do — "the one before
 * this" — and the list is the only way to reach something six months back without pressing an arrow
 * a hundred and eighty times. The arrows step through *available* entries rather than through the
 * calendar, so there is no way to land on one with nothing behind it.
 *
 * The list is a native `select` on purpose: a phone gives that its own full-screen wheel, which is
 * a better date picker than anything worth writing here. `input type="date"` is the obvious
 * alternative and is wrong — it offers every day there has ever been, including the ones with no
 * puzzle and the ones that have not happened yet, and it cannot offer a month at all.
 *
 * What an entry *is* comes in as three small functions rather than being decided here. This strip
 * steps through a list somebody else assembled and ordered; it does not know whether the steps are
 * days, weeks or months, and the moment it did there would be a fourth kind it did not know about.
 */
export function DayStrip({
  days,
  value,
  onChange,
  format = formatDateLabel,
  describe = describeDay,
  names = DAY_NAMES,
}: DayStripProps) {
  const at = days.indexOf(value);
  const relative = describe(value);

  return (
    <div className="daystrip">
      <button
        className="step"
        aria-label={names.back}
        disabled={at <= 0}
        onClick={() => onChange(days[at - 1]!)}
      >
        <BackIcon size={20} />
      </button>

      <label className="daypick">
        <span className="dayface">
          <span className="dayname">{format(value)}</span>
          {relative && <span className="dayrelative">{relative}</span>}
        </span>
        <select
          value={value}
          aria-label={names.pick}
          onChange={(event) => onChange(event.target.value)}
        >
          {/* newest first here, though the array is oldest first: the list is scrolled through by
              somebody looking for something recent, and the arrows are what walk it in order */}
          {[...days].reverse().map((day) => (
            <option key={day} value={day}>
              {format(day)}
            </option>
          ))}
        </select>
      </label>

      <button
        className="step"
        aria-label={names.forward}
        disabled={at < 0 || at >= days.length - 1}
        onClick={() => onChange(days[at + 1]!)}
      >
        <ChevronIcon size={20} />
      </button>
    </div>
  );
}

// ---- picking a difficulty ---------------------------------------------------------------------

interface DifficultyChoiceProps {
  /** The words that can actually be served, easiest first. Empty means there is nothing here. */
  available: string[];
  busy?: boolean;
  onChoose: (difficulty: string) => void;
  /** The words this player has already finished here, ticked rather than hidden. */
  solved?: ReadonlySet<string>;
  /** What to say when there are none. Each screen knows why its own list came back empty. */
  emptyMessage?: string;
}

/**
 * How hard would you like it?
 *
 * Built from what the server said is available rather than from the five words the vocabulary has,
 * which is the whole reason the label index reports them: a row offering "Expert" on a day that
 * holds three beginners is a tap that answers nothing, and the person tapping it has no way to tell
 * that from a bug.
 */
export function DifficultyChoice({
  available,
  busy = false,
  onChoose,
  solved,
  emptyMessage = 'Nothing here has been measured yet.',
}: DifficultyChoiceProps) {
  if (available.length === 0) {
    return <p className="muted pad-in">{emptyMessage}</p>;
  }

  return (
    <ul className="cards">
      {available.map((difficulty) => {
        const blurb = difficultyBlurb(difficulty);
        const done = solved?.has(difficulty) ?? false;

        return (
          <li key={difficulty}>
            <button
              className={`card level-${difficulty}`}
              disabled={busy}
              onClick={() => onChoose(difficulty)}
            >
              <span className="card-text">
                <span className="card-name">{difficultyName(difficulty)}</span>
                {blurb && <span className="card-blurb">{blurb}</span>}
              </span>
              {/* Ticked rather than removed: finishing one is not a reason to be stopped from
                  playing it again, and "which of these have I had?" is the question somebody
                  coming back to a week of puzzles is actually asking. */}
              {done && (
                <span className="card-done" title="You have finished this one">
                  <TickIcon size={16} />
                </span>
              )}
              <ChevronIcon size={18} />
            </button>
          </li>
        );
      })}
    </ul>
  );
}

// ---- playing with somebody --------------------------------------------------------------------

/** Whether a shape can be shared between two players: an even number of grids, half each. */
export function canPlayTogether(gridCount: number): boolean {
  return gridCount >= 2 && gridCount % 2 === 0;
}

/**
 * Who the next puzzle is played with, and how: solved together, half the grids each, or raced as a
 * duel. Absent for a puzzle played alone.
 */
export interface Company {
  kind: 'together' | 'duel';
  friendId: string;
}

interface PlayWithProps {
  playerId: string | null;
  /** How many grids the shape on offer has. Playing together is offered only when it splits in two. */
  gridCount: number;
  company: Company | null;
  onCompany: (company: Company | null) => void;
}

/** What each way of playing with a friend is called, and what it promises. */
const WAYS = {
  together: {
    offer: 'Invite friend',
    blurb: 'Solve it together: half the grids each, and the blocks between the halves shared.',
    chosen: (name: string) => `With ${name}`,
    next: 'Pick a difficulty to ask them. You can start on your half straight away.',
    who: 'Who would you like to play with?',
  },
  duel: {
    offer: 'Challenge a friend',
    blurb: 'A live duel: the same puzzle, a board each, first to solve it wins. No checks, no hints.',
    chosen: (name: string) => `Duel against ${name}`,
    next: 'Pick a difficulty to challenge them. It starts as soon as they accept — on a puzzle neither of you has played.',
    who: 'Who would you like to challenge?',
  },
} as const;

/**
 * Invite friend, and Challenge a friend: the offers, above the difficulties, to play the next puzzle
 * with somebody rather than alone.
 *
 * Above the difficulties rather than beside each of them, because who you are playing with is
 * decided once and the difficulty after it — and with a friend picked, the difficulty you tap is the
 * invitation, or the challenge.
 *
 * Friends only, and accepted ones, because either way the other player sees your board, or how
 * far through it you are — the same people this player has already agreed to share their solves
 * with.
 */
export function PlayWith({ playerId, gridCount, company, onCompany }: PlayWithProps) {
  const [asking, setAsking] = useState<Company['kind'] | null>(null);

  // only once somebody is choosing: nothing to fetch for a player who is going to play alone
  const kind = company?.kind ?? asking;
  const friends = useAsync(
    () => (kind && playerId ? api.getFriends(playerId) : Promise.resolve(null)),
    [kind !== null, playerId],
  );

  if (!playerId) return null;

  const splittable = canPlayTogether(gridCount);

  if (!kind) {
    return (
      <ul className="cards together">
        {(splittable ? (['together', 'duel'] as const) : (['duel'] as const)).map((way) => (
          <li key={way}>
            <button className="card" onClick={() => setAsking(way)}>
              {way === 'duel' ? <DuelIcon size={22} /> : <FriendsIcon size={22} />}
              <span className="card-text">
                <span className="card-name">{WAYS[way].offer}</span>
                <span className="card-blurb">{WAYS[way].blurb}</span>
              </span>
              <ChevronIcon size={18} />
            </button>
          </li>
        ))}
      </ul>
    );
  }

  const words = WAYS[kind];
  const list = friends.data?.friends ?? [];
  const chosen = company ? list.find((friend) => friend.id === company.friendId) : undefined;

  // Not asked yet is not the same as nobody there: the render that opens the card comes before the
  // request it sets off, and saying "nobody to ask" for that one frame is a flash of a wrong answer.
  const loading = friends.loading || (friends.data === null && !friends.error);

  const blurb = chosen
    ? words.next
    : loading
      ? 'Loading…'
      : friends.error
        ? friends.error
        : list.length === 0
          ? 'Nobody to ask yet — friends are added from the menu.'
          : words.who;

  return (
    <ul className="cards together">
      <li>
        <div className={chosen ? 'card chosen together-pick' : 'card together-pick'}>
          {kind === 'duel' ? <DuelIcon size={22} /> : <FriendsIcon size={22} />}
          <span className="card-text">
            <span className="card-name">{chosen ? words.chosen(chosen.name) : words.offer}</span>
            <span className="card-blurb">{blurb}</span>
            {!chosen && list.length > 0 && (
              <span className="together-friends">
                {list.map((friend) => (
                  <button key={friend.id} className="chip" onClick={() => onCompany({ kind, friendId: friend.id })}>
                    {friend.name}
                  </button>
                ))}
              </span>
            )}
          </span>
          <button
            className="chip"
            onClick={() => {
              onCompany(null);
              setAsking(null);
            }}
          >
            Alone
          </button>
        </div>
      </li>
    </ul>
  );
}

// ---- what has already been done ---------------------------------------------------------------

/**
 * Which of a collection's puzzles this player has already finished, as `label|difficulty`.
 *
 * Scoped to the collection rather than read whole, which is what the results endpoint's collection
 * filter is for: the question is "which of these have I had", and answering it by reading a career
 * would be a career's worth of rows per screen.
 *
 * Both halves come off the result itself — the label the puzzle carries and the level its rating is
 * filed at — so nothing has to be fetched per row. A result with no label or no rating is left out
 * rather than guessed at: it cannot be matched against anything a date screen offers.
 */
export function useSolvedHere(playerId: string | null, collectionId: string | null) {
  return useAsync(async () => {
    if (!playerId || !collectionId) return new Set<string>();

    const results = await api.getPlayerResults(playerId, collectionId);

    return new Set(
      results
        .filter((result) => result.puzzleLabel && result.rating)
        .map((result) => `${result.puzzleLabel}|${difficultyWordOf(result.rating!)}`),
    );
  }, [playerId, collectionId]);
}

/** The difficulties already finished on one day, out of {@link useSolvedHere}'s answer. */
export function solvedOn(solved: ReadonlySet<string> | null | undefined, day: string): Set<string> {
  const done = new Set<string>();
  if (!solved) return done;

  for (const key of solved) {
    const [label, difficulty] = key.split('|');
    if (label === day && difficulty) done.add(difficulty);
  }

  return done;
}

// ---- opening what was chosen ------------------------------------------------------------------

/**
 * Opening a puzzle to look at rather than to play: the solve it is being opened from.
 *
 * A history row is a finished evening, and what somebody wants from one is to see how it came out —
 * so the board comes up complete and read-only, with the reading the clock stopped at and the help
 * it took. Absent everywhere else, which is what "play this" means.
 */
export interface Review {
  /** What the recorded solve took, so the header shows that rather than a clock at zero. */
  elapsedMs: number;
  /** How many distinct hints it needed. Reported beside the time; nothing counts from here. */
  hintsUsed: number;
  /**
   * Whether that solve had its marks filled in for it. Reported beside the hints, because it
   * is the same question — how much of this was done for you — and a time shown without it invites
   * a comparison that is not fair.
   */
  marksFilled?: boolean;
  /** How many distinct boards it was checked on. The same question again. */
  checks?: number;
}

/**
 * Opening a puzzle: to play it, or — with a review — to look at how a solve of it came out, or —
 * with company — to ask a friend to solve it together, or to challenge them to a duel on it.
 *
 * May take a moment, since a puzzle somebody is part-way through comes back from the server with
 * its board, and a screen that offered it should still be showing its busy state while that happens.
 */
export type StartPuzzle = (puzzle: Puzzle, review?: Review, company?: Company) => void | Promise<void>;

/**
 * Fetching a puzzle and handing it over, with the two things every caller then needs: whether it is
 * still happening, and what went wrong if it did.
 *
 * A hook rather than a helper so that the busy flag belongs to the screen showing it. `null` from
 * the loader is not an error — it is the server saying nothing matched, which is a sentence rather
 * than a stack trace.
 */
export function useOpening(onStart: StartPuzzle) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const open = useCallback(
    async (
      load: () => Promise<Puzzle | null>,
      nothing = 'There is no puzzle there.',
      review?: Review,
      company?: Company,
    ) => {
      setBusy(true);
      setError(null);
      try {
        const puzzle = await load();
        if (puzzle) await onStart(puzzle, review, company);
        else setError(nothing);
      } catch (err) {
        setError(err instanceof ApiError ? err.message : String(err));
      } finally {
        setBusy(false);
      }
    },
    [onStart],
  );

  return { busy, error, open };
}

/**
 * The one puzzle a collection, a day and a difficulty name — or null when the three of them name
 * nothing.
 *
 * Two calls rather than one because a listing row is a summary: it says what a puzzle is and not
 * what is on it, and the board needs the clues. The listing is asked for a single row, so the first
 * call is a lookup rather than a page.
 *
 * The listing rather than `getRandomPuzzle`, even though a day at a difficulty is almost always one
 * puzzle: "almost always" is not a thing to build a daily challenge on. Whoever opens Tuesday's
 * expert twice should get Tuesday's expert twice.
 */
export async function labelledPuzzle(
  collectionId: string,
  label: string,
  difficulty: string,
): Promise<Puzzle | null> {
  const page = await api.getPuzzles({
    collection: collectionId,
    label,
    difficulty,
    pageSize: 1,
  });

  const first = page.puzzles[0];

  return first ? await api.getPuzzle(first.id) : null;
}
