import { useCallback, useEffect, useState } from 'react';

/**
 * The hash after `#`, without it — `""` for the front page, `"learn/x-wing"` for a technique.
 *
 * A hash rather than a path because these are static builds served from wherever the launcher
 * points them, with no server rewriting unknown paths back to index.html. A hash route survives a
 * reload and a copied link with nothing configured.
 */
export function useHashRoute(): string {
  const [route, setRoute] = useState(readRoute);

  useEffect(() => {
    const onChange = () => setRoute(readRoute());
    window.addEventListener('hashchange', onChange);
    return () => window.removeEventListener('hashchange', onChange);
  }, []);

  return route;
}

/**
 * The route split on `/`, with empty segments dropped. `"learn/x-wing"` gives
 * `["learn", "x-wing"]`.
 */
export function useRouteSegments(): string[] {
  const route = useHashRoute();
  return route.split('/').filter((segment) => segment.length > 0).map(decodeURIComponent);
}

/**
 * Goes to a route. Assigning the hash is what fires `hashchange`, so every listener updates
 * whether the navigation came from here or from the back button.
 */
export function navigate(route: string): void {
  const next = route.startsWith('#') ? route.slice(1) : route;
  if (readRoute() === trim(next)) return;
  window.location.hash = next;
}

/** A callback that navigates, for handing to a button. */
export function useNavigate(): (route: string) => void {
  return useCallback((route: string) => navigate(route), []);
}

function readRoute(): string {
  return trim(window.location.hash.replace(/^#/, ''));
}

function trim(route: string): string {
  return route.replace(/^\/+|\/+$/g, '');
}
