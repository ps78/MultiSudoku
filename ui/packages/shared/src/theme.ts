import { useCallback, useEffect, useState } from 'react';

/** What the user asked for. `system` defers to the browser. */
export type ThemePreference = 'system' | 'light' | 'dark';

/** What is actually on screen. */
export type ResolvedTheme = 'light' | 'dark';

export const THEME_STORAGE_KEY = 'multisudoku:theme';

/** What the toggle button moves to next. */
const NEXT_PREFERENCE: Record<ThemePreference, ThemePreference> = {
  system: 'light',
  light: 'dark',
  dark: 'system',
};

/**
 * The stored preference, defaulting to `system`.
 *
 * localStorage throws outright in some privacy configurations rather than returning null, so every
 * access is guarded.
 */
export function readThemePreference(): ThemePreference {
  try {
    const stored = localStorage.getItem(THEME_STORAGE_KEY);
    if (stored === 'light' || stored === 'dark' || stored === 'system') return stored;
  } catch {
    /* storage unavailable */
  }
  return 'system';
}

function storeThemePreference(preference: ThemePreference): void {
  try {
    localStorage.setItem(THEME_STORAGE_KEY, preference);
  } catch {
    /* storage unavailable; the choice lasts for this page only */
  }
}

/**
 * Turns a preference into the theme to render.
 *
 * Note the query: it asks whether the system wants **light**, not whether it wants dark. Those are
 * not opposites — a system that expresses no preference at all matches neither — so testing for
 * light makes dark the fallback. Dark is what this app defaults to; light is only used when it is
 * actually asked for.
 */
export function resolveTheme(preference: ThemePreference): ResolvedTheme {
  if (preference !== 'system') return preference;
  if (typeof window === 'undefined' || !window.matchMedia) return 'dark';
  return window.matchMedia('(prefers-color-scheme: light)').matches ? 'light' : 'dark';
}

/**
 * Puts the theme on the document. The stylesheets key off `data-theme` on the root element.
 */
export function applyTheme(resolved: ResolvedTheme): void {
  document.documentElement.setAttribute('data-theme', resolved);
}

export interface Theme {
  preference: ThemePreference;
  resolved: ResolvedTheme;
  setPreference: (preference: ThemePreference) => void;
  /** Advance to the next preference: system → light → dark → system. */
  cycle: () => void;
}

/**
 * Owns the theme for an app.
 *
 * A small inline script in index.html has already set `data-theme` before first paint, so this
 * hook is not what avoids a flash of the wrong theme — it keeps the attribute in step once the app
 * is running, and follows the system while the preference is `system`.
 */
export function useTheme(): Theme {
  const [preference, setPreferenceState] = useState<ThemePreference>(readThemePreference);
  const [resolved, setResolved] = useState<ResolvedTheme>(() => resolveTheme(readThemePreference()));

  useEffect(() => {
    const next = resolveTheme(preference);
    setResolved(next);
    applyTheme(next);
  }, [preference]);

  // react to the user changing their OS setting while the app is open
  useEffect(() => {
    if (preference !== 'system' || typeof window === 'undefined' || !window.matchMedia) return;

    const query = window.matchMedia('(prefers-color-scheme: light)');
    const onChange = () => {
      const next = resolveTheme('system');
      setResolved(next);
      applyTheme(next);
    };

    query.addEventListener('change', onChange);
    return () => query.removeEventListener('change', onChange);
  }, [preference]);

  const setPreference = useCallback((next: ThemePreference) => {
    storeThemePreference(next);
    setPreferenceState(next);
  }, []);

  const cycle = useCallback(() => {
    setPreferenceState((current) => {
      const next = NEXT_PREFERENCE[current];
      storeThemePreference(next);
      return next;
    });
  }, []);

  return { preference, resolved, setPreference, cycle };
}
