import { defineConfig, devices } from '@playwright/test'

const onCI = Boolean(process.env.CI)

// Locally you can point the tests at an installed Chrome instead of downloading Playwright's
// browser: E2E_CHROME_PATH=/usr/bin/google-chrome. CI leaves it unset and uses Playwright's Chromium.
const chromePath = process.env.E2E_CHROME_PATH

export default defineConfig({
  testDir: './tests',
  timeout: 45_000,
  expect: { timeout: 10_000 },
  fullyParallel: false,
  forbidOnly: onCI,
  retries: onCI ? 1 : 0,
  workers: 2,
  reporter: onCI ? [['github'], ['html', { open: 'never' }]] : [['list'], ['html', { open: 'never' }]],
  use: {
    // Docker Compose serves the app through nginx on :8080.
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:8080',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    {
      name: 'chromium',
      use: {
        ...devices['Desktop Chrome'],
        viewport: { width: 1440, height: 900 },
        launchOptions: chromePath ? { executablePath: chromePath } : {},
      },
    },
  ],
})
