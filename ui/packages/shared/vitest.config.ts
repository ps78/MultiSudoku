import { defineConfig } from 'vitest/config';

export default defineConfig({
  test: {
    // the layout maths and the board are pure, but the router and the keyboard hook read from
    // window, so the whole package runs against a dom
    environment: 'jsdom',
    include: ['src/**/*.test.{ts,tsx}'],
  },
});
