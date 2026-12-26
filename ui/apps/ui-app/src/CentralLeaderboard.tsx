import { useMemo, useState } from 'react';
import {
  api,
  formatDuration,
  navigate,
  useAsync,
  type Collection,
  type Duel,
  type PlayerResult,
} from '@multisudoku/shared';
import { AppBar, RatingTag } from './Chrome';
import { useOpening, type Review, type StartPuzzle } from './Choosing';
import { difficultyName, resultNames, resultRating } from './challenges';
import { duelRecord } from './duel';
import { describeHelp } from './help';
import { TickIcon } from './Icons';
import { openable } from './Progress';
import {
  byPuzzle,
  compareSolves,
  difficultyOf,
  familiesOf,
  headToHead,
  inFamily,
  inPeriod,
  standingsOf,
  starsOf,
  type Family,
  type Period,
  type PuzzleSolves,
  type Shape,
} from './standings';

interface CentralLeaderboardProps {
  playerName: string;
  playerId: string | null;
  /** Every collection in the store, which is how a puzzle is told to be a daily, a weekly and so on. */
  collections: Collection[] | null;
  /** Which tab, from the route: `solves`, or anything else for the standings. */
  tab: string | null;
  /** On the solves tab, whose to show to begin with: a friend's id, `to-beat`, or nobody in particular. */
  who: string | null;
  /** Every duel this player has been in, for the duel points. Null while they have not arrived. */
  duels?: Duel[] | null;
  onStart: StartPuzzle;
}

/** The periods offered, all time first because that is the default. */
const PERIODS: { key: Period; name: string }[] = [
  { key: 'all', name: 'All time' },
  { key: 'month', name: 'This month' },
  { key: 'week', name: 'This week' },
];

/** The families, in the order the home screen's tiles come in. */
const FAMILIES: { key: Family; name: string }[] = [
  { key: 'daily', name: 'Daily' },
  { key: 'weekly', name: 'Weekly' },
  { key: 'monthly', name: 'Monthly' },
  { key: 'surprise', name: 'Surprise' },
];

/** How many puzzles the solves tab shows before asking to show more. A phone does not need a career at once. */
const PAGE = 40;

/**
 * Everything you and your friends have solved, and who is ahead — one screen, two tabs.
 *
 * **Standings** ranks the circle by points: each solve's stars for how unaided it was (three, less
 * one for checking and one for hints) times what its difficulty is worth, times what its shape is
 * worth against a single 9x9. Time does not enter into it, because times on different puzzles say
 * nothing about each other. It does in **head to head**, which only counts puzzles both people have
 * solved — there a quicker first solve is a fair win.
 *
 * **Solves** lists every puzzle somebody in the circle has finished, with each person's time and
 * stars on it, newest first. It is what the per-puzzle leaderboard could not be: somewhere to see
 * what a friend has been solving without opening puzzles one at a time. *To beat* is the puzzles a
 * friend has done and you have not.
 *
 * Everything is computed in the browser by `standings.ts`, from the circle's results and the list of
 * shapes, which is what says how many grids each one has and how big they are.
 */
