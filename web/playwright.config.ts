import { defineConfig, devices } from '@playwright/test'

// Runs against an already started application, see docs/operations.md.
export default defineConfig({
  testDir: 'e2e',
  outputDir: 'test-results',
  use: { baseURL: process.env.E2E_URL ?? 'http://localhost:5080', locale: 'cs-CZ' },
  projects: [
    { name: 'desktop', use: devices['Desktop Chrome'] },
    { name: 'mobile', use: devices['Pixel 7'] },
  ],
})
