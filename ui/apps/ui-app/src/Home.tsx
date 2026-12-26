import { useState } from 'react';
import { ApiError, navigate, type CoopGame, type Duel, type PendingFriend } from '@multisudoku/shared';
import { AppBar } from './Chrome';
import {
  CubeIcon,
  DailyIcon,
  DuelIcon,
  FriendsIcon,
  LearnIcon,
  MonthlyIcon,
  PodiumIcon,
  PracticeIcon,
  ScanIcon,
  ResumeIcon,
  SurpriseIcon,
  WeeklyIcon,
} from './Icons';
import { partnerOf, togetherState, type TogetherState } from './coop';
import { describeDuel, isLive } from './duel';
import { isFinished, progressOf, type SavedGame } from './saves';
import { Tile, type TileProps } from './Tile';

/** The order games together are listed in: whoever is waiting for an answer first. */
const TOGETHER_ORDER: Record<TogetherState, number> = { invited: 0, left: 1, playing: 2 };

/**
 * How many games together the home screen has room for. It is one screen with no scrolling, and a
 * line of notices that pushed the tiles off the bottom would be the thing it was built not to be.
 */
const MAX_TOGETHER_NOTICES = 3;

/** What a game together's line on the home screen says, and what it says when hovered. */
function describeTogether(game: CoopGame, playerId: string, state: TogetherState) {
  const partner = partnerOf(game, playerId);
  const halves = 'Half the grids are yours, and the blocks between the halves you share.';

  switch (state) {
    case 'invited':
      return {
        text: `${partner.name} asks you to solve a ${game.shape} together`,
        title: `Join ${partner.name}. ${halves}`,
      };
    case 'left':
      return {
        text: `Your ${game.shape} with ${partner.name} is still going — rejoin`,
        title: `You left this one and ${partner.name} carried on. Rejoin to pick up your half again.`,
      };
    default:
      return game.status.left.includes(partner.id)
        ? {
            text: `${partner.name} left your ${game.shape} — carry on`,
            title: `The game goes on without ${partner.name}, who can come back to it while you are in it.`,
          }
        : game.status.accepted
          ? { text: `Your ${game.shape} with ${partner.name} — carry on`, title: halves }
          : {
              text: `Your ${game.shape} — ${partner.name} has not joined yet`,
              title: `You can carry on with your half meanwhile. ${halves}`,
            };
  }
}

interface HomeProps {
  playerName: string;
  /** Who is playing, which is what says which games together are invitations to them. */
  playerId?: string | null;
  /** Every game this player is part-way through, most recently started first. */
  saved: SavedGame[];
  /** The games together this player is in, invitations included. */
  together?: CoopGame[];
  /** The duels this player has been in. Only the open ones are shown here. */
  duels?: Duel[];
  /** Friend requests waiting for this player's answer. Shown only when there are any. */
  waiting?: PendingFriend[];
  /** Opens a game together — joining it, when it is an invitation. */
  onOpenTogether?: (game: CoopGame) => Promise<void>;
  /** Opens a duel — accepting it, when it is a challenge to this player. */
  onOpenDuel?: (duel: Duel) => Promise<void>;
  /** Says no to a challenge. */
  onDeclineDuel?: (duel: Duel) => Promise<void>;
}

/**
 * Where the app opens: where you stand, the ways into a new puzzle, and the ways to get better.
 *
 * Eight tiles of one size in two columns, on one screen with no scrolling. It used to be a stack of
 * eight full-width rows, each with a line saying what was behind it, and the leaderboard was the
 * row that pushed the last of them below the fold. The lines were what cost the height, and none of
 * them was needed once the names were read: "Daily Challenge" says what it is.
 *
 * Three groups, told apart by colour rather than by headings — a heading over each was three more
 * lines of height spent on saying what the colours already say:
 *
 * - **Your record** — your own solves and how they compare with your friends'.
 * - **Play** — the four ways into a puzzle, as a square of four. Daily beside weekly, monthly beside
 *   surprise: the three dated series are one progression, and their glyphs are drawn as one — a
 *   square, a row, a block.
 * - **Improve** — the explanations, and the boards to try them on.
 *
 * Every tile is the same tile: glyph on the left, name on the right, one name per line of words, at
 * one size for glyph and text across the whole screen. That sameness is the design — a screen of
 * eight things that are each laid out a little differently reads as eight things, where eight laid
 * out alike reads as one grid with three colours in it.
 *
 * What is *not* here is a library. There used to be a list of every collection in the store with a
 * difficulty, shape and score filter over it, and it was the only screen: choosing a puzzle meant
 * knowing which corpus it was in. These tiles are that decision made for you, one way each, which
 * is the whole point of them.
 */