export function CentralLeaderboard({
  playerName,
  playerId,
  collections,
  tab,
  who,
  duels = null,
  onStart,
}: CentralLeaderboardProps) {
  const circle = useAsync(
    () => (playerId ? api.getCircleResults(playerId) : Promise.resolve([])),
    [playerId],
  );
  const friends = useAsync(
    () => (playerId ? api.getFriends(playerId) : Promise.resolve(null)),
    [playerId],
  );

  // waited for with the results: a table drawn before the shapes arrive would count every solve as
  // one 9x9, then jump
  const shapeList = useAsync(() => api.getGeometries(), []);
  const shapes = useMemo(
    () => new Map<string, Shape>((shapeList.data ?? []).map((shape) => [shape.id, shape])),
    [shapeList.data],
  );
  const loading = circle.loading || shapeList.loading;
  const error = circle.error ?? shapeList.error;

  const [family, setFamily] = useState<Family | null>(null);
  const families = useMemo(() => familiesOf(collections ?? []), [collections]);

  // only the families this store has collections for: a chip that can only ever show nothing is a
  // question with no answer
  const offered = FAMILIES.filter((option) => [...families.values()].includes(option.key));

  const solves = useMemo(
    () => (circle.data ?? []).filter((solve) => inFamily(solve, family, families)),
    [circle.data, families, family],
  );

  const friendList = friends.data?.friends ?? [];
  const solvesTab = tab === 'solves';

  return (
    <div className="app leaderboard">
      <AppBar title="Leaderboard" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {!playerId ? (
          <p className="muted pad-in">
            Nobody is playing on this device. Choose who is playing from the menu, and the
            leaderboard is you and your friends.
          </p>
        ) : (
          <>
            <div className="segmented" role="tablist">
              <button
                role="tab"
                aria-selected={!solvesTab}
                className={solvesTab ? undefined : 'on'}
                onClick={() => navigate('leaderboard')}
              >
                Standings
              </button>
              <button
                role="tab"
                aria-selected={solvesTab}
                className={solvesTab ? 'on' : undefined}
                onClick={() => navigate('leaderboard/solves')}
              >
                Solves
              </button>
            </div>

            {offered.length > 0 && (
              <div className="filters" aria-label="Which puzzles">
                <button className={family === null ? 'chip on' : 'chip'} onClick={() => setFamily(null)}>
                  All puzzles
                </button>
                {offered.map((option) => (
                  <button
                    key={option.key}
                    className={family === option.key ? 'chip on' : 'chip'}
                    onClick={() => setFamily(option.key)}
                  >
                    {option.name}
                  </button>
                ))}
              </div>
            )}

            {loading && <p className="muted pad-in">Loading…</p>}
            {error && <p className="banner error">{error}</p>}

            {!loading && !error && (
              solvesTab ? (
                <SolvesTab
                  playerId={playerId}
                  solves={solves}
                  friends={friendList}
                  who={who}
                  onStart={onStart}
                />
              ) : (
                <StandingsTab
                  playerId={playerId}
                  solves={solves}
                  friends={friendList}
                  shapes={shapes}
                  duels={duels}
                  onStart={onStart}
                />
              )
            )}

            {friends.data && friendList.length === 0 && (
              <p className="note">
                Nobody to compare with yet. Friends are added from the menu, and each of you then
                sees every puzzle the other finishes.
              </p>
            )}
          </>
        )}
      </div>
    </div>
  );
}

interface TabProps {
  playerId: string;
  /** The circle's solves, already narrowed to the family chosen. */
  solves: PlayerResult[];
  friends: { id: string; name: string }[];
  onStart: StartPuzzle;
}

