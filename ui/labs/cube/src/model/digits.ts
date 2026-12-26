/**
 * Candidates as bits: digit d (1-9) is bit d − 1, so a cell's candidates fit in nine bits of a
 * Uint16Array entry and a house's used digits are one OR away.
 */

export const ALL = 0x1ff;

export function bit(digit: number): number {
  return 1 << (digit - 1);
}

export function has(mask: number, digit: number): boolean {
  return (mask & (1 << (digit - 1))) !== 0;
}

export function count(mask: number): number {
  let n = 0;
  while (mask) {
    mask &= mask - 1;
    n++;
  }
  return n;
}

/** The lowest digit in a mask, or 0 for an empty one. */
export function first(mask: number): number {
  if (!mask) return 0;
  return 32 - Math.clz32(mask & -mask);
}

export function digitsOf(mask: number): number[] {
  const out: number[] = [];
  for (let d = 1; d <= 9; d++) if (mask & (1 << (d - 1))) out.push(d);
  return out;
}

/** A small seeded generator (mulberry32), so a puzzle can be made again from its seed. */
export function seeded(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

export function shuffle<T>(items: T[], random: () => number): T[] {
  for (let i = items.length - 1; i > 0; i--) {
    const j = Math.floor(random() * (i + 1));
    [items[i], items[j]] = [items[j]!, items[i]!];
  }
  return items;
}
