import { defineConfig } from 'vitest/config';

// Angular's unit-test builder owns compilation, discovery and TestBed setup.
export default defineConfig({
  test: { maxWorkers: 3 },
});
