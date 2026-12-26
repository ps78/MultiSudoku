import { useCallback, useEffect, useState } from 'react';
import { setSoundEnabled } from './sound';

/**
 * How the player wants the board to behave, as opposed to how it looks.
 *
 * The picture and the theme live in `background.ts` and `theme.ts` and are stamped onto the
 * document before first paint, because getting those wrong is visible. Nothing here is: these are
 * answers the board consults while it is being played, so they are read when the app starts and
 * written when somebody changes their mind, with no inline script to keep in step.
 *
 * `localStorage` throws outright in some privacy configurations rather than returning null, so
 * every access is guarded — the same shape the other two preferences use, and for the same reason:
 * a browser that cannot remember a setting must still be able to play a puzzle.
 */

/**
 * Where the auto-clear choice is kept. It still says `notes`, from when the game called marks that:
 * renaming the key would quietly forget every choice already made.
 */
export const AUTO_CLEAR_MARKS_STORAGE_KEY = 'multisudoku:auto-clear-notes';

/**
 * On for a browser that has never been told.
 *
 * It used to be off, on the argument that a player's marks are their own reasoning and the board
 * had no business editing them unasked. In practice a mark left standing beside a placed value is
 * bookkeeping nobody wanted to do by hand, and leaving it to be found was the more common
 * annoyance. What makes the default safe is that the clearing is part of the move: one press of
 * Undo takes back the value and every mark it rubbed out. Anybody who keeps their marks the long
 * way round is one switch away from it — and a stored `off` is kept, so nobody who already said no
 * is overruled.
 */
export const AUTO_CLEAR_MARKS_DEFAULT = true;

/** The stored choice, or the default when there is none or storage cannot be read. */
export function readAutoClearMarks(): boolean {
  return readSwitch(AUTO_CLEAR_MARKS_STORAGE_KEY, AUTO_CLEAR_MARKS_DEFAULT);
}

/** Remembers the choice. A failure here costs the next page load, not this one. */
export function storeAutoClearMarks(on: boolean): void {
  storeSwitch(AUTO_CLEAR_MARKS_STORAGE_KEY, on);
}

/** An on-or-off answer as it is kept: `on`, `off`, or nothing yet, which means the default. */
function readSwitch(key: string, fallback: boolean): boolean {
  try {
    const stored = localStorage.getItem(key);
    if (stored === 'on') return true;
    if (stored === 'off') return false;
  } catch {
    /* storage unavailable */
  }

  return fallback;
}

function storeSwitch(key: string, on: boolean): void {
  try {
    localStorage.setItem(key, on ? 'on' : 'off');
  } catch {
    /* storage unavailable; the choice lasts for this page only */
  }
}

/** A preference and the one thing that can be done to it, shaped the way `useTheme` is. */
export interface Toggle {
  on: boolean;
  set: (on: boolean) => void;
}

/**
 * Owns the auto-clear preference for the app.
 *
 * Held above both the board and the settings screen rather than read in each, for the reason every
 * other piece of shared state here is: the screen that changes it and the screen that obeys it are
 * two different components, and a second copy read out of storage would be a setting that only
 * takes effect after a reload.
 */
export function useAutoClearMarks(): Toggle {
  const [on, setOn] = useState(readAutoClearMarks);

  const set = useCallback((next: boolean) => {
    storeAutoClearMarks(next);
    setOn(next);
  }, []);

  return { on, set };
}

// ---- sound effects ------------------------------------------------------------------------------

export const SOUND_EFFECTS_STORAGE_KEY = 'multisudoku:sound-effects';

/**
 * On for a browser that has never been told.
 *
 * The sounds are quiet enough to leave on, a player who would rather have silence is one switch
 * away from it, and one who never found the switch would never have known the app had anything to
 * say.
 */
export const SOUND_EFFECTS_DEFAULT = true;

export function readSoundEffects(): boolean {
  return readSwitch(SOUND_EFFECTS_STORAGE_KEY, SOUND_EFFECTS_DEFAULT);
}

