import { createServer } from 'node:http'
import type { AddressInfo } from 'node:net'
import { expect, test as base, type Page } from '@playwright/test'

/**
 * The application behind a proxy that can release a new version: a changed service worker is all it takes.
 * Playwright cannot do this itself, because it does not intercept the browser's update checks.
 */
const test = base.extend<{ app: { url: string; release: () => void } }>({
  app: async ({ baseURL }, use) => {
    let isReleased = false
    const proxy = createServer(async (request, response) => {
      try {
        const answer = await fetch(new URL(request.url ?? '/', baseURL))
        const body = Buffer.from(await answer.arrayBuffer())
        const isNewWorker = isReleased && request.url === '/sw.js'
        response.writeHead(answer.status, { 'Content-Type': answer.headers.get('Content-Type') ?? 'text/plain' })
        response.end(isNewWorker ? Buffer.concat([body, Buffer.from('\n// new version')]) : body)
      } catch {
        response.writeHead(502).end()
      }
    })
    await new Promise<void>((resolve) => proxy.listen(0, 'localhost', resolve))
    await use({
      url: `http://localhost:${(proxy.address() as AddressInfo).port}/`,
      release: () => {
        isReleased = true
      },
    })
    proxy.closeAllConnections()
    await new Promise((resolve) => proxy.close(resolve))
  },
})

const updateButton = (page: Page) => page.getByRole('button', { name: 'Obnovit' })
/** Ends only when the check is over, so that a bar that should not appear has had its chance. */
const returnToApp = (page: Page) =>
  page.evaluate(async () => {
    document.dispatchEvent(new Event('visibilitychange'))
    await (await navigator.serviceWorker.ready).update()
  })
const hasWaiting = (page: Page) => page.evaluate(async () => Boolean((await navigator.serviceWorker.getRegistration())?.waiting))

const openInstalled = async (page: Page, url: string) => {
  await page.goto(url)
  await page.evaluate(() => navigator.serviceWorker.ready)
  await expect(page.getByRole('link', { name: 'Nastavení' })).toBeVisible()
}

const acceptUpdate = async (page: Page) => {
  await Promise.all([page.waitForEvent('load'), updateButton(page).click()])
  await expect(page.getByRole('link', { name: 'Nastavení' })).toBeVisible()
  await expect(updateButton(page)).toBeHidden()
  expect(await hasWaiting(page)).toBe(false)
}

test('a new version is offered and replaces the old one on request', async ({ page, app }, info) => {
  await openInstalled(page, app.url)
  // From the second visit on, the service worker controls the page.
  await page.reload()
  expect(await page.evaluate(() => navigator.serviceWorker.controller !== null)).toBe(true)
  await returnToApp(page)
  await expect(updateButton(page)).toBeHidden()

  app.release()
  await returnToApp(page)
  await expect(updateButton(page)).toBeVisible()
  await page.screenshot({ path: info.outputPath('update.png') })
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)

  // A plain reload is not enough, which is why the bar exists.
  await page.reload()
  await expect(updateButton(page)).toBeVisible()
  expect(await hasWaiting(page)).toBe(true)

  await acceptUpdate(page)
})

test('a new version released during the first visit is offered too', async ({ page, app }) => {
  await openInstalled(page, app.url)
  app.release()
  await returnToApp(page)
  await acceptUpdate(page)
})

test('accepting a new version leaves other tabs alone until they ask for it', async ({ page, context, app }) => {
  await openInstalled(page, app.url)
  await page.reload()
  const other = await context.newPage()
  await openInstalled(other, app.url)
  await other.evaluate(() => Object.assign(window, { isSamePage: true }))
  app.release()
  await returnToApp(page)
  await expect(updateButton(other)).toBeVisible()

  await acceptUpdate(page)
  expect(await other.evaluate(() => 'isSamePage' in window)).toBe(true)
  await expect(updateButton(other)).toBeVisible()

  await acceptUpdate(other)
  expect(await other.evaluate(() => 'isSamePage' in window)).toBe(false)
})
