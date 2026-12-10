import { randomUUID } from 'node:crypto'
import { join } from 'node:path'
import { defineConfig, devices } from '@playwright/test'

const evidenceDirectory = (process.env.MEGA_AUTH_TEST_EVIDENCE_DIRECTORY ??= join(
  import.meta.dirname, '../artifacts/auth-browser-results', randomUUID(),
))
// Playwright's HTML reporter gives its environment variable precedence over config options.
process.env.PLAYWRIGHT_HTML_OUTPUT_DIR = join(evidenceDirectory, 'report')

export default defineConfig({
  testDir: './auth-e2e',
  workers: 1,
  retries: 0,
  forbidOnly: true,
  reporter: [['list'], ['html', { open: 'never' }]],
  outputDir: join(evidenceDirectory, 'results'),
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
