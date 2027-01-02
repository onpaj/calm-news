import { expect, test, type Page } from '@playwright/test'
import type { EventDetail, EventSummary } from '../src/api'
import { mockProfile } from './helpers'

// The service worker would answer the requests before page.route sees them.
test.use({ serviceWorkers: 'block' })
test.beforeEach(({ page }) => mockProfile(page))

const EVENT_COUNT = 30
const OPENED_ID = 20
const SCROLL_TOLERANCE_PX = 2
const BAR_HEIGHT_PX = 60

const events: EventSummary[] = Array.from({ length: EVENT_COUNT }, (_, index) => ({
  id: index + 1,
  title: `Zastupitelstvo schválilo opravu mostu číslo ${index + 1}`,
  summary: 'Práce začnou na jaře a potrvají do podzimu. Objízdná trasa povede přes sousední obec a autobusy budou jezdit podle upraveného řádu.',
  category: 'economy',
  significance: 6, sensationalism: 3, negativity: 5,
  sourceCount: 3,
  articleCount: 4,
  verdict: 'confirmed',
  lastArticleAt: '2027-01-01T05:00:00Z',
  isRead: false,
  topics: [],
}))

const opened: EventDetail = {
  ...events[OPENED_ID - 1]!,
  sensationalism: 3,
  negativity: 5,
  review: {
    claims: [{ text: 'Opravu zaplatí kraj.', status: 'confirmed', sources: ['https://example.cz/kraj'] }],
    context: 'Most je uzavřený pro nákladní dopravu od loňského léta.',
    unknowns: 'Zatím není jasné, kdo bude práce provádět.',
    primarySourceUrl: 'https://example.cz/usneseni',
    hypeScore: 2,
    confidence: 'high',
    sources: ['https://example.cz/kraj'],
    createdAt: '2027-01-01T06:00:00Z',
  },
  articles: [{ title: 'Most se dočká opravy', url: 'https://example.cz/most', source: 'Příklad', publishedAt: '2027-01-01T05:00:00Z' }],
}

const openedLink = (page: Page) => page.getByRole('main').getByRole('link', { name: opened.title, exact: true })
const linkAboveTitle = (page: Page) => page.getByRole('main').getByRole('link', { name: 'Přehled' })
const linkInHeader = (page: Page) => page.getByRole('navigation').getByRole('link', { name: 'Přehled' })
const detailTitle = (page: Page) => page.getByRole('heading', { level: 1, name: opened.title })
const scrollY = (page: Page) => page.evaluate(() => window.scrollY)

/** Opens the event from further down the overview. */
async function openFromOverview(page: Page) {
  let listRequests = 0
  await page.route((url) => url.pathname === '/api/events', (route) => {
    listRequests += 1
    return route.fulfill({ json: events })
  })
  await page.route((url) => url.pathname === `/api/events/${OPENED_ID}`, (route) => route.fulfill({ json: opened }))
  // The install dialog would cover the list.
  await page.addInitScript(() =>
    window.addEventListener('beforeinstallprompt', (event) => event.isTrusted && event.stopImmediatePropagation(), true),
  )
  await page.goto('/')
  await openedLink(page).scrollIntoViewIfNeeded()
  const leftAt = await scrollY(page)
  expect(leftAt).toBeGreaterThan(0)
  // Playwright's own click may scroll once more, after the position was noted.
  await openedLink(page).evaluate((link: HTMLElement) => link.click())
  await expect(detailTitle(page)).toBeVisible()
  return { leftAt, listRequests: () => listRequests }
}

async function expectSamePlace(page: Page, leftAt: number) {
  await expect(openedLink(page)).toBeInViewport()
  await expect.poll(async () => Math.abs((await scrollY(page)) - leftAt)).toBeLessThanOrEqual(SCROLL_TOLERANCE_PX)
}

test('browser back returns to the opened event', async ({ page }) => {
  const { leftAt } = await openFromOverview(page)
  await page.goBack()
  await expectSamePlace(page, leftAt)
})

test('link above the title returns to the opened event', async ({ page }) => {
  const { leftAt } = await openFromOverview(page)
  await linkAboveTitle(page).click()
  await expectSamePlace(page, leftAt)
})

for (const way of ['browser back', 'link above the title']) {
  test(`${way} returns to the opened event when the update bar has appeared meanwhile`, async ({ page }) => {
    const { leftAt } = await openFromOverview(page)
    // Stands in for the bar, which needs a service worker.
    await page.evaluate((height) => {
      const bar = document.createElement('div')
      bar.style.height = `${height}px`
      document.querySelector('header')!.before(bar)
    }, BAR_HEIGHT_PX)
    await (way === 'browser back' ? page.goBack() : linkAboveTitle(page).click())
    await expectSamePlace(page, leftAt + BAR_HEIGHT_PX)
  })
}

test('only the overview takes over scrolling from the browser', async ({ page }) => {
  await openFromOverview(page)
  expect(await page.evaluate(() => history.scrollRestoration)).toBe('auto')
  await page.goBack()
  await expect(openedLink(page)).toBeVisible()
  expect(await page.evaluate(() => history.scrollRestoration)).toBe('manual')
})

test('header opens the overview at the top', async ({ page }) => {
  const { listRequests } = await openFromOverview(page)
  await linkInHeader(page).click()
  await expect(openedLink(page)).toBeVisible()
  await expect.poll(() => scrollY(page)).toBe(0)
  expect(listRequests()).toBe(2)
})

test('header of a restored overview opens a fresh one at the top', async ({ page }) => {
  const { leftAt, listRequests } = await openFromOverview(page)
  await linkAboveTitle(page).click()
  await expectSamePlace(page, leftAt)
  // Playwright's own click would first scroll the header into view.
  await linkInHeader(page).evaluate((link: HTMLElement) => link.click())
  await expect.poll(listRequests).toBe(2)
  await expect(openedLink(page)).toBeVisible()
  await expect.poll(() => scrollY(page)).toBe(0)
})

test('after a reload the link opens a fresh overview', async ({ page }) => {
  const { listRequests } = await openFromOverview(page)
  await page.reload()
  await expect(detailTitle(page)).toBeVisible()
  await linkAboveTitle(page).click()
  await expect(page).toHaveURL('/')
  await expect(openedLink(page)).toBeVisible()
  expect(listRequests()).toBe(2)
})
