import { valueAt } from './layout';
import type { Puzzle, Rating } from './types';

/**
 * What to call a puzzle on screen, and when.
 *
 * A puzzle's id is the first 16 characters of its content hash. That is the right identity — it
 * survives a re-import and two corpora carrying the same grid — and it is unreadable: a library of
 * one's own is a list of hex strings. A label is what a person calls it, and it wins wherever the
 * id would otherwise be shown.
 */

/** A puzzle as far as naming it is concerned: a listing row and an opened puzzle both qualify. */
export interface Labelled {
  id: string;
  label?: string;
}

/**
 * The puzzle's label, or what stands in for it.
 *
 * @param whenUnlabelled What to show when there is no label. The id when omitted, which is the
 *   builder's case; the player passes the corpus name, because that is what it showed before labels
 *   existed and dropping back to a hash there would be a step backwards. Either way the label wins,
 *   which is the one rule worth having in a single place.
 */
export function puzzleTitle(puzzle: Labelled, whenUnlabelled?: string | null): string {
  return puzzle.label?.trim() || whenUnlabelled?.trim() || puzzle.id;
}

/** Whether a puzzle has a name somebody gave it, as opposed to a stand-in. */
export function isLabelled(puzzle: Labelled): boolean {
  return (puzzle.label ?? '').trim().length > 0;
}

/**
 * When a puzzle entered the store, as a short local date.
 *
 * Date only: the time a row was written is not something anyone is comparing to the minute, and a
 * full timestamp in a listing row is width spent on precision nobody asked for. The full value is
 * in the tooltip, via {@link createdTitle}.
 */
export function createdOn(iso?: string): string {
  if (!iso) return '';

  const when = new Date(iso);

  return Number.isNaN(when.getTime()) ? '' : when.toLocaleDateString();
}

/** The same moment in full, for a tooltip. Empty when nothing was recorded. */
export function createdTitle(iso?: string): string {
  if (!iso) return '';

  const when = new Date(iso);

  return Number.isNaN(when.getTime()) ? '' : `Added ${when.toLocaleString()}`;
}

/**
 * A puzzle rebuilt from its clues, for the two places that have the grid but not the row it came
 * from: a game in progress, which lives in this browser, and a finished puzzle whose copy is kept
 * beside the solve because the corpus no longer has it.
 *
 * Which cells are clues is derived rather than carried, because it is derivable — a clue is a cell
 * with a symbol in it before anybody has played — and a second list that could disagree with the
 * first is a way for a board to draw somebody's own entry as uneditable.
 *
 * What cannot be rebuilt is the candidates the server works out per cell, and nothing needs them:
 * Check and Hint are asked of the geometry and the value string, so a board put back together here
 * behaves like one that was fetched.
 */
export function puzzleFromClues(clues: {
  geometryId: string;
  values: string;
  name: string;
  id?: string;
  label?: string;
  rating?: Rating;
  sourceDifficulty?: string;
}): Puzzle {
  const givens: number[] = [];

  for (let i = 0; i < clues.values.length; i++) {
    if (valueAt(clues.values, i) !== null) givens.push(i);
  }

  return {
    id: clues.id,
    geometryId: clues.geometryId,
    name: clues.name,
    label: clues.label,
    values: clues.values,
    state: 'Open',
    givens,
    rating: clues.rating,
    sourceDifficulty: clues.sourceDifficulty,
  };
}