export function Home({
  playerName,
  playerId = null,
  saved,
  together = [],
  duels = [],
  waiting = [],
  onOpenTogether,
  onOpenDuel,
  onDeclineDuel,
}: HomeProps) {
  // Only the unfinished ones, which since a solved board stopped being kept is all of them — but
  // said rather than assumed, because a board finished while nobody was keeping score is never
  // recorded and stays here.
  const open = saved.filter((game) => !isFinished(game));
  const latest = open[0];
  const progress = latest ? progressOf(latest) : null;

  // Every game together, on this screen and not only behind Progress & History: each one is
  // somebody else's evening too. Invitations first, since somebody is waiting for an answer; then
  // the games this player left, which are still going and can be rejoined without being asked
  // again; then the ones they are in. A handful at most — the rest are a tap away in the list.
  const states = new Map(together.map((game) => [game.id, playerId ? togetherState(game, playerId) : 'playing']));
  const shown = [...together]
    .sort((a, b) => TOGETHER_ORDER[states.get(a.id)!] - TOGETHER_ORDER[states.get(b.id)!])
    .slice(0, MAX_TOGETHER_NOTICES);
  const more = together.length - shown.length;

  // Asked and not answered is an invitation rather than a game going; everything else counts with
  // the rest of what is in progress.
  const going = together.filter((game) => states.get(game.id) !== 'invited').length;

  const [joining, setJoining] = useState(false);
  const [joinError, setJoinError] = useState<string | null>(null);

  const join = (game: CoopGame) => act(() => onOpenTogether?.(game));

  const act = async (action: () => Promise<void> | undefined) => {
    setJoining(true);
    setJoinError(null);
    try {
      await action();
    } catch (err) {
      setJoinError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setJoining(false);
    }
  };

  // The duels still open: a challenge to answer first — somebody is sitting in front of a waiting
  // screen — then the rest, newest first as the server sends them.
  const openDuels = playerId
    ? duels
        .filter(isLive)
        .sort((a, b) => Number(b.state === 'invited' && b.opponent.id === playerId) -
                        Number(a.state === 'invited' && a.opponent.id === playerId))
    : [];

  return (
    <div className="app home">
      <AppBar title="MultiSudoku" playerName={playerName} />

      <div className="scroll">
        <div className="home-layout">
          {/* Only while somebody is waiting for an answer. A request is somebody asking a question,
              and the friends screen behind the menu is somewhere nobody goes unprompted — so this is
              the prompt, and it goes away once there is nothing to answer. One line, because it is
              the one thing on this screen that is not always there, and it should not push the
              rest off the bottom when it is. */}
          {waiting.length > 0 && (
            <button className="home-notice" onClick={() => navigate('friends')}>
              <FriendsIcon size={20} />
              <span className="home-notice-text">
                {`${waiting.map((request) => request.name).join(', ')} would like to compare solves`}
              </span>
              <span className="tile-count">{waiting.length}</span>
            </button>
          )}

          {/* The games together, one line each, for the same reason a friend request is one:
              somebody else is in each of them. Tapping one opens the board with your half of it —
              saying yes to an invitation, or rejoining a game you left, on the way. Leaving is in
              Progress & History, beside the game. */}
          {playerId && shown.map((game) => (
            <button
              key={game.id}
              className="home-notice"
              disabled={joining}
              onClick={() => void join(game)}
              title={`${game.name}. ${describeTogether(game, playerId, states.get(game.id)!).title}`}
            >
              <FriendsIcon size={20} />
              <span className="home-notice-text">
                {describeTogether(game, playerId, states.get(game.id)!).text}
              </span>
            </button>
          ))}
          {/* The open duels, one line each. A challenge is accepted by tapping it — the count starts
              at once for both of you — or declined with the button beside it. */}
          {playerId && openDuels.map((duel) => {
            const challenged = duel.state === 'invited' && duel.opponent.id === playerId;

            return (
              <div key={duel.id} className="home-notice-row">
                <button
                  className="home-notice duel"
                  disabled={joining}
                  onClick={() => void act(() => onOpenDuel?.(duel))}
                  title={`${duel.name}, ${duel.shape}.${challenged ? ' Accept: the board appears for both of you on a count of three.' : ''}`}
                >
                  <DuelIcon size={20} />
                  <span className="home-notice-text">{describeDuel(duel, playerId)}</span>
                </button>
                {challenged && (
                  <button
                    className="chip"
                    disabled={joining}
                    onClick={() => void act(() => onDeclineDuel?.(duel))}
                  >
                    Decline
                  </button>
                )}
              </div>
            );
          })}
          {more > 0 && (
            <button className="home-notice" onClick={() => navigate('progress')}>
              <FriendsIcon size={20} />
              <span className="home-notice-text">{`${more} more game${more === 1 ? '' : 's'} together`}</span>
            </button>
          )}
          {joinError && <p className="banner error">{joinError}</p>}

          <section className="home-group record" aria-label="Your record">
            {/* Never disabled, unlike when this led only to the games in this browser. Half of what
                is behind it is the server's record of everything finished, which this screen cannot
                see and which is there on a device that has never had a puzzle open. */}
            <HomeTile
              route="progress"
              icon={<ResumeIcon />}
              // the "&" stays with the word before it when the name is broken into lines
              name={'Progress\u00a0& History'}
              // Not an explanation of the tile but the state behind it: what you were in the middle
              // of. Absent when there is nothing, because an empty state needs no words.
              status={latest && progress ? `${latest.name} · ${progress.filled}/${progress.total}` : null}
              // The count is of what is still going, not of the whole list: a badge that counted
              // finished boards too would answer a question nobody is asking. Games together are
              // going too, and are listed behind it with the rest.
              count={open.length + going}
            />
            {/* Beside your own record rather than among the challenges: it is the same question —
                what has been solved — asked of everybody you play with. */}
            <HomeTile route="leaderboard" icon={<PodiumIcon />} name="Leaderboard" />
          </section>

          <section className="home-group play" aria-label="Play">
            <HomeTile route="daily" icon={<DailyIcon />} name="Daily Challenge" />
            <HomeTile route="weekly" icon={<WeeklyIcon />} name="Weekly Challenge" />
            <HomeTile route="monthly" icon={<MonthlyIcon />} name="Monthly Challenge" />
            <HomeTile route="surprise" icon={<SurpriseIcon />} name="Surprise Me" />
            {/* A fifth way into a puzzle: the one you bring yourself. */}
            <HomeTile route="scan" icon={<ScanIcon />} name="Scan a Puzzle" />
            {/* And the 3D cube, a prototype that is played here so it can be tried on a phone. */}
            <HomeTile route="cube" icon={<CubeIcon />} name="Cube Lab" />
          </section>

          <section className="home-group improve" aria-label="Improve">
            <HomeTile route="learn" icon={<LearnIcon />} name="Learn" />
            <HomeTile route="practice" icon={<PracticeIcon />} name="Practice" />
          </section>
        </div>
      </div>
    </div>
  );
}

/** A home tile: one word to a line, and a route to go to. */
function HomeTile({ route, ...rest }: { route: string } & Omit<TileProps, 'onClick'>) {
  return <Tile stacked onClick={() => navigate(route)} {...rest} />;
}
