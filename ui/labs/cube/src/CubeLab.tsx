import { useEffect, useRef } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { App } from './App';
import { FrameContext, type Frame } from './frame';
import { Space } from './space/Space';
import css from './styles.css?inline';

export type { Frame, FrameLinks } from './frame';

export type CubeView = 'planes' | 'space';

export interface CubeLabProps extends Frame {
  view: CubeView;
}

/**
 * The lab, wherever it is shown: its own page under its development server, and a screen of the
 * player. Both mount it through here, so the two cannot drift apart.
 *
 * **It lives in a shadow root**, because it shares a page with the player and the two stylesheets
 * were each written to own one. Both style `button` and `*`, both define `--bg`, `--text` and the
 * symbol palette on the root, and fifteen class names are in both — `.board`, `.pad`, `.legend`,
 * `.bar` among them. Inside a shadow root neither reaches the other, in either direction and for
 * whatever either stylesheet grows next. It also keeps the player's thousand selectors from being
 * matched against the lab's thousands of cells.
 *
 * **And in a React root of its own**, so that it runs without StrictMode in development, which is
 * the lab's own rule (see main.tsx): it doubles the cost of every move on a board of a thousand
 * cells. Taking it down waits a tick, because StrictMode unmounts and remounts this component at
 * once in development, and because a root cannot be unmounted while React is still committing.
 *
 * Two things follow for anything inside. A listener on the window sees this element as the target
 * of a key pressed anywhere in the lab — `composedPath()[0]` is where it was pressed. And the
 * stylesheet's tokens are on `:host`, not on the document's root, so a colour is read with
 * `getComputedStyle` on an element inside.
 */
export function CubeLab({ view, theme, links }: CubeLabProps) {
  const host = useRef<HTMLDivElement>(null);
  const lab = useRef<Mounted | null>(null);

  useEffect(() => {
    let mounted = lab.current;
    if (mounted) {
      window.clearTimeout(mounted.leaving);
    } else {
      const shadow = host.current!.shadowRoot ?? host.current!.attachShadow({ mode: 'open' });
      const style = document.createElement('style');
      style.textContent = stylesheet;
      const container = document.createElement('div');
      shadow.append(style, container);
      styles.add(style);
      mounted = lab.current = { root: createRoot(container), nodes: [style, container] };
    }

    const leaving = mounted;
    return () => {
      leaving.leaving = window.setTimeout(() => {
        leaving.root.unmount();
        for (const node of leaving.nodes) node.remove();
        styles.delete(leaving.nodes[0]);
        if (lab.current === leaving) lab.current = null;
      });
    };
  }, []);

  // Rendered again only when something it shows has changed, not whenever the page around it
  // renders: the player renders on every poll for invitations, and the lab is a thousand cells.
  const { preference, resolved, setPreference, cycle } = theme;
  const { planes, space, home } = links;
  useEffect(() => {
    const frame: Frame = { theme: { preference, resolved, setPreference, cycle }, links: { planes, space, home } };
    lab.current?.root.render(<FrameContext value={frame}>{view === 'space' ? <Space /> : <App />}</FrameContext>);
  }, [view, preference, resolved, setPreference, cycle, planes, space, home]);

  return <div ref={host} className="cube-lab" data-theme={resolved} />;
}

interface Mounted {
  root: Root;
  /** The stylesheet and the container, in that order. */
  nodes: [HTMLStyleElement, HTMLDivElement];
  leaving?: number;
}

// The stylesheet as text, and every copy of it on the page, so that an edit reaches the lab without
// a reload while the development server is running.
let stylesheet = css;
const styles = new Set<HTMLStyleElement>();
if (import.meta.hot) {
  import.meta.hot.accept('./styles.css?inline', (next) => {
    if (!next) return;
    stylesheet = next.default as string;
    for (const style of styles) style.textContent = stylesheet;
  });
}
