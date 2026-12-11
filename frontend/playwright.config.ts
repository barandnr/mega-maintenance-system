import { randomUUID } from 'node:crypto'
import { join } from 'node:path'
import { defineConfig, devices } from '@playwright/test'

const backendUrl = 'http://localhost:15202'
const frontendUrl = 'http://localhost:15173'
const evidenceDirectory = (process.env.MEGA_FRONTEND_E2E_EVIDENCE_DIRECTORY ??= join(
  import.meta.dirname, '../artifacts/frontend-e2e', randomUUID(),
))
process.env.PLAYWRIGHT_HTML_OUTPUT_DIR = join(evidenceDirectory, 'report')

export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
  forbidOnly: Boolean(process.env.CI),
  retries: 0,
  workers: process.env.CI ? 2 : undefined,
  outputDir: join(evidenceDirectory, 'results'),
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL: frontendUrl,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    {
      name: 'desktop-chromium',
      use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 1000 } },
    },
    { name: 'mobile-chromium', use: { ...devices['Pixel 7'], defaultBrowserType: 'chromium' } },
  ],
  webServer: [
    {
      name: 'backend',
      command: `dotnet run --project ../src/MegaMaintenance.Api --configuration Release --no-launch-profile --urls ${backendUrl}`,
      url: `${backendUrl}/api/health`,
      timeout: 120_000,
      reuseExistingServer: false,
      env: {
        ASPNETCORE_ENVIRONMENT: 'Testing',
        DOTNET_ENVIRONMENT: 'Testing',
        Pilot__TerminalListEnabled: 'false',
        ConnectionStrings__PostgreSql: 'Host=127.0.0.1;Port=1;Database=mega_frontend_e2e_tests;Username=frontend_e2e',
      },
    },
    {
      name: 'frontend',
      command: 'npm run dev -- --mode e2e --port 15173',
      url: frontendUrl,
      env: {
        MEGA_BACKEND_URL: backendUrl,
        MEGA_DEV_HTTPS_PFX: '',
        MEGA_DEV_HTTPS_PASSWORD: '',
        MEGA_DEV_BACKEND_CA: '',
      },
      timeout: 30_000,
      reuseExistingServer: false,
    },
  ],
})
