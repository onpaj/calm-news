import { expect, test, type Page } from '@playwright/test'
import type { EventDetail } from '../src/api'
import { mockProfile } from './helpers'

// The service worker would answer the requests before page.route sees them.
test.use({ serviceWorkers: 'block' })
test.beforeEach(({ page }) => mockProfile(page))

const EVENT_COUNT = 12
const OPENED_ID = 6
const SCROLL_TOLERANCE_PX = 2
const MIN_TARGET_PX = 44

const events: EventDetail[] = Array.from({ length: EVENT_COUNT }, (_, index) => ({
  id: index + 1,
  title: `Zastupitelstvo schválilo opravu mostu číslo ${index + 1}`,
  summary: 'Práce začnou na jaře a potrvají do podzimu. Objízdná trasa povede přes sousední obec a autobusy budou jezdit podle upraveného řádu.',
  category: 'economy',
  significance: 6,
  sourceCount: 3,
  articleCount: 4,
  verdict: 'confirmed',
  lastArticleAt: '2027-01-01T05:00:00Z',
  isRead: false,
  sensationalism: 2,
  negativity: 3,
  review: {
    claims: Array.from({ length: 8 }, (_, claim) => ({ text: `Opravu číslo ${claim + 1} zaplatí kraj.`, status: 'confirmed', sources: ['https://example.cz/kraj'] })),
    context: 'Most je uzavřený pro nákladní dopravu od loňského léta.',
    unknowns: 'Zatím není jasné, kdo bude práce provádět.',
    primarySourceUrl: 'https://example.cz/usneseni',
    hypeScore: 2,
    confidence: 'high',
    sources: ['https://example.cz/kraj'],
    createdAt: '2027-01-01T06:00:00Z',
  },
  articles: [{ title: 'Most se dočká opravy', url: 'https://example.cz/most', source: 'Příklad', publishedAt: '2027-01-01T05:00:00Z' }],
}))

const titleOf = (id: number) => events[id - 1]!.title
const eventLink = (page: Page, id: number) => page.getByRole('main').getByRole('link', { name: titleOf(id), exact: true })
const detailTitle = (page: Page, id: number) => page.getByRole('heading', { level: 1, name: titleOf(id), exact: true })
const step = (page: Page, name: 'Předchozí' | 'Další') => page.getByRole('link', { name, exact: true })
const readButton = (page: Page) => page.getByRole('button', { name: 'Přečteno' })
const unreadButton = (page: Page) => page.getByRole('button', { name: 'Vrátit mezi nepřečtené' })
const scrollY = (page: Page) => page.evaluate(() => window.scrollY)
const overflow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)

/** A server that remembers the read marks. */
async function mock(page: Page) {
  let readIds: readonly number[] = []
  const withMark = (event: EventDetail) => ({ ...event, isRead: readIds.includes(event.id) })
  await page.route((url) => url.pathname === '/api/events', (route) => route.fulfill({ json: events.map(withMark).filter((event) => !event.isRead) }))
  await page.route(/\/api\/events\/\d+$/, (route) => {
    const id = Number(route.request().url().split('/').at(-1))
    return route.fulfill({ json: withMark(events[id - 1]!) })
  })
  await page.route(/\/api\/events\/\d+\/read$/, (route) => {
    const id = Number(route.request().url().split('/').at(-2))
    const others = readIds.filter((readId) => readId !== id)
    readIds = route.request().method() === 'PUT' ? [...others, id] : others
    return route.fulfill({ status: 204 })
  })
  // The install dialog would cover the list.
  await page.addInitScript(() =>
    window.addEventListener('beforeinstallprompt', (event) => event.isTrusted && event.stopImmediatePropagation(), true),
  )
}

async function openFromOverview(page: Page) {
  await mock(page)
  await page.goto('/')
  await eventLink(page, OPENED_ID).scrollIntoViewIfNeeded()
  const leftAt = await scrollY(page)
  // Playwright's own click may scroll once more, after the position was noted.
  await eventLink(page, OPENED_ID).evaluate((link: HTMLElement) => link.click())
  await expect(detailTitle(page, OPENED_ID)).toBeVisible()
  return leftAt
}

test('marking goes to the next event and the marked one is gone when the reader returns to the same place', async ({ page }) => {
  const leftAt = await openFromOverview(page)
  expect(leftAt).toBeGreaterThan(0)
  await step(page, 'Další').click()
  await expect(detailTitle(page, OPENED_ID + 1)).toBeVisible()
  await readButton(page).click()
  await expect(detailTitle(page, OPENED_ID + 2)).toBeVisible()

  await page.goBack()

  await expect(page).toHaveURL('/')
  await expect(eventLink(page, OPENED_ID)).toBeInViewport()
  await expect(eventLink(page, OPENED_ID + 1)).toBeHidden()
  await expect.poll(async () => Math.abs((await scrollY(page)) - leftAt)).toBeLessThanOrEqual(SCROLL_TOLERANCE_PX)
})

test('mark and neighbours survive a reload', async ({ page }) => {
  await openFromOverview(page)
  const saved = page.waitForResponse((response) => response.url().endsWith('/read'))
  await readButton(page).click()
  await saved
  await expect(detailTitle(page, OPENED_ID + 1)).toBeVisible()
  await step(page, 'Předchozí').click()
  await expect(detailTitle(page, OPENED_ID)).toBeVisible()
  await page.reload()

  await expect(unreadButton(page)).toBeVisible()
  await step(page, 'Předchozí').click()
  await expect(detailTitle(page, OPENED_ID - 1)).toBeVisible()
})

test('actions are above the title and in the same place at the next event', async ({ page }, info) => {
  // Otherwise positions would be measured while the event is still rising into place.
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await openFromOverview(page)
  await expect.poll(() => scrollY(page)).toBe(0)
  // The fallback font has other widths.
  await page.evaluate(() => document.fonts.ready)
  const before = (await readButton(page).boundingBox())!
  const title = (await detailTitle(page, OPENED_ID).boundingBox())!
  expect(before.y + before.height).toBeLessThanOrEqual(title.y)
  await expect(step(page, 'Předchozí')).toBeInViewport({ ratio: 1 })
  await expect(step(page, 'Další')).toBeInViewport({ ratio: 1 })
  for (const name of ['Předchozí', 'Další'] as const) {
    const target = (await step(page, name).boundingBox())!
    expect(Math.min(target.width, target.height)).toBeGreaterThanOrEqual(MIN_TARGET_PX)
    expect(Math.abs(target.y + target.height / 2 - (before.y + before.height / 2))).toBeLessThanOrEqual(1)
  }
  await page.screenshot({ path: info.outputPath('detail-neprecteno.png') })

  await readButton(page).click()
  await expect(detailTitle(page, OPENED_ID + 1)).toBeVisible()
  expect(await readButton(page).boundingBox()).toEqual(before)

  // The longer label is the one that could make the page too wide.
  await step(page, 'Předchozí').click()
  await expect(unreadButton(page)).toBeInViewport({ ratio: 1 })
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  await page.screenshot({ path: info.outputPath('detail-precteno.png') })
})