/** Who is ahead, by points over the period chosen, and how you stand against each friend. */
function StandingsTab({
  playerId,
  solves,
  friends,
  shapes,
  duels,
  onStart,
}: TabProps & { shapes: ReadonlyMap<string, Shape>; duels: Duel[] | null }) {
  const [period, setPeriod] = useState<Period>('all');
  const [opened, setOpened] = useState<string | null>(null);
  const { busy, error, open } = useOpening(onStart);

  const inside = solves.filter((solve) => inPeriod(solve, period));
  const people = [{ id: playerId, name: 'You' }, ...friends];
  const table = standingsOf(inside, people, shapes);

  return (
    <>
      <div className="filters" aria-label="Since when">
        {PERIODS.map((option) => (
          <button
            key={option.key}
            className={period === option.key ? 'chip on' : 'chip'}
            onClick={() => setPeriod(option.key)}
          >
            {option.name}
          </button>
        ))}
      </div>

      {error && <p className="banner error">{error}</p>}

      <ol className="standings ranking">
        {table.map((line, index) => (
          <li key={line.playerId} className={line.playerId === playerId ? 'mine' : undefined}>
            <span className="standing-rank">{index + 1}</span>
            <span className="standing-text">
              <span className="standing-name">{line.name}</span>
              <span className="standing-help">
                {line.solved === 1 ? '1 solved' : `${line.solved} solved`}
                {line.solved > 0 && ` · ${line.threeStars} with three stars`}
              </span>
            </span>
            <span className="standing-points" title="Points">
              {line.points}
              <span className="per">{line.points === 1 ? 'pt' : 'pts'}</span>
            </span>
          </li>
        ))}
      </ol>

      {duels && <DuelPoints duels={duels} playerId={playerId} />}

      {friends.length > 0 && <h2 className="section-head">Head to head</h2>}

      {friends.map((friend) => {
        const duel = headToHead(inside, playerId, friend.id);
        const expanded = opened === friend.id;

        return (
          <div key={friend.id} className="duel">
            <button
              className="card duel-face"
              aria-expanded={expanded}
              disabled={duel.shared.length === 0}
              onClick={() => setOpened(expanded ? null : friend.id)}
            >
              <span className="card-text">
                <span className="card-name">
                  You {duel.wins} – {duel.losses} {friend.name}
                </span>
                <span className="card-blurb">
                  {duel.shared.length === 0
                    ? 'No puzzle you have both solved yet'
                    : `${duel.shared.length} solved by both · the quicker first solve wins`}
                </span>
              </span>
            </button>

            {expanded && (
              <SharedList
                shared={duel.shared}
                friendName={friend.name}
                busy={busy}
                onOpen={(result, name) => void open(() => openable(result, name), undefined, reviewOf(result))}
              />
            )}
          </div>
        );
      })}

      <p className="note">
        Points are stars times difficulty times shape. Three stars, less one for checking and one
        for hints; filling in the marks costs nothing. Beginner counts 3, Intermediate 6, Advanced
        12 and Expert 24 on a 9x9, a 6x6 two thirds of that, a 12x12 four thirds and a 16x16 twice
        — and a puzzle of several grids once for each, so a 5-cross is worth five. Only first solves
        count. Time only decides head to head, where it is the same puzzle.
      </p>
    </>
  );
}

/**
 * Duel points: one for every live duel won, on the board or by the other player leaving it. Apart
 * from the standings' points, which are about how unaided a solve was — a duel is about who was
 * quicker, on the one puzzle where that is a fair question. All time, whatever the filters say:
 * a duel is not a daily or a weekly, and there are few enough of them that a period would mostly
 * show nothing.
 *
 * Only the duels this player was in: the score is between the two of you, so each friend's line is
 * your record against them rather than everything they have won elsewhere.
 */
function DuelPoints({ duels, playerId }: { duels: Duel[]; playerId: string }) {
  const { points, rivals } = duelRecord(duels, playerId);

  if (rivals.length === 0) {
    return (
      <>
        <h2 className="section-head">Duels</h2>
        <p className="note">
          No duels yet. Pick “Challenge a friend” above the difficulties of any challenge to race
          somebody on the same puzzle, live.
        </p>
      </>
    );
  }

  const sorted = [...rivals].sort((a, b) => b.wins - b.losses - (a.wins - a.losses) || b.wins - a.wins);

  return (
    <>
      <h2 className="section-head">Duels</h2>
      <ol className="standings ranking duel-points">
        <li className="mine">
          <span className="standing-text">
            <span className="standing-name">Your duel points</span>
            <span className="standing-help">
              {`${sorted.reduce((sum, rival) => sum + rival.wins + rival.losses, 0)} raced · one point per duel won`}
            </span>
          </span>
          <span className="standing-points" title="Duel points">
            {points}
            <span className="per">{points === 1 ? 'pt' : 'pts'}</span>
          </span>
        </li>
        {sorted.map((rival) => (
          <li key={rival.id}>
            <span className="standing-text">
              <span className="standing-name">
                You {rival.wins} – {rival.losses} {rival.name}
              </span>
              <span className="standing-help">
                {rival.losses === 1 ? `1 duel point to ${rival.name}` : `${rival.losses} duel points to ${rival.name}`}
              </span>
            </span>
          </li>
        ))}
      </ol>
    </>
  );
}

