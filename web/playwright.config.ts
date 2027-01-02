import { defineConfig, devices } from '@playwright/test'

/** The server limits requests per address, and the whole suite from one address would reach the limit. */
const clientAddress = (address: string) => ({ extraHTTPHeaders: { 'X-Forwarded-For': address } })

// Runs against an already started application, see docs/operations.md.
export default defineConfig({
  testDir: 'e2e',
  outputDir: 'test-results',
  use: { baseURL: process.env.E2E_URL ?? 'http://localhost:5080', locale: 'cs-CZ' },
  projects: [
    { name: 'desktop', use: { ...devices['Desktop Chrome'], ...clientAddress('192.0.2.1') } },
    // The desktop layout sets its own window size, so here it would only repeat itself.
    { name: 'mobile', testIgnore: 'desktop.spec.ts', use: { ...devices['Pixel 7'], ...clientAddress('192.0.2.2') } },
  ],
})
