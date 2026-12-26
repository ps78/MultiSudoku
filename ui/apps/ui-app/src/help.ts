/**
 * How much help a solve had, said the two ways the app says it.
 *
 * Three kinds of help are recorded — hints, checks and filled-in marks — and all three are one
 * question: how much of this was done for you. Every place that shows a time shows them beside it,
 * because a time without them invites a comparison that is not fair. Here so that the board, the
 * history, the statistics and a leaderboard all phrase it the same way.
 */

/** What a solve's help is read off. The counts are optional because older rows do not have them. */
export interface Help {
  hintsUsed: number;
  checks?: number;
  marksFilled?: boolean;
  /**
   * Whether it was solved together with a friend. Not help, and costs nothing — both players are
   * filed the whole solve — but said wherever the help is, because a time two people made between
   * them read as one person's would invite the same unfair comparison the help is shown to stop.
   */
  collaborative?: boolean;
}

function plural(count: number, word: string): string {
  return `${count} ${word}${count === 1 ? '' : 's'}`;
}

/**
 * The help as a phrase, for a sentence: "no hints", "2 hints and 1 check", "no hints and the marks
 * filled in".
 *
 * The hints are always named, because "no hints" is the claim people are proud of; the checks and
 * the marks only when there were any — "solved with no hints, no checks and no fill" is a sentence
 * about things that did not happen, and the interesting half is the one that did.
 */
export function describeHelp(solve: Help): string {
  const parts = [solve.hintsUsed === 0 ? 'no hints' : plural(solve.hintsUsed, 'hint')];

  if ((solve.checks ?? 0) > 0) parts.push(plural(solve.checks!, 'check'));
  if (solve.marksFilled) parts.push('the marks filled in');

  return parts.length === 1
    ? parts[0]!
    : `${parts.slice(0, -1).join(', ')} and ${parts.at(-1)!}`;
}

/**
 * The help as the tail of a list row: " · 2 hints · 1 check · marks filled", or nothing at all for
 * a solve that had none — a row of an unaided solve says only its time. A solve made together says
 * so at the end, " · together", whatever help it had.
 */
export function describeHelpShort(solve: Help): string {
  let text = '';

  if (solve.hintsUsed > 0) text += ` · ${plural(solve.hintsUsed, 'hint')}`;
  if ((solve.checks ?? 0) > 0) text += ` · ${plural(solve.checks!, 'check')}`;
  if (solve.marksFilled) text += ' · marks filled';
  if (solve.collaborative) text += ' · together';

  return text;
}

/** Whether a solve had no help of any kind. */
export function unaided(solve: Help): boolean {
  return solve.hintsUsed === 0 && (solve.checks ?? 0) === 0 && !solve.marksFilled;
}