interface SharedListProps {
  shared: ReturnType<typeof headToHead>['shared'];
  friendName: string;
  busy: boolean;
  onOpen: (mine: PlayerResult, name: string) => void;
}

/** The puzzles behind a head-to-head score, each with both times and who took it. */
function SharedList({ shared, friendName, busy, onOpen }: SharedListProps) {
  const names = resultNames(shared.map((puzzle) => puzzle.mine));

  return (
    <ul className="cards duel-list">
      {shared.map((puzzle, index) => (
        <li key={puzzle.puzzleId}>
          <button className="card" disabled={busy} onClick={() => onOpen(puzzle.mine, names[index]!)}>
            <span className="card-text">
              <span className="card-name">{names[index]}</span>
              <span className={puzzle.won ? 'card-blurb won' : 'card-blurb'}>
                You {formatDuration(puzzle.mine.elapsedMs)}
              </span>
              <span className={puzzle.won ? 'card-blurb' : 'card-blurb won'}>
                {friendName} {formatDuration(puzzle.theirs.elapsedMs)}
              </span>
            </span>
            <RatingTag label={resultRating(puzzle.mine)} />
          </button>
        </li>
      ))}
    </ul>
  );
}

/** Whose solves the list is narrowed to: everyone's, one friend's, or the ones still to beat. */
type Who = 'everyone' | 'to-beat' | string;

/** Every puzzle the circle has finished, as one list, newest first. */
function SolvesTab({ playerId, solves, friends, who: initial, onStart }: TabProps & { who: string | null }) {
  // from the route on the way in — a friend's row on the friends screen arrives here picked out
  const [who, setWho] = useState<Who>(initial && initial.length > 0 ? initial : 'everyone');
  const [difficulty, setDifficulty] = useState<string | null>(null);
  const [shown, setShown] = useState(PAGE);
  const { busy, error, open } = useOpening(onStart);

  const puzzles = byPuzzle(solves).filter((puzzle) => {
    const mine = puzzle.solves.some((solve) => solve.playerId === playerId);

    if (who === 'to-beat') {
      if (mine || !puzzle.solves.some((solve) => solve.playerId !== playerId)) return false;
    } else if (who !== 'everyone' && !puzzle.solves.some((solve) => solve.playerId === who)) {
      return false;
    }

    return difficulty === null || difficultyOf(puzzle.solves[0]!) === difficulty;
  });

  // the difficulties there are anything at, easiest first
  const levels = ['beginner', 'intermediate', 'advanced', 'expert', 'machine'].filter((level) =>
    solves.some((solve) => difficultyOf(solve) === level),
  );

  const names = resultNames(puzzles.map((puzzle) => puzzle.solves[0]!));

  return (
    <>
      <div className="filters" aria-label="Whose">
        <button className={who === 'everyone' ? 'chip on' : 'chip'} onClick={() => setWho('everyone')}>
          Everyone
        </button>
        {friends.map((friend) => (
          <button
            key={friend.id}
            className={who === friend.id ? 'chip on' : 'chip'}
            onClick={() => setWho(friend.id)}
          >
            {friend.name}
          </button>
        ))}
        {friends.length > 0 && (
          <button
            className={who === 'to-beat' ? 'chip on' : 'chip'}
            title="Solved by a friend, not yet by you"
            onClick={() => setWho('to-beat')}
          >
            To beat
          </button>
        )}
      </div>

      {levels.length > 1 && (
        <div className="filters" aria-label="How hard">
          <button className={difficulty === null ? 'chip on' : 'chip'} onClick={() => setDifficulty(null)}>
            Any level
          </button>
          {levels.map((level) => (
            <button
              key={level}
              className={difficulty === level ? 'chip on' : 'chip'}
              onClick={() => setDifficulty(level)}
            >
              {difficultyName(level)}
            </button>
          ))}
        </div>
      )}

      {error && <p className="banner error">{error}</p>}

      {puzzles.length === 0 && (
        <p className="muted pad-in">
          {who === 'to-beat'
            ? 'Nothing to beat: you have solved everything your friends have.'
            : 'Nothing solved here yet.'}
        </p>
      )}

      {puzzles.length > 0 && (
        <ul className="cards">
          {puzzles.slice(0, shown).map((puzzle, index) => (
            <li key={puzzle.puzzleId}>
              <PuzzleCard
                puzzle={puzzle}
                name={names[index]!}
                playerId={playerId}
                busy={busy}
                onOpen={(result, review) =>
                  void open(
                    () => openable(result, names[index]!),
                    'That puzzle is not in this store any more, and no copy of it was kept.',
                    review,
                  )
                }
              />
            </li>
          ))}
        </ul>
      )}

      {puzzles.length > shown && (
        <div className="pad-in plain">
          <button className="wide-button" onClick={() => setShown((count) => count + PAGE)}>
            Show more
          </button>
        </div>
      )}
    </>
  );
}