export function storeSoundEffects(on: boolean): void {
  storeSwitch(SOUND_EFFECTS_STORAGE_KEY, on);
}

/**
 * Owns the sound setting for the app, and tells `sound.ts` about it.
 *
 * The sounds are played from places no React state reaches — a listener on the document, a canvas
 * animation — so that module keeps a copy of its own. It is told in an effect, and told at once when
 * the setting changes as well: the switch that turns sound on wants to be heard doing it, in the
 * same click.
 */
export function useSoundEffects(): Toggle {
  const [on, setOn] = useState(readSoundEffects);

  useEffect(() => setSoundEnabled(on), [on]);

  const set = useCallback((next: boolean) => {
    storeSoundEffects(next);
    setSoundEnabled(next);
    setOn(next);
  }, []);

  return { on, set };
}

// ---- the techniques a player knows --------------------------------------------------------------

export const KNOWN_TECHNIQUES_STORAGE_KEY = 'multisudoku:known-techniques';

/**
 * The techniques this player says they can use, by **name**.
 *
 * Names rather than slugs, which is the opposite of the usual rule here — a slug is the stable id
 * and a name is not safe to link to. The reason is what this set gets compared against:
 * `Rating.strategyCounts`, which the store keys by technique name because that is what the solve
 * path recorded. Keeping slugs would mean translating every stored rating through the catalogue to
 * ask a question the rating already answers in plain words, and would be no more robust: a rating
 * written before a technique was renamed carries the old name either way.
 *
 * So a rename costs a tick. The box comes up empty, the puzzles that need it stop being flagged,
 * and re-ticking it puts everything back — which is the safe direction to fail in, since the whole
 * point of the mark is a promise that the puzzle is within reach.
 */
export function readKnownTechniques(): Set<string> {
  try {
    const stored = localStorage.getItem(KNOWN_TECHNIQUES_STORAGE_KEY);
    const parsed: unknown = stored ? JSON.parse(stored) : null;

    if (Array.isArray(parsed)) {
      return new Set(parsed.filter((name): name is string => typeof name === 'string'));
    }
  } catch {
    /* unreadable or unavailable storage is the same as "nothing ticked yet" */
  }

  return new Set();
}

/** Remembers the ticks. A failure here costs the next page load, not this one. */
export function storeKnownTechniques(names: ReadonlySet<string>): void {
  try {
    localStorage.setItem(KNOWN_TECHNIQUES_STORAGE_KEY, JSON.stringify([...names]));
  } catch {
    /* storage unavailable; the choice lasts for this page only */
  }
}

/** A set of names and the two ways it changes: one row, or a whole level at once. */
export interface KnownTechniques {
  names: ReadonlySet<string>;
  /** Ticks or unticks one technique. */
  set: (name: string, known: boolean) => void;
  /** The same for a whole group, which is what the button beside a level heading does. */
  setMany: (names: readonly string[], known: boolean) => void;
}

/**
 * Owns the set for the app.
 *
 * Above both the screen that edits it and the board that reads it, for the reason every other
 * shared preference here is held above both: a copy read straight out of storage on the board
 * would be a setting that only took effect after a reload.
 */
export function useKnownTechniques(): KnownTechniques {
  const [names, setNames] = useState<ReadonlySet<string>>(readKnownTechniques);

  const change = useCallback((apply: (next: Set<string>) => void) => {
    setNames((current) => {
      const next = new Set(current);
      apply(next);
      storeKnownTechniques(next);

      return next;
    });
  }, []);

  const set = useCallback(
    (name: string, known: boolean) => change((next) => (known ? next.add(name) : next.delete(name))),
    [change],
  );

  const setMany = useCallback(
    (changing: readonly string[], known: boolean) =>
      change((next) => {
        for (const name of changing) if (known) next.add(name); else next.delete(name);
      }),
    [change],
  );

  return { names, set, setMany };
}
