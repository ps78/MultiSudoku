import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from './App';
import './styles.css';

const root = document.getElementById('root');
if (!root) throw new Error('#root is missing from index.html');

createRoot(root).render(
  <StrictMode>
    <App />
  </StrictMode>,
);

/**
 * Registers the service worker, which is what makes this installable from a home screen.
 *
 * Production only, and deliberately. In development Vite serves modules it expects to be able to
 * replace on every save, and a worker caching them is a morning spent wondering why an edit had no
 * effect. `public/sw.js` is served as-is either way; this is what decides whether anything uses it.
 *
 * A failure here is not worth reporting to anybody: the app works without it, minus installing and
 * minus surviving a lost signal.
 */
if (import.meta.env.PROD && 'serviceWorker' in navigator) {
  window.addEventListener('load', () => {
    navigator.serviceWorker.register('/sw.js').catch(() => undefined);
  });
}
