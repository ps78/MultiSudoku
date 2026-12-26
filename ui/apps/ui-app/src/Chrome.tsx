import { useEffect, useRef, useState } from 'react';
import { HostTag, navigate, type RatingLabel } from '@multisudoku/shared';
import {
  BackIcon,
  ChevronIcon,
  FriendsIcon,
  MenuIcon,
  PersonIcon,
  SettingsIcon,
  StatsIcon,
} from './Icons';

/**
 * The bar across the top of every screen, and the menu behind its one right-hand button.
 *
 * Every screen wears the same bar so that the way back and the way to everything else are in the
 * same two places throughout. What used to be here instead — a theme toggle repeated in five
 * headers, a "Techniques" link in one of them — is either in Settings now or is a tile on the home
 * screen, which is what freed the right-hand end for the menu.
 *
 * The board screen is the exception and does not use this: its bar carries the clock, the count and
 * the colour toggle, which are about the puzzle in front of you rather than about the app.
 */

interface AppBarProps {
  title: string;
  /**
   * Where the back button goes, as a route. Omitted on the home screen, which is where back would
   * go. `''` is the home screen and is a perfectly good value.
   */
  back?: string;
  /** What the back button says it is going to, for a screen reader. */
  backLabel?: string;
  /** Who is playing, shown as the first entry of the menu. */
  playerName: string;
  /** Extra controls, placed before the menu button. */
  children?: React.ReactNode;
}

export function AppBar({ title, back, backLabel = 'Back', playerName, children }: AppBarProps) {
  const [open, setOpen] = useState(false);

  return (
    <header className="bar appbar">
      {back !== undefined && (
        <button className="icon ghost" aria-label={backLabel} onClick={() => navigate(back)}>
          <BackIcon size={20} />
        </button>
      )}
      <span className="title">{title}</span>
      <HostTag />
      {children}
      <button
        className="icon ghost"
        aria-label="Menu"
        aria-haspopup="dialog"
        aria-expanded={open}
        onClick={() => setOpen(true)}
      >
        <MenuIcon size={22} />
      </button>

      <Menu open={open} playerName={playerName} onClose={() => setOpen(false)} />
    </header>
  );
}

interface MenuProps {
  open: boolean;
  playerName: string;
  onClose: () => void;
}

/**
 * Settings, statistics, friends, and who is playing.
 *
 * A modal `dialog` opened with `showModal`, which is what gets the backdrop, the focus trap and Esc
 * without three of them being written here — the same reasoning the app has used for a dialog since
 * "Surprise me" first asked a question. It is styled as a sheet hanging off the top-right corner
 * rather than centred, so that it reads as belonging to the button that opened it.
 *
 * Esc closes a modal dialog without telling React, so the flag can be true while the dialog is
 * shut — and then pressing the button again is not a change and nothing reopens. Two things stop
 * that: a native `close` listener, and an open path that looks at the dialog rather than trusting
 * the flag. Both, because the event is not dispatched at all in some environments, which is exactly
 * where this class of bug was found before.
 */
function Menu({ open, playerName, onClose }: MenuProps) {
  const ref = useRef<HTMLDialogElement>(null);

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;

    if (open && !dialog.open) dialog.showModal();
    if (!open && dialog.open) dialog.close();
  }, [open]);

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;

    const closed = () => onClose();
    dialog.addEventListener('close', closed);

    return () => dialog.removeEventListener('close', closed);
  }, [onClose]);

  const go = (route: string) => {
    onClose();
    navigate(route);
  };

  return (
    <dialog ref={ref} className="menu-sheet" aria-label="Menu">
      <ul className="sheet-list">
        <li>
          <button autoFocus onClick={() => go('account')}>
            <PersonIcon size={20} />
            <span className="sheet-text">
              <span className="sheet-name">{playerName}</span>
              <span className="sheet-blurb">Who is playing</span>
            </span>
            <ChevronIcon size={18} />
          </button>
        </li>
        <li>
          <button onClick={() => go('friends')}>
            <FriendsIcon size={20} />
            <span className="sheet-text">
              <span className="sheet-name">Friends</span>
              <span className="sheet-blurb">Who sees your solves, and whose you see</span>
            </span>
            <ChevronIcon size={18} />
          </button>
        </li>
        <li>
          <button onClick={() => go('stats')}>
            <StatsIcon size={20} />
            <span className="sheet-text">
              <span className="sheet-name">Statistics</span>
              <span className="sheet-blurb">What you have solved</span>
            </span>
            <ChevronIcon size={18} />
          </button>
        </li>
        <li>
          <button onClick={() => go('settings')}>
            <SettingsIcon size={20} />
            <span className="sheet-text">
              <span className="sheet-name">Settings</span>
              <span className="sheet-blurb">Background and theme</span>
            </span>
            <ChevronIcon size={18} />
          </button>
        </li>
      </ul>
      <button className="dismiss" onClick={onClose}>
        Close
      </button>
    </dialog>
  );
}

/**
 * A puzzle's difficulty, as the one span every list shows it in.
 *
 * Here rather than in each list because there are three of them — games in progress, history, and
 * the statistics page's recent solves — and the three cases a rating can be in are easy to get
 * subtly different: measured by this build, measured by an older catalogue, or merely claimed by
 * the corpus a puzzle came from. {@link describeRating} decides which of those it is; this decides
 * what it looks like, and nothing else needs to know.
 */
export function RatingTag({ label }: { label: RatingLabel | null }) {
  if (!label) return null;

  return (
    <span
      className={label.claimed ? 'tag claimed' : label.stale ? 'tag stale' : 'tag'}
      title={label.title}
    >
      {label.text}
    </span>
  );
}
