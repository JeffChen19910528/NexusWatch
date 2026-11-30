import { defineConfig } from '@playwright/test';

/**
 * End-to-end tests against a running NexusWatch server with at least one enrolled agent.
 * Required: E2E_EMAIL and E2E_PASSWORD (an Administrator). Optional: E2E_BASE_URL.
 * Uses the installed Microsoft Edge by default; set E2E_CHANNEL=chrome to use Chrome.
 */
export default defineConfig({
  testDir: './e2e',
  timeout: 90000,
  workers: 1,
  reporter: [['list']],
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:5180',
    channel: process.env.E2E_CHANNEL ?? 'msedge',
    screenshot: 'only-on-failure',
  },
});
