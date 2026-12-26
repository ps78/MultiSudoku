import { useState } from 'react';
import {
  ApiError,
  api,
  countFilled,
  describeRating,
  formatDuration,
  puzzleFromClues,
  useAsync,
  type CoopGame,
  type PlayerResult,
  type Puzzle,
} from '@multisudoku/shared';
import { AppBar, RatingTag } from './Chrome';
import { useOpening, type StartPuzzle } from './Choosing';
import { resultNames, resultRating } from './challenges';
import { describeHelpShort } from './help';
import { partnerOf, togetherState } from './coop';
import { DiscardIcon, TickIcon } from './Icons';
import { isFinished, progressOf, toPuzzle, type SavedGame } from './saves';

interface ProgressProps {
  playerName: string;
  /** Whose record the history half is. Null means nobody is keeping score on this device. */
  playerId: string | null;
  /**
   * The games this player is part-way through, as the server listed them — null while that is not
   * known yet. Held by the app rather than fetched here, because the home screen shows the same list
   * and the two have to agree after a game is discarded.
   */
  games: SavedGame[] | null;
  /** What went wrong asking for them, if anything did. */
  gamesError: string | null;
  /** The games together this player is in, invitations included; null while not known yet. */
  together?: CoopGame[] | null;
  onStart: StartPuzzle;
  /** Opens a game together, joining it first when it is an invitation to this player. */
  onOpenTogether?: (game: CoopGame) => Promise<void>;
  /** Told when a game is thrown away, so the list is asked for again. */
  onChanged: () => void;
  /** Told when a game together is left, so that list is asked for again. */
  onTogetherChanged?: () => void;
}

/**
 * What is unfinished, and what has been finished — both from the server, and both the same on every
 * device somebody plays on.
 *
 * **In progress** is the player's games: a board, its marks, its undo stack and its clock, written
 * down on every change. They used to live in this browser's `localStorage`, which meant a game
 * started on the phone was nowhere to be seen on the laptop, and a cleared cache was a lost evening.
 * The server keeps them for the player alone.
 *
 * **History** is the record: a solve is a row against a player — which puzzle, how long, how much
 * help — and it is what `pi.sh pull-db-user` brings down.
 *
 * The two halves still behave differently. An unfinished row opens the board exactly as it was
 * left. A finished row fetches the puzzle again by its id, because what is stored is the fact of
 * the solve and not the grid — falling back to the copy of the clues the user store took when it
 * was finished, which is what makes deleting a puzzle in the builder something that costs the
 * library a row and a player nothing.
 *
 * And it opens it *finished*: the answer filled in and nothing editable, because a history row is an
 * evening that already happened and what anybody wants from one is to see how it came out. The
 * board's own Play again is how it becomes a game instead.
 */
