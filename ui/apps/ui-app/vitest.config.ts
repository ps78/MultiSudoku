import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [react()],
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test-setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],

    // Vitest stubs CSS imports away by default, `?raw` ones included, which leaves the palette
    // test reading two empty strings and passing on nothing. Turning it on costs a few seconds —
    // jsdom parses the stylesheet for every render — and that is paid only here: the image runs
    // `pnpm build`, not the tests.
    css: true,
  },
});
