import type { Gray } from './image';

/**
 * A binary PGM (`P5`, 8-bit) as a greyscale picture. The scan fixtures and the acceptance set's
 * test copies are written in it because this is all it takes to read one — no image library in
 * vitest, and nothing for a script to install.
 */
export function parsePgm(bytes: Uint8Array): Gray {
  let at = 0;
  const token = (): string => {
    // Whitespace and `#` comments between the header's fields.
    for (;;) {
      while (at < bytes.length && /\s/.test(String.fromCharCode(bytes[at]!))) at++;
      if (bytes[at] !== 0x23) break;
      while (at < bytes.length && bytes[at] !== 0x0a) at++;
    }
    const start = at;
    while (at < bytes.length && !/\s/.test(String.fromCharCode(bytes[at]!))) at++;
    return String.fromCharCode(...bytes.subarray(start, at));
  };

  if (token() !== 'P5') throw new Error('Not a binary PGM.');
  const width = Number(token());
  const height = Number(token());
  const max = Number(token());
  if (!(width > 0 && height > 0) || max !== 255) throw new Error('Only 8-bit PGMs are read.');
  at++; // the one whitespace byte before the pixels
  const data = bytes.slice(at, at + width * height);
  if (data.length !== width * height) throw new Error('The PGM is cut short.');
  return { width, height, data };
}