export function Progress({
  playerName,
  playerId,
  games,
  gamesError,
  together,
  onStart,
  onOpenTogether,
  onChanged,
  onTogetherChanged,
}: ProgressProps) {
  const { busy, error, open } = useOpening(onStart);
  const [discardError, setDiscardError] = useState<string | null>(null);
  const [joining, setJoining] = useState(false);

  /** Opens a game together, saying what went wrong where the list can show it. */
  const openTogether = async (game: CoopGame) => {
    if (!onOpenTogether) return;

    setJoining(true);
    setDiscardError(null);
    try {
      await onOpenTogether(game);
    } catch (err) {
      setDiscardError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setJoining(false);
    }
  };

  /**
   * Leaves a game together — declines it, withdraws it, or walks away part-way. The other player
   * carries on, and this one can rejoin from the home screen while they do; only the second of the
   * two to leave ends it. Asked about either way, and the question says which of the two this is.
   */
  const leaveTogether = async (game: CoopGame) => {
    if (!playerId) return;

    const partner = partnerOf(game, playerId);
    const question = game.status.left.includes(partner.id)
      ? `Leave ${game.name}? ${partner.name} has left already, so the game ends and nothing is recorded.`
      : `Leave ${game.name}? ${partner.name} can carry on without you, and you can rejoin from the ` +
        'home screen while they do.';

    if (!window.confirm(question)) return;

    setDiscardError(null);
    try {
      await api.leaveCoop(playerId, game.id);
      onTogetherChanged?.();
    } catch (err) {
      setDiscardError(err instanceof ApiError ? err.message : String(err));
    }
  };

  const history = useAsync(
    () => (playerId ? api.getPlayerResults(playerId) : Promise.resolve([])),
    [playerId],
  );

  const discard = async (saved: SavedGame) => {
    if (!playerId) return;

    const { filled, total } = progressOf(saved);

    // Asked about, because there is no undo: the board, the marks, the undo stack and the clock all
    // go together.
    if (!window.confirm(`Discard ${saved.name}? ${filled} of ${total} cells will be lost.`)) return;

    setDiscardError(null);
    try {
      await api.deleteGame(playerId, saved.puzzleId);
      onChanged();
    } catch (err) {
      setDiscardError(err instanceof ApiError ? err.message : String(err));
    }
  };

  // A solved board is deleted by the server in the same write that records it, so this is all of
  // them — but it is written as a filter rather than assumed, because a full board whose solve could
  // not be filed is still a saved game and is not one to carry on with.
  const unfinished = (games ?? []).filter((saved) => !isFinished(saved));

  const solved = [...(history.data ?? [])].sort(
    (a, b) => Date.parse(b.lastSolvedAt) - Date.parse(a.lastSolvedAt),
  );

  // Worked out over the whole list rather than per row, because what a row is called depends on
  // whether anything else in the list is called the same thing.
  const names = resultNames(solved);

  return (
    <div className="app">
      <AppBar title="Progress & History" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {error && <p className="banner error">{error}</p>}
        {discardError && <p className="banner error">{discardError}</p>}

        <h2 className="section-head">In progress</h2>

        {!playerId && (
          <p className="muted pad-in">
            Nobody is playing on this device, so there is nobody to keep a game for. Choose who is
            playing from the menu.
          </p>
        )}
        {playerId && games === null && !gamesError && <p className="muted pad-in">Loading…</p>}
        {gamesError && <p className="banner error">{gamesError}</p>}

        {playerId && games !== null && unfinished.length === 0 && (
          <p className="muted pad-in">
            Nothing on the go. A puzzle turns up here once you have entered something, written a
            mark, taken a hint or spent half a minute on it.
          </p>
        )}

        {unfinished.length > 0 && (
          <ul className="cards">
            {unfinished.map((saved) => {
              const { filled, total } = progressOf(saved);
              const rating = describeRating(saved);
              const percent = total === 0 ? 0 : Math.round((filled / total) * 100);

              return (
                <li key={saved.puzzleId}>
                  <div className="card row">
                    <button
                      className="card-open"
                      disabled={busy}
                      onClick={() => void open(() => Promise.resolve(toPuzzle(saved)))}
                    >
                      <span className="card-text">
                        <span className="card-name">{saved.name}</span>
                        <span className="card-blurb">
                          {filled}/{total} cells · {formatDuration(saved.elapsedMs)}
                        </span>
                      </span>
                      <RatingTag label={rating} />
                      {/* How far in, as a bar rather than only as a fraction: scanning six rows for
                          the one that is nearly done is what this list is for. */}
                      <span className="bar-track" aria-hidden="true">
                        <span className="bar-fill" style={{ width: `${percent}%` }} />
                      </span>
                    </button>
                    <button
                      className="icon ghost danger"
                      aria-label={`Discard ${saved.name}`}
                      title="Throw this game away"
                      onClick={() => void discard(saved)}
                    >
                      <DiscardIcon size={19} />
                    </button>
                  </div>
                </li>
              );
            })}
          </ul>
        )}

        {/* Games together, apart from the rest: they are somebody else's evening as well, and the
            row says whose and where it stands. Only when there are any. */}
        {playerId && together && together.length > 0 && (
          <>
            <h2 className="section-head">Together</h2>
            <ul className="cards">
              {together.map((game) => (
                <li key={game.id}>
                  <TogetherRow
                    game={game}
                    playerId={playerId}
                    busy={busy || joining}
                    onOpen={() => void openTogether(game)}
                    onLeave={() => void leaveTogether(game)}
                  />
                </li>
              ))}
            </ul>
          </>
        )}

        <h2 className="section-head">History</h2>

        {!playerId && (
          <p className="muted pad-in">
            Nobody is keeping score on this device. Choose who is playing from the menu, and
            everything you finish is kept here.
          </p>
        )}
        {history.loading && <p className="muted pad-in">Loading…</p>}
        {history.error && <p className="banner error">{history.error}</p>}

        {playerId && !history.loading && !history.error && solved.length === 0 && (
          <p className="muted pad-in">
            Nothing finished yet. A puzzle is recorded here the moment its last cell goes in
            correctly.
          </p>
        )}

        {solved.length > 0 && (
          <ul className="cards">
            {solved.map((result, index) => (
              <li key={result.puzzleId}>
                <HistoryRow
                  result={result}
                  name={names[index]!}
                  busy={busy}
                  onOpen={() =>
                    void open(
                      () => openable(result, names[index]!),
                      'That puzzle is not in this store any more, and this solve is old enough that no copy of it was kept.',
                      // opened to be looked at rather than played: the board comes up as it was
                      // finished, with what that solve cost
                      {
                        elapsedMs: result.elapsedMs,
                        hintsUsed: result.hintsUsed,
                        marksFilled: result.marksFilled,
                        checks: result.checks,
                      },
                    )
                  }
                />
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  );
}

/**
 * The puzzle behind a finished row: fetched while the corpus has it, and rebuilt from the copy the
 * user store kept once it does not.
 *
 * Two sources rather than one because they are not equally good. The corpus row carries the rating
 * and the worked-out candidates and is the same puzzle it always was, so it wins whenever it is
 * there. The copy carries the clues, which is all a board actually needs — and is the reason a
 * puzzle deleted from the library still opens instead of answering 404.
 *
 * Null only for a solve recorded before copies were kept whose puzzle has since gone. There is
 * nothing left of that grid anywhere, and the row says so rather than pretending.
 *
 * Exported because a friend's list of solves opens its rows the same way.
 */
export function openable(result: PlayerResult, name: string): Promise<Puzzle | null> {
  if (result.inStore !== false) return api.getPuzzle(result.puzzleId);

  if (!result.values || !result.geometryId) return Promise.resolve(null);

  return Promise.resolve(
    puzzleFromClues({
      // The id goes with it although the corpus no longer has the puzzle: the server keeps the copy
      // these clues came from and answers for it — a game of it can be saved, its leaderboard read,
      // and a solve of it recorded for somebody meeting it for the first time.
      id: result.puzzleId,
      geometryId: result.geometryId,
      values: result.values,
      name,
      label: result.puzzleLabel,
    }),
  );
}

interface TogetherRowProps {
  game: CoopGame;
  playerId: string;
  busy: boolean;
  onOpen: () => void;
  onLeave: () => void;
}

/**
 * One game together: what it is, who it is with, how far the two of you are, and — while one of you
 * has not said yes — who is waiting for whom.
 */
function TogetherRow({ game, playerId, busy, onOpen, onLeave }: TogetherRowProps) {
  const partner = partnerOf(game, playerId);
  const state = togetherState(game, playerId);
  const filled = countFilled(game.values);
  const total = game.values.length;
  const percent = total === 0 ? 0 : Math.round((filled / total) * 100);

  const waiting =
    state === 'left'
      ? ' · you left — tap to rejoin'
      : state === 'invited'
        ? ' · tap to join'
        : game.status.left.includes(partner.id)
          ? ` · ${partner.name} left`
          : !game.status.accepted
            ? ` · waiting for ${partner.name}`
            : '';

  return (
    <div className="card row">
      <button className="card-open" disabled={busy} onClick={onOpen}>
        <span className="card-text">
          <span className="card-name">{game.name}</span>
          <span className="card-blurb">
            {game.shape} with {partner.name} · {filled}/{total} cells · {formatDuration(game.status.elapsedMs)}
            {waiting}
          </span>
        </span>
        <span className="bar-track" aria-hidden="true">
          <span className="bar-fill" style={{ width: `${percent}%` }} />
        </span>
      </button>
      {/* Not on a game already left: there is nothing more to leave, and it goes from the list
          once the other player leaves too. */}
      {state !== 'left' && (
        <button
          className="icon ghost danger"
          aria-label={`Leave ${game.name}`}
          title={
            state === 'invited'
              ? 'Say no to this game — you can still join it later, while it is going'
              : game.status.left.includes(partner.id)
                ? 'Leave this game — you are the last one in it, so it ends'
                : `Leave this game — ${partner.name} can carry on, and you can come back`
          }
          onClick={onLeave}
        >
          <DiscardIcon size={19} />
        </button>
      )}
    </div>
  );
}

interface HistoryRowProps {
  result: PlayerResult;
  /** What to call it, worked out against the rest of the list by {@link resultNames}. */
  name: string;
  busy: boolean;
  onOpen: () => void;
}

/**
 * One finished puzzle: what it was called, what the first run cost, and how hard it was.
 *
 * It opens, rather than merely reporting — seeing how it came out is the obvious thing to want from
 * a list of things you have played, and the row already knows which puzzle it is.
 *
 * Unless the puzzle has left the store and no copy of it was kept, and then it is a row and not a
 * button. The solve stays — that is the point of keeping it on the server — but there is nothing to
 * open, and a button that can only fail is worse than none.
 */
function HistoryRow({ result, name, busy, onOpen }: HistoryRowProps) {
  const help = describeHelpShort(result);
  const again = result.solves > 1 ? ` · ${result.solves} times` : '';
  const rating = resultRating(result);

  // `=== false` rather than a plain negation: a host that does not say has not lost the puzzle
  const gone = result.inStore === false;

  // Gone from the library is not the same as gone: the clues were copied here when it was solved,
  // and a board can be laid out from those. Only a solve older than that copying has nothing left.
  const lost = gone && !(result.values && result.geometryId);

  const text = (
    <span className="card-text">
      <span className="card-name">{name}</span>
      <span className="card-blurb">
        {formatDuration(result.elapsedMs)}
        {help}
        {again}
        {gone && (lost ? ' · no copy of this one was kept' : ' · no longer in the library')}
      </span>
    </span>
  );

  const tag = <RatingTag label={rating} />;

  const done = (
    <span className="card-done" title="Finished">
      <TickIcon size={16} />
    </span>
  );

  if (lost) {
    return (
      <div className="card row">
        <div className="card-open quiet">
          {text}
          {tag}
          {done}
        </div>
      </div>
    );
  }

  return (
    <div className="card row">
      <button
        className="card-open"
        disabled={busy}
        title={gone ? 'See the copy kept when you finished it' : 'See how this one came out'}
        onClick={onOpen}
      >
        {text}
        {tag}
        {done}
      </button>
    </div>
  );
}
