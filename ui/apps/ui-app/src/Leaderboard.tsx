import { useEffect, useRef } from 'react';
import { api, formatDuration, useAsync } from '@multisudoku/shared';
import { describeHelpShort } from './help';

interface LeaderboardProps {
  puzzleId: string;
  /** Who is reading it, so their own row can say "You". */
  playerId: string;
  onClose: () => void;
}

/**
 * How one puzzle has gone for the reader and their friends, quickest first solve first.
 *
 * **First solves only**, because that is what a record is: a second run at a grid somebody already
 * knows is quicker for reasons that say nothing about them, so it is counted and never ranked.
 * Ties go to whoever needed fewer hints, then fewer checks. Filled-in marks are not weighed against
 * either — they are said beside the time, which is where a reader comparing two rows needs them.
 *
 * Only the circle: the server answers with the reader and their friends, never a stranger. A board
 * with nobody else on it says how to change that rather than looking like a race with one runner.
 *
 * A modal `dialog`, the same material and the same mechanics as the menu — the board stays exactly as
 * it was underneath, which matters when it is being looked at mid-evening.
 */
export function Leaderboard({ puzzleId, playerId, onClose }: LeaderboardProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const board = useAsync(() => api.getLeaderboard(puzzleId), [puzzleId]);

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;

    // showModal is what gives the backdrop, the focus trap and Esc; an environment without it — a
    // test's, say — still gets the sheet, just not the trap
    if (!dialog.open) {
      if (typeof dialog.showModal === 'function') dialog.showModal();
      else dialog.setAttribute('open', '');
    }

    const closed = () => onClose();
    dialog.addEventListener('close', closed);

    return () => dialog.removeEventListener('close', closed);
  }, [onClose]);

  const rows = board.data?.results ?? [];
  const alone = rows.length > 0 && rows.every((row) => row.playerId === playerId);

  return (
    <dialog ref={ref} className="menu-sheet leaderboard-sheet" aria-label="Leaderboard">
      <h2 className="sheet-title">Leaderboard</h2>

      {board.loading && <p className="muted pad-in">Loading…</p>}
      {board.error && <p className="banner error">{board.error}</p>}

      {!board.loading && !board.error && rows.length === 0 && (
        <p className="muted pad-in">Nobody you can see has finished this one yet.</p>
      )}

      {rows.length > 0 && (
        <ol className="standings">
          {rows.map((row, index) => {
            const mine = row.playerId === playerId;

            return (
              <li key={row.playerId} className={mine ? 'mine' : undefined}>
                <span className="standing-rank">{index + 1}</span>
                <span className="standing-text">
                  <span className="standing-name">{mine ? 'You' : row.playerName ?? row.playerId}</span>
                  <span className="standing-help">
                    {describeHelpShort(row).replace(/^ · /, '') || 'no help'}
                  </span>
                </span>
                <span className="standing-time">{formatDuration(row.elapsedMs)}</span>
              </li>
            );
          })}
        </ol>
      )}

      {alone && (
        <p className="note">
          None of your friends has finished this one yet. Friends are added from the menu, and see
          your solves as you see theirs.
        </p>
      )}

      <button className="dismiss" onClick={onClose}>
        Close
      </button>
    </dialog>
  );
}
