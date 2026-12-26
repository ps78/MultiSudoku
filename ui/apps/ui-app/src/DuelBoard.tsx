import { useEffect, useRef, useState } from 'react';
import { formatDuration } from '@multisudoku/shared';
import type { DuelView } from './duel';

/**
 * The race at a glance: two bars across the top of the board, this player's on the left and the
 * other's on the right, each filling as its player fills cells.
 *
 * **Filled, not right.** A bar that only grew for correct cells would be a Check on every keystroke,
 * and Check is the one thing a duel does not offer. Both bars count cells with something in them, so
 * neither says anything about where anything goes.
 *
 * **The other's bar flashes every time it moves.** Mine moves because I pressed a key, and I know it
 * did; theirs moves behind my back, and a flash is how I find out without having to watch it.
 */
export function DuelBars({ duel, myFilled }: { duel: DuelView; myFilled: number }) {
  const total = Math.max(1, duel.duel.blanks);
  const theirs = duel.rival.filled;

  // one more each time their count goes up, which remounts the flash so it plays again
  const [pulse, setPulse] = useState(0);
  const last = useRef(theirs);

  useEffect(() => {
    if (theirs > last.current) setPulse((count) => count + 1);
    last.current = theirs;
  }, [theirs]);

  return (
    <div className="vs-bars" aria-label="How far each of you has got">
      <Bar
        name="You"
        filled={Math.min(myFilled, total)}
        total={total}
        side="mine"
        won={duel.won}
      />
      <Bar
        name={duel.rival.name}
        filled={Math.min(theirs, total)}
        total={total}
        side="theirs"
        won={duel.lost}
        pulse={pulse}
      />
    </div>
  );
}

function Bar({
  name,
  filled,
  total,
  side,
  won,
  pulse = 0,
}: {
  name: string;
  filled: number;
  total: number;
  side: 'mine' | 'theirs';
  won: boolean;
  pulse?: number;
}) {
  return (
    <div className={`vs-bar ${side}${won ? ' won' : ''}`}>
      <span className="vs-label">
        <span className="vs-name">{name}</span>
        <span className="vs-count">
          {filled}/{total}
        </span>
      </span>
      <span
        className="vs-track"
        role="progressbar"
        aria-label={`${name}: ${filled} of ${total} cells filled`}
        aria-valuemin={0}
        aria-valuemax={total}
        aria-valuenow={filled}
      >
        <span className="vs-fill" style={{ width: `${(100 * filled) / total}%` }} />
        {pulse > 0 && <span key={pulse} className="vs-flash" aria-hidden="true" />}
      </span>
    </div>
  );
}

/**
 * What is laid over the board when it is not simply being raced: the wait for an answer, the count
 * to the start, and the verdict.
 *
 * The board is covered, not merely dimmed, before the start — a puzzle on show while the other
 * player's phone is still opening it would be a head start. The verdict is laid over a board that
 * stays where it was, and whoever lost can put it away and finish the puzzle.
 */
export function DuelOverlay({
  duel,
  onLeave,
  onDismiss,
}: {
  duel: DuelView;
  /** Leaves the board: withdrawing a challenge, or going back once the duel is off. */
  onLeave: () => void;
  /** Puts the verdict away, to look at the board — or, having lost, to finish it. */
  onDismiss: () => void;
}) {
  const { state, rival, me } = duel;
  const outcome = duel.duel.outcome;

  if (state === 'invited') {
    const asking = duel.duel.challenger.id === me.id;

    return (
      <div className="vs-overlay covering" role="dialog" aria-label="Duel">
        <div className="vs-card">
          <p className="vs-kicker">Duel</p>
          <p className="vs-headline">{asking ? `Waiting for ${rival.name}…` : 'Accepting…'}</p>
          <p className="vs-text">
            {asking
              ? 'The board appears for both of you at once, on a count of three, as soon as they accept.'
              : 'Get ready.'}
          </p>
          {asking && (
            <button className="vs-action" onClick={onLeave}>
              Cancel the duel
            </button>
          )}
        </div>
      </div>
    );
  }

  if (state === 'countdown') {
    return (
      <div className="vs-overlay covering" role="dialog" aria-label="Duel starting">
        <div className="vs-card">
          <p className="vs-kicker">You against {rival.name}</p>
          {/* keyed by the number, so each one lands afresh */}
          <p key={duel.countdown} className="vs-count-big" aria-live="assertive">
            {duel.countdown}
          </p>
          <p className="vs-text">No checks, no hints. First to fill it in correctly wins.</p>
        </div>
      </div>
    );
  }

  if (state !== 'over') return null;

  if (duel.won) {
    return (
      <div className="vs-overlay verdict" role="dialog" aria-label="You win">
        <div className="vs-card win">
          <p className="vs-headline">You win!</p>
          <p className="vs-text">
            {outcome === 'forfeit'
              ? `${rival.name} left the duel. One duel point to you.`
              : `${duel.duel.winnerMs !== undefined ? `Solved in ${formatDuration(duel.duel.winnerMs)}. ` : ''}` +
                'One duel point to you.'}
          </p>
          <button className="vs-action" onClick={onDismiss}>
            Close
          </button>
        </div>
      </div>
    );
  }

  if (duel.lost) {
    const forfeited = outcome === 'forfeit';

    return (
      <div className="vs-overlay verdict" role="dialog" aria-label="You lose">
        <div className="vs-card lose">
          <p className="vs-headline">You lose</p>
          <p className="vs-text">
            {forfeited
              ? `You left the duel, so the point goes to ${rival.name}.`
              : `${rival.name} solved it first` +
                `${duel.duel.winnerMs !== undefined ? `, in ${formatDuration(duel.duel.winnerMs)}` : ''}. ` +
                'You can still finish the puzzle.'}
          </p>
          <div className="vs-actions">
            {!forfeited && (
              <button className="vs-action" onClick={onDismiss}>
                Keep playing
              </button>
            )}
            <button className={forfeited ? 'vs-action' : 'vs-action quiet'} onClick={onLeave}>
              Leave
            </button>
          </div>
        </div>
      </div>
    );
  }

  // declined, withdrawn or called off: nobody played, and there is nothing on the board to see
  const text =
    outcome === 'aborted'
      ? duel.duel.note ?? 'The duel was called off.'
      : outcome === 'declined'
        ? duel.duel.leftBy === me.id
          ? 'You declined the duel.'
          : `${rival.name} declined the duel.`
        : duel.duel.leftBy === me.id
          ? 'You withdrew the challenge.'
          : `${rival.name} withdrew the challenge.`;

  return (
    <div className="vs-overlay covering" role="dialog" aria-label="Duel off">
      <div className="vs-card">
        <p className="vs-headline">No duel</p>
        <p className="vs-text">{text}</p>
        <button className="vs-action" onClick={onLeave}>
          Back
        </button>
      </div>
    </div>
  );
}