interface PuzzleCardProps {
  puzzle: PuzzleSolves;
  name: string;
  playerId: string;
  busy: boolean;
  onOpen: (result: PlayerResult, review: Review | undefined) => void;
}

/**
 * One puzzle and everybody who has solved it, best first, the best marked when there is anybody to
 * beat. It opens finished when you have solved it — with its own leaderboard a tap away — and to
 * play when you have not: a friend's time on a puzzle you have not done is the obvious thing to
 * want to beat, and the answer is not on the board until you have.
 */
function PuzzleCard({ puzzle, name, playerId, busy, onOpen }: PuzzleCardProps) {
  const mine = puzzle.solves.find((solve) => solve.playerId === playerId);
  const first = puzzle.solves[0]!;
  const lost = first.inStore === false && !(first.values && first.geometryId);

  // Marked as the winner only when it beat the next one. Two friends who solved it together have
  // the same time, the same help and the same moment, and neither of them won.
  const second = puzzle.solves[1];
  const decided = second !== undefined && compareSolves(first, second) < 0;

  return (
    <button
      className="card puzzle-solves"
      disabled={busy || lost}
      title={mine ? 'See how it came out, and the leaderboard' : 'Play it — can you beat them?'}
      onClick={() => onOpen(mine ?? first, mine ? reviewOf(mine) : undefined)}
    >
      <span className="card-text">
        <span className="puzzle-head">
          <span className="card-name">{name}</span>
          <RatingTag label={resultRating(first)} />
        </span>

        {puzzle.solves.map((solve, index) => (
          <span key={solve.playerId} className="solve-line">
            <span className={index === 0 && decided ? 'solver won' : 'solver'}>
              {index === 0 && decided && <TickIcon size={13} />}
              {solve.playerId === playerId ? 'You' : solve.playerName ?? solve.playerId}
            </span>
            <span className="solve-time">{formatDuration(solve.elapsedMs)}</span>
            <Stars
              count={starsOf(solve)}
              help={solve.collaborative ? `${describeHelp(solve)}, solved together` : describeHelp(solve)}
            />
          </span>
        ))}

        {!mine && <span className="card-blurb">Not solved by you yet</span>}
        {lost && <span className="card-blurb">No copy of this one was kept</span>}
      </span>
    </button>
  );
}

/** One to three stars, the unearned ones drawn hollow, with what they stand for on hover. */
function Stars({ count, help }: { count: 1 | 2 | 3; help: string }) {
  return (
    <span className="stars" role="img" aria-label={`${count} of 3 stars: ${help}`} title={`With ${help}`}>
      {[1, 2, 3].map((star) => (
        <span key={star} className={star <= count ? 'star' : 'star off'} aria-hidden="true">
          {star <= count ? '★' : '☆'}
        </span>
      ))}
    </span>
  );
}

/** Opening a solve of your own to look at how it came out. */
function reviewOf(result: PlayerResult): Review {
  return {
    elapsedMs: result.elapsedMs,
    hintsUsed: result.hintsUsed,
    marksFilled: result.marksFilled,
    checks: result.checks,
  };
}
