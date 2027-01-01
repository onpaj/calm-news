import { expect, test, type Page } from '@playwright/test'
import type { EventDetail } from '../src/api'

// The service worker would answer the requests before page.route sees them.
test.use({ serviceWorkers: 'block' })

const EVENT_COUNT = 12
const OPENED_ID = 6
const SCROLL_TOLERANCE_PX = 2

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
const scrollToEnd = (page: Page) => page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))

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
  await eventLink(page, OPENED_ID).click()
  await expect(detailTitle(page, OPENED_ID)).toBeVisible()
  return leftAt
}

test('event marked as read and stepped away from is gone when the reader returns to the same place', async ({ page }) => {
  const leftAt = await openFromOverview(page)
  expect(leftAt).toBeGreaterThan(0)
  await step(page, 'Další').click()
  await expect(detailTitle(page, OPENED_ID + 1)).toBeVisible()
  await readButton(page).click()
  await expect(unreadButton(page)).toBeVisible()
  await step(page, 'Další').click()
  await expect(detailTitle(page, OPENED_ID + 2)).toBeVisible()

  await page.goBack()

  await expect(page).toHaveURL('/')
  await expect(eventLink(page, OPENED_ID)).toBeInViewport()
  await expect(eventLink(page, OPENED_ID + 1)).toBeHidden()
  await expect.poll(async () => Math.abs((await scrollY(page)) - leftAt)).toBeLessThanOrEqual(SCROLL_TOLERANCE_PX)
})

test('next event starts at its top even from the end of the previous one', async ({ page }) => {
  await openFromOverview(page)
  await scrollToEnd(page)
  expect(await scrollY(page)).toBeGreaterThan(0)
  await step(page, 'Další').click()
  await expect(detailTitle(page, OPENED_ID + 1)).toBeInViewport()
  expect(await scrollY(page)).toBe(0)
})

test('mark and neighbours survive a reload', async ({ page }) => {
  await openFromOverview(page)
  const saved = page.waitForResponse((response) => response.url().endsWith('/read'))
  await readButton(page).click()
  await saved
  await page.reload()

  await expect(unreadButton(page)).toBeVisible()
  await step(page, 'Předchozí').click()
  await expect(detailTitle(page, OPENED_ID - 1)).toBeVisible()
})

test('bar is within reach at the top of the event and covers nothing at its end', async ({ page }, info) => {
  await openFromOverview(page)
  await page.evaluate(() => window.scrollTo(0, 0))
  await expect(readButton(page)).toBeInViewport({ ratio: 1 })
  await expect(step(page, 'Předchozí')).toBeInViewport({ ratio: 1 })
  await expect(step(page, 'Další')).toBeInViewport({ ratio: 1 })
  await page.screenshot({ path: info.outputPath('detail-nahore.png') })

  // The longer label is the one that could make the page too wide.
  await readButton(page).click()
  await expect(unreadButton(page)).toBeInViewport({ ratio: 1 })
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  await scrollToEnd(page)
  const note = (await page.getByText(/^Shrnutí a ověření napsal/).boundingBox())!
  const button = (await unreadButton(page).boundingBox())!
  expect(note.y + note.height).toBeLessThanOrEqual(button.y)
  await page.screenshot({ path: info.outputPath('detail-dole.png') })
})

test('bar does not cover a link reached by the keyboard', async ({ page }) => {
  await openFromOverview(page)
  await page.evaluate(() => window.scrollTo(0, 0))
  const sources = page.getByRole('main').getByRole('link', { name: 'example.cz' })
  await sources.first().focus()
  for (let index = 1; index < (await sources.count()); index++) {
    await page.keyboard.press('Tab')
    await expect(sources.nth(index)).toBeFocused()
    const link = (await sources.nth(index).boundingBox())!
    const button = (await readButton(page).boundingBox())!
    expect(link.y + link.height).toBeLessThanOrEqual(button.y)
  }
})
