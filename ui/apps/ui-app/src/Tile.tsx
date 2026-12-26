/**
 * The tile every menu in the player is built from: a glyph on the left, a name on the right, on
 * glass washed with the colour of the part of the app it belongs to.
 *
 * The home screen made it, and the screens behind it use it too, so that going from a tile to the
 * list it opens is going from one tile to more of the same rather than to a different kind of
 * screen. One component rather than the same markup in five files, because the thing that went wrong
 * with the home screen was tiles that were each a little different from their neighbours.
 *
 * The colour is not a prop. A tile takes `--section` from whatever it sits in — a group on the home
 * screen, or the screen itself — which is what makes a whole screen of them one colour without each
 * being told.
 */

import { TickIcon } from './Icons';

export interface TileProps {
  /** The glyph, drawn at the badge's size whatever size it was given. */
  icon?: React.ReactNode;
  /**
   * The icon is a picture of something — a shape's figure — rather than a glyph, and is drawn on a
   * quieter badge: a figure in its own colours on a filled badge reads as a hole in it.
   */
  figure?: boolean;
  name: React.ReactNode;
  /**
   * One word to a line, as the home screen's names are. For short names, where it keeps a row of
   * tiles alike; a technique's name is a phrase, and one word to a line would make it a column.
   */
  stacked?: boolean;
  /** A line of state under the name. Not an explanation: the name has to do that on its own. */
  status?: React.ReactNode;
  /** A count on the glyph's corner, as an app's badge is; nothing is shown for zero. */
  count?: number;
  /** A tick at the far end, saying something is true of this one: a technique you know. */
  ticked?: boolean;
  /** What `ticked` says about it, for whoever wonders what the tick means. */
  tickTitle?: string;
  /**
   * The tile is a switch, and this is whether it is on. A switch always has its tick's slot, empty
   * while it is off: a screen of them is a checklist, and the ring is what says so before anything
   * is ticked — it also keeps the name from re-wrapping as the tick comes and goes.
   */
  pressed?: boolean;
  disabled?: boolean;
  title?: string;
  onClick: () => void;
  /** Anything else under the name, such as how far through something you are. */
  children?: React.ReactNode;
}

export function Tile({
  icon,
  figure = false,
  name,
  stacked = false,
  status,
  count = 0,
  ticked,
  tickTitle,
  pressed,
  disabled,
  title,
  onClick,
  children,
}: TileProps) {
  const tick = pressed ?? ticked ?? false;

  return (
    <button
      className="tile"
      aria-pressed={pressed}
      disabled={disabled}
      title={title}
      onClick={onClick}
    >
      {icon && (
        <span className={figure ? 'tile-icon picture' : 'tile-icon'}>
          {icon}
          {count > 0 && <span className="tile-count">{count}</span>}
        </span>
      )}
      <span className="tile-text">
        <span className={stacked ? 'tile-name stacked' : 'tile-name'}>{name}</span>
        {status && <span className="tile-status">{status}</span>}
        {children}
      </span>
      {(tick || pressed !== undefined) && (
        <span className={tick ? 'tile-tick on' : 'tile-tick'} title={tick ? tickTitle : undefined}>
          {tick && <TickIcon size={16} weight={3} />}
        </span>
      )}
    </button>
  );
}
