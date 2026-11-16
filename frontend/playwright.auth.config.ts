import { defineConfig, devices } from '@playwright/test'

export default defineConfig({
  testDir: './auth-e2e',
  workers: 1,
  retries: 0,
  forbidOnly: true,
  reporter: [['list'], ['html', { open: 'never', outputFolder: '../artifacts/auth-browser-report' }]],
  outputDir: '../artifacts/auth-browser-results',
  use: {
    baseURL: process.env.MEGA_AUTH_TEST_URL,
    // Credentials and cookies must never enter traces or storage-state artifacts.
    trace: 'off',
    screenshot: 'only-on-failure',
  },
  projects: [
    { name: 'auth-desktop-chromium', use: { ...devices['Desktop Chrome'] } },
    { name: 'auth-mobile-chromium', use: { ...devices['Pixel 7'], defaultBrowserType: 'chromium' } },
  ],
})
