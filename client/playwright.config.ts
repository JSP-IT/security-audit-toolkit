import { defineConfig } from '@playwright/test';

// The test starts from an empty installation (docker compose up) and goes through one long path, so nothing runs in parallel.
export default defineConfig({
  testDir: 'e2e',
  workers: 1,
  fullyParallel: false,
  forbidOnly: !!process.env.CI,
  timeout: 90_000,
  expect: { timeout: 10_000 },
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    actionTimeout: 15_000,
    baseURL: process.env.E2E_URL ?? 'http://127.0.0.1:8510',
    // CI installs Chromium; elsewhere the Google Chrome of the computer is used.
    channel: process.env.CI ? undefined : 'chrome',
    locale: 'en-GB',
    timezoneId: 'Europe/Helsinki',
    reducedMotion: 'reduce',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
});
