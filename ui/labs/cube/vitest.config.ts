import { defineConfig } from 'vitest/config';

// The model is plain TypeScript over typed arrays, so the tests need no DOM.
export default defineConfig({
  test: {
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
});
