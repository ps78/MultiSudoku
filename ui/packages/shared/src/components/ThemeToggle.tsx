import type { ResolvedTheme, ThemePreference } from '../theme';

const FACES: Record<ThemePreference, { icon: string; name: string }> = {
  system: { icon: '◐', name: 'Follow system' },
  light: { icon: '☀', name: 'Light' },
  dark: { icon: '☾', name: 'Dark' },
};

export interface ThemeToggleProps {
  preference: ThemePreference;
  resolved: ResolvedTheme;
  onCycle: () => void;
  className?: string;
}

/**
 * Cycles the theme: follow system → light → dark → follow system.
 *
 * Three states rather than two, because a plain light/dark switch has no way back to "whatever the
 * system says" once it has been touched. The button shows the *preference*, and its tooltip says
 * which theme that currently resolves to — the two differ only in system mode, which is exactly
 * when it is worth spelling out.
 */
export function ThemeToggle({ preference, resolved, onCycle, className }: ThemeToggleProps) {
  const face = FACES[preference];
  const detail = preference === 'system' ? ` (currently ${resolved})` : '';

  return (
    <button
      type="button"
      className={className ?? 'theme-toggle'}
      onClick={onCycle}
      title={`Theme: ${face.name}${detail}. Click to change.`}
      aria-label={`Theme: ${face.name}${detail}. Click to change.`}
    >
      <span aria-hidden="true">{face.icon}</span>
    </button>
  );
}
