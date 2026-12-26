import { createContext, useContext } from 'react';
import type { Theme } from '@multisudoku/shared';

/**
 * What the page around the lab hands it: the one theme the page has, and where the links in the
 * top bar go.
 *
 * The lab is a page of its own under its development server and a screen of the player inside it,
 * and those two disagree about addresses — `#space` there, `#cube/space` here — and about who owns
 * the theme. A second `useTheme` inside the player would be a second copy of the preference, and the
 * player's would go stale the moment the lab's toggle was pressed.
 */
export interface Frame {
  theme: Theme;
  links: FrameLinks;
}

export interface FrameLinks {
  /** The planes view. */
  planes: string;
  /** The Space view. */
  space: string;
  /** The way out, where there is somewhere to go back to: the player's home screen. */
  home?: string;
}

export const FrameContext = createContext<Frame | null>(null);

export function useFrame(): Frame {
  const frame = useContext(FrameContext);
  if (!frame) throw new Error('The cube lab is rendered through CubeLab, which provides its frame');
  return frame;
}
