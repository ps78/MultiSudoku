import { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { useTheme } from '@multisudoku/shared';
import { CubeLab, type CubeView, type FrameLinks } from './CubeLab';

const root = document.getElementById('root');
if (!root) throw new Error('#root is missing from index.html');

/**
 * The lab as a page of its own, which is how it is worked on: two views of the cube, the planes
 * view at the bare address and the Space view — the key-move cube in 3D, one colour at a time — at
 * `#space`. Each keeps its own game. The player shows the same thing at `#cube` and `#cube/space`.
 */
const LINKS: FrameLinks = { planes: '#', space: '#space' };

function viewOf(hash: string): CubeView {
  return hash === '#space' ? 'space' : 'planes';
}

function Standalone() {
  const theme = useTheme();
  const [view, setView] = useState(() => viewOf(location.hash));
  useEffect(() => {
    const onHash = () => setView(viewOf(location.hash));
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);
  return <CubeLab view={view} theme={theme} links={LINKS} />;
}

// No StrictMode. Under a development server it renders every component twice to catch impure
// renders — which doubled the cost of every move on a board of a thousand cells and was a good part
// of the lag a playtest reported. The apps keep it, and CubeLab gives the lab a root of its own so
// that it runs without it inside the player too.
createRoot(root).render(<Standalone />);
