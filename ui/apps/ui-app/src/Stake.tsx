import { describeHelp, type Help } from './help';
import { pointsOf, starsOf, type Scored, type Shape } from './standings';

interface StakeProps {
  /** The help the solve has had: the attempt being played so far, or the solve on record. */
  solve: Scored;
  /** The shape the puzzle is on, which is a third of what a point is made of. */
  shape: Shape;
  /**
   * Whether `solve` is the one already on record — just filed, being looked back on, or played
   * again — rather than the attempt in front of the player.
   */
  settled: boolean;
}

/**
 * What finishing the open board is worth on the central leaderboard: its stars and its points, on
 * the line above the board.
 *
 * While a puzzle is being played it is what finishing it *now* would be worth — the most still on
 * offer, since help can only be had, never given back. It drops by a star the moment a hint or a
 * check is had rather than at the end, which is the point of showing it: the price of the help is
 * seen when it is paid. Once the puzzle is on record it says what the record is worth instead, and
 * that is the first solve's, because a puzzle solved again changes nothing on the leaderboard.
 *
 * The figure is {@link pointsOf}'s, so this cannot promise a number the standings would not then
 * add up to.
 */
export function Stake({ solve, shape, settled }: StakeProps) {
  const stars = starsOf(solve);
  const points = pointsOf(solve, shape);
  const worth = `${points} ${points === 1 ? 'point' : 'points'}`;

  const title = settled
    ? `${worth} on record for this puzzle: ${stars} of 3 stars, with ${describeHelp(solve)}. ` +
      'The first solve is the one that counts — finishing it again changes nothing.'
    : `Finish now for ${worth}: ${starsSoFar(solve)}. Checking costs a star and hints cost another, ` +
      'however many of each; filling in the marks costs nothing. Points are stars × difficulty × ' +
      'shape.';

  return (
    <span
      className={settled ? 'tag stake settled' : 'tag stake'}
      role="img"
      aria-label={settled ? `${worth} on record, ${stars} of 3 stars` : `Finish now for ${worth}, ${stars} of 3 stars`}
      title={title}
    >
      <span className="stars" aria-hidden="true">
        {[1, 2, 3].map((star) => (
          <span key={star} className={star <= stars ? 'star' : 'star off'}>
            {star <= stars ? '★' : '☆'}
          </span>
        ))}
      </span>
      {/* no unit: the stars in front of it say what it is, and on a phone the line has no room */}
      {points}
    </span>
  );
}

/** The stars still on offer, and what took the others: "2 of 3 stars, one lost to checking". */
function starsSoFar(solve: Help): string {
  const lost: string[] = [];
  if ((solve.checks ?? 0) > 0) lost.push('checking');
  if (solve.hintsUsed > 0) lost.push('hints');

  if (lost.length === 0) return 'all three stars, so far';

  return lost.length === 1
    ? `2 of 3 stars, one lost to ${lost[0]}`
    : `1 of 3 stars, one lost to ${lost[0]} and one to ${lost[1]}`;
}
