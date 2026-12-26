/**
 * The picture behind the app, and which one of them it is.
 *
 * Owned exactly the way the theme is owned: a preference in `localStorage`, applied to the root
 * element as a custom property, and stamped there by a small inline script in `index.html` before
 * first paint so the home screen never appears on a blank ground and then jumps. Keep that script
 * in step with {@link applyBackground} — the two write the same property for the same reason the
 * theme's two copies do.
 *
 * A property rather than a class, because the stylesheet does the rest: one fixed layer draws
 * `--app-image` and a scrim over it whose opacity is the theme's business, not this module's. The
 * images therefore need no dark and light variants, and turning the picture off is `none` rather
 * than a second code path.
 *
 * The files are built by `scripts/make-backgrounds.py` from the originals in `Resources/images`.
 * Their names are the ids stored here, which is why they are named for what the picture looks like:
 * renaming one invalidates whatever is in somebody's browser, and the fallback below is what
 * catches that.
 */

export const BACKGROUND_STORAGE_KEY = 'multisudoku:background';

export interface Background {
  /** What is stored, and the file's name. */
  id: string;
  name: string;
  /** Absolute url of the image, or null for the plain ground. */
  url: string | null;
}

/**
 * What Settings offers, in the order it offers them.
 *
 * "None" is first and is a real answer rather than a way of saying the feature is off: the app was
 * built on flat panels and still reads perfectly well on them, and a picture behind a 16x16 board
 * is a matter of taste that somebody is entitled to disagree with.
 */
export const BACKGROUNDS: Background[] = [
  { id: 'none', name: 'None', url: null },
  { id: 'pastel', name: 'Pastel', url: '/backgrounds/pastel.webp' },
  { id: 'violet', name: 'Violet', url: '/backgrounds/violet.webp' },
  { id: 'rose', name: 'Rose', url: '/backgrounds/rose.webp' },
  { id: 'midnight', name: 'Midnight', url: '/backgrounds/midnight.webp' },
  { id: 'neon', name: 'Neon', url: '/backgrounds/neon.webp' },
  { id: 'magenta', name: 'Magenta', url: '/backgrounds/magenta.webp' },
  { id: 'crimson', name: 'Crimson', url: '/backgrounds/crimson.webp' },
];

/** What a browser that has never been told shows. */
export const DEFAULT_BACKGROUND = 'pastel';

/** The stored choice, falling back to the default for anything this build does not recognise. */
export function readBackground(): string {
  try {
    const stored = localStorage.getItem(BACKGROUND_STORAGE_KEY);
    if (stored && BACKGROUNDS.some((background) => background.id === stored)) return stored;
  } catch {
    /* storage unavailable */
  }

  return DEFAULT_BACKGROUND;
}

/** The chosen background, or the default one when the id names nothing. */
export function backgroundOf(id: string): Background {
  return BACKGROUNDS.find((background) => background.id === id) ?? BACKGROUNDS[1]!;
}

/**
 * Puts a background on the document.
 *
 * `--app-image` is what the stylesheet's fixed layer draws, and `data-background` is there so that
 * "none" can turn the scrim off as well as the picture — a scrim over nothing is a flat wash of
 * colour over the panel, which is not what "no background" should look like.
 */
export function applyBackground(id: string): void {
  const background = backgroundOf(id);

  document.documentElement.style.setProperty(
    '--app-image',
    background.url ? `url("${background.url}")` : 'none',
  );
  document.documentElement.setAttribute('data-background', background.id);
}

/** Remembers the choice. A failure here costs the next page load, not this one. */
export function storeBackground(id: string): void {
  try {
    localStorage.setItem(BACKGROUND_STORAGE_KEY, id);
  } catch {
    /* storage unavailable; the choice lasts for this page only */
  }
}
