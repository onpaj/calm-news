import type { Page } from '@playwright/test'

export const ADMIN_KEY = process.env.E2E_ADMIN_KEY ?? 'e2e'

/** A browser may or may not offer installing the app; the tests which use this are about the rest. */
export const ignoreInstallEvent = (page: Page) =>
  page.addInitScript(() => window.addEventListener('beforeinstallprompt', (event) => event.stopImmediatePropagation(), true))

/**
 * The header asks for the profile on every page. A test which mocks the news has no session, and the real answer
 * would be an error in the console and one more request towards the server's limit.
 */
export const mockProfile = (page: Page) =>
  page.route((url) => url.pathname === '/api/profile', (route) => route.fulfill({ json: { isAdmin: false } }))
