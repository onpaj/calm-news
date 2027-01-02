import { expect, test, type Locator, type Page } from '@playwright/test'

// The service worker would answer the requests before page.route sees them.
test.use({ serviceWorkers: 'block' })

const DRAG_STEPS = 12
const profile = {
  name: '', digestEmail: null, digestHour: 7, accessKey: 'klic',
  thresholds: { minSignificance: 5, maxSensationalism: 7, maxNegativity: 10, categories: {}, categoryOrder: [] },
}

const handle = (page: Page, label: string) => page.getByRole('button', { name: `Přesunout ${label}`, exact: true })
const rows = (page: Page) =>
  page.getByRole('button', { name: /^Přesunout / }).evaluateAll((handles) => handles.map((item) => item.getAttribute('aria-label')!.replace('Přesunout ', '')))
const scrollY = (page: Page) => page.evaluate(() => window.scrollY)

async function centerOf(locator: Locator) {
  const box = (await locator.boundingBox())!
  return { x: box.x + box.width / 2, y: box.y + box.height / 2 }
}

/** A finger on a phone, a mouse elsewhere. Playwright itself can only tap. */
async function pointerFor(page: Page, hasTouch: boolean) {
  if (!hasTouch) {
    return {
      down: async (x: number, y: number) => {
        await page.mouse.move(x, y)
        await page.mouse.down()
      },
      move: (x: number, y: number) => page.mouse.move(x, y),
      up: () => page.mouse.up(),
    }
  }
  const session = await page.context().newCDPSession(page)
  const send = (type: 'touchStart' | 'touchMove' | 'touchEnd', touchPoints: { x: number; y: number }[]) =>
    session.send('Input.dispatchTouchEvent', { type, touchPoints })
  return {
    down: (x: number, y: number) => send('touchStart', [{ x, y }]),
    move: (x: number, y: number) => send('touchMove', [{ x, y }]),
    up: () => send('touchEnd', []),
  }
}

test.beforeEach(async ({ page }) => {
  await page.route((url) => url.pathname === '/api/profile', (route) =>
    route.fulfill({ json: route.request().method() === 'PUT' ? route.request().postDataJSON() : profile }),
  )
  await page.addInitScript(() => window.addEventListener('beforeinstallprompt', (event) => event.stopImmediatePropagation(), true))
  await page.goto('/nastaveni')
  await expect(handle(page, 'Justice')).toBeVisible()
  // Late fonts would move the rows after they are measured.
  await page.evaluate(() => document.fonts.ready)
  await handle(page, 'Justice').evaluate((element) => element.scrollIntoView({ block: 'center' }))
})

test('dragging the handle moves the category, and it is saved', async ({ page, hasTouch }, info) => {
  const from = await centerOf(handle(page, 'Justice'))
  const to = await centerOf(handle(page, 'Ekonomika'))
  const scrolled = await scrollY(page)
  const pointer = await pointerFor(page, hasTouch)
  await pointer.down(from.x, from.y)
  for (let step = 1; step <= DRAG_STEPS; step++) await pointer.move(from.x, from.y + ((to.y - from.y) * step) / DRAG_STEPS)
  await page.screenshot({ path: info.outputPath('tazeni.png') })
  await pointer.up()

  await expect.poll(() => rows(page).then((labels) => labels.slice(3, 7))).toEqual(['Justice', 'Ekonomika', 'Firmy', 'Krimi a nehody'])
  expect(await scrollY(page)).toBe(scrolled)
  // The release is not a press of the handle.
  await expect(page.getByRole('group', { name: 'Přesunout Justice' })).toBeHidden()

  const saved = page.waitForRequest((request) => request.method() === 'PUT')
  await page.getByRole('button', { name: 'Uložit nastavení' }).click()
  const { thresholds } = (await saved).postDataJSON() as { thresholds: { categoryOrder: string[] } }
  expect(thresholds.categoryOrder.slice(3, 5)).toEqual(['justice', 'economy'])
})

test('dragging to the edge of the screen scrolls to the end of the list', async ({ page, hasTouch }) => {
  await page.setViewportSize({ width: 412, height: 500 })
  await handle(page, 'Justice').evaluate((element) => element.scrollIntoView({ block: 'center' }))
  const from = await centerOf(handle(page, 'Justice'))
  const pointer = await pointerFor(page, hasTouch)
  await pointer.down(from.x, from.y)
  for (let y = from.y; y < 490; y += 20) await pointer.move(from.x, y)
  await expect(handle(page, 'Z regionů')).toBeInViewport()
  await pointer.up()
  await expect.poll(() => rows(page).then((labels) => labels.indexOf('Justice'))).toBeGreaterThan(10)
})

test('keyboard moves the category and keeps the focus on it', async ({ page }) => {
  const justice = handle(page, 'Justice')
  await justice.focus()
  await page.keyboard.press('Space')
  await expect(page.getByText('Justice: zvednuto, 7. místo z 16.')).toBeAttached()
  await page.keyboard.press('ArrowUp')
  await expect(page.getByText('Justice: 6. místo z 16.')).toBeAttached()
  await page.keyboard.press('Space')
  await expect.poll(() => rows(page).then((labels) => labels.indexOf('Justice'))).toBe(5)
  await expect(justice).toBeFocused()
  await expect(page.getByRole('group', { name: 'Přesunout Justice' })).toBeHidden()
})

test('menu on the handle moves the category down twice and keeps the focus', async ({ page }, info) => {
  await handle(page, 'Justice').click()
  const down = page.getByRole('group', { name: 'Přesunout Justice' }).getByRole('button', { name: 'Níž' })
  await down.click()
  await down.press('Enter')
  expect((await rows(page)).indexOf('Justice')).toBe(8)
  await expect(down).toBeFocused()
  await page.screenshot({ path: info.outputPath('nabidka.png') })
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)
})

test('category sent to the end or the beginning from the menu stays on the screen', async ({ page }) => {
  await page.setViewportSize({ width: 412, height: 500 })
  await handle(page, 'Justice').click()
  const menu = page.getByRole('group', { name: 'Přesunout Justice' })
  await menu.getByRole('button', { name: 'Na konec' }).click()
  await expect(menu).toBeInViewport({ ratio: 1 })
  await menu.getByRole('button', { name: 'Na začátek' }).click()
  await expect(handle(page, 'Justice')).toBeInViewport({ ratio: 1 })
})
