import { defineConfig, devices } from '@playwright/test'

const backendUrl = 'http://localhost:15202'
const frontendUrl = 'http://localhost:15173'

export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
  forbidOnly: Boolean(process.env.CI),
  retries: 0,
  workers: process.env.CI ? 2 : undefined,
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
      env: { ASPNETCORE_ENVIRONMENT: 'Development' },
    },
    {
      name: 'frontend',
      command: 'npm run dev -- --port 15173',
      url: frontendUrl,
      env: { MEGA_BACKEND_URL: backendUrl },
      timeout: 30_000,
      reuseExistingServer: false,
    },
  ],
})
