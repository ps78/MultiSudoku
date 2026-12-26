import { describe, expect, it } from 'vitest';

import { MAX_COLOR_SYMBOLS } from '@multisudoku/shared';

// The stylesheets themselves, as text. `?raw` rather than node's `readFileSync`, because `build`
// runs `tsc --noEmit` over this whole directory in an image that has no node types — a test that
// reaches for `node:fs` type-checks here and fails the deploy.
import builderCss from '../../ui-builder/src/styles.css?raw';
import appCss from './styles.css?raw';

/**
 * How far apart the sixteen symbol colours actually are.
 *
 * In colour mode a placed value is a patch of colour and nothing else — no glyph underneath it — so
 * two symbols a player cannot tell apart are two symbols they cannot play. On a 9x9 that is nine
 * colours and comfortable; on a 16x16 it is sixteen, and the palette has already been wrong here
 * once: the violet and the plum shipped 12.5 apart, which is close enough that a 16x16 was
 * unplayable in colours. This is the measurement that says so before anybody else has to.
 *
 * The threshold is a floor rather than the value of the day. The ceiling is fixed by the nine
 * colours every 9x9 uses, whose own closest pair is about 21.8 in the light theme and 23.9 in the
 * dark one, so a floor of 20 says "as good as the nine allow, near enough" without failing for a
 * rounding.
 */

const STYLESHEETS = { 'ui-app': appCss, 'ui-builder': builderCss };
const APPS = Object.keys(STYLESHEETS) as (keyof typeof STYLESHEETS)[];

/** CIE Lab for an sRGB hex, D65. */
function lab(hex: string): [number, number, number] {
  const channel = (i: number) => parseInt(hex.slice(1 + i * 2, 3 + i * 2), 16) / 255;
  const linear = (c: number) => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4);

  const [r, g, b] = [linear(channel(0)), linear(channel(1)), linear(channel(2))];

  const x = (0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047;
  const y = 0.2126729 * r + 0.7151522 * g + 0.072175 * b;
  const z = (0.0193339 * r + 0.119192 * g + 0.9503041 * b) / 1.08883;

  const f = (t: number) => (t > 0.008856 ? Math.cbrt(t) : 7.787 * t + 16 / 116);
  const [fx, fy, fz] = [f(x), f(y), f(z)];

  return [116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz)];
}

/**
 * CIEDE2000, the difference measure that actually tracks what an eye reports.
 *
 * Plain Lab distance would do here in principle, but it overstates how different two saturated
 * blues are and understates two yellows, which is exactly the kind of error that let the violet and
 * the plum through in the first place.
 */
function difference(one: string, other: string): number {
  const [L1, a1, b1] = lab(one);
  const [L2, a2, b2] = lab(other);
  const rad = (d: number) => (d * Math.PI) / 180;
  const deg = (r: number) => (r * 180) / Math.PI;

  const C1 = Math.hypot(a1, b1);
  const C2 = Math.hypot(a2, b2);
  const meanC = (C1 + C2) / 2;
  const G = 0.5 * (1 - Math.sqrt(meanC ** 7 / (meanC ** 7 + 25 ** 7)));

  const a1p = (1 + G) * a1;
  const a2p = (1 + G) * a2;
  const C1p = Math.hypot(a1p, b1);
  const C2p = Math.hypot(a2p, b2);
  const h1p = (deg(Math.atan2(b1, a1p)) + 360) % 360;
  const h2p = (deg(Math.atan2(b2, a2p)) + 360) % 360;

  const dLp = L2 - L1;
  const dCp = C2p - C1p;

  let dhp = 0;
  if (C1p * C2p !== 0) {
    dhp = h2p - h1p;
    if (dhp > 180) dhp -= 360;
    else if (dhp < -180) dhp += 360;
  }
  const dHp = 2 * Math.sqrt(C1p * C2p) * Math.sin(rad(dhp) / 2);

  const meanL = (L1 + L2) / 2;
  const meanCp = (C1p + C2p) / 2;

  let meanhp = h1p + h2p;
  if (C1p * C2p !== 0) {
    if (Math.abs(h1p - h2p) <= 180) meanhp = (h1p + h2p) / 2;
    else meanhp = h1p + h2p < 360 ? (h1p + h2p + 360) / 2 : (h1p + h2p - 360) / 2;
  }

  const T =
    1 -
    0.17 * Math.cos(rad(meanhp - 30)) +
    0.24 * Math.cos(rad(2 * meanhp)) +
    0.32 * Math.cos(rad(3 * meanhp + 6)) -
    0.2 * Math.cos(rad(4 * meanhp - 63));

  const Sl = 1 + (0.015 * (meanL - 50) ** 2) / Math.sqrt(20 + (meanL - 50) ** 2);
  const Sc = 1 + 0.045 * meanCp;
  const Sh = 1 + 0.015 * meanCp * T;
  const Rt =
    -Math.sin(rad(2 * (30 * Math.exp(-(((meanhp - 275) / 25) ** 2))))) *
    (2 * Math.sqrt(meanCp ** 7 / (meanCp ** 7 + 25 ** 7)));

  return Math.sqrt(
    (dLp / Sl) ** 2 + (dCp / Sc) ** 2 + (dHp / Sh) ** 2 + Rt * (dCp / Sc) * (dHp / Sh),
  );
}

