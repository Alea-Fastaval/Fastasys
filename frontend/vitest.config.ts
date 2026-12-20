import { defineConfig } from 'vitest/config';

// Angular's unit-test builder owns compilation, discovery and TestBed setup.
export default defineConfig({
  // Reuse jsdom startup per worker without sharing a test file's VM context.
  test: { maxWorkers: 3, pool: 'vmThreads', vmMemoryLimit: '384MB' },
});