/**
 * The two palettes out of an app's stylesheet, in symbol order.
 *
 * Read from the stylesheet rather than from a copy here, because a copy is a second thing to keep
 * right and the whole point is to test what actually ships. The light palette is the first sixteen
 * and the dark one the next: they are declared in that order under `:root` and under the dark block.
 */
function palettes(app: keyof typeof STYLESHEETS): { light: string[]; dark: string[] } {
  const found = [...STYLESHEETS[app].matchAll(/--symbol-(\d+):\s*(#[0-9a-f]{6})/gi)];

  const light: string[] = [];
  const dark: string[] = [];

  for (const match of found) {
    const hex = match[2];
    if (hex === undefined) continue;

    (light.length < MAX_COLOR_SYMBOLS ? light : dark).push(hex.toLowerCase());
  }

  return { light, dark };
}

const SYMBOLS = [...'123456789ABCDEFG'];

/** The closest pair in a palette, and how close it is. */
function closest(colors: string[]): { distance: number; pair: string } {
  let distance = Infinity;
  let pair = '';

  for (let i = 0; i < colors.length; i++) {
    for (let j = i + 1; j < colors.length; j++) {
      const d = difference(colors[i]!, colors[j]!);
      if (d < distance) {
        distance = d;
        pair = `${SYMBOLS[i]}-${SYMBOLS[j]}`;
      }
    }
  }

  return { distance, pair };
}

/** Comfortably below what the nine allow, and far above what a player cannot separate. */
const FLOOR = 20;

describe('the symbol palette', () => {
  for (const app of APPS) {
    describe(app, () => {
      it('defines all sixteen colours in both themes', () => {
        const { light, dark } = palettes(app);

        expect(light).toHaveLength(MAX_COLOR_SYMBOLS);
        expect(dark).toHaveLength(MAX_COLOR_SYMBOLS);
      });

      it('keeps every pair of the sixteen far enough apart to tell apart, in light', () => {
        const { distance, pair } = closest(palettes(app).light);

        expect(distance, `the closest pair is ${pair}`).toBeGreaterThan(FLOOR);
      });

      it('keeps every pair of the sixteen far enough apart to tell apart, in dark', () => {
        const { distance, pair } = closest(palettes(app).dark);

        expect(distance, `the closest pair is ${pair}`).toBeGreaterThan(FLOOR);
      });
    });
  }

  it('is the same palette in both apps', () => {
    // Two copies of sixteen colours is two chances to change one of them. They are not shared
    // because a stylesheet cannot import a custom property from a package, so this is the thing
    // that notices when they part company.
    const [first, second] = APPS.map(palettes);

    expect(second).toEqual(first);
  });

  it('agrees with the fallbacks the renderer would use if the stylesheet went missing', async () => {
    const { symbolColors } = await import('@multisudoku/shared');
    const colors = symbolColors(SYMBOLS)!;

    // `symbolColor` returns `var(--symbol-N, <fallback>)`; the fallback is the light palette, so a
    // board rendered without the stylesheet is the light board rather than a different one.
    const { light } = palettes('ui-app');
    SYMBOLS.forEach((symbol, index) => {
      expect(colors.get(symbol)).toBe(`var(--symbol-${index + 1}, ${light[index]})`);
    });
  });
});
