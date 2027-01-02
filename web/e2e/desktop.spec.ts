import { expect, test, type Page } from '@playwright/test'
import type { EventSummary } from '../src/api'
import { CATEGORIES } from '../src/labels'
import { mockProfile } from './helpers'

// The service worker would answer the requests before page.route sees them.
test.use({ serviceWorkers: 'block', viewport: { width: 1280, height: 720 } })
test.beforeEach(({ page }) => mockProfile(page))

const EVENTS_PER_CATEGORY = 2
const ROUNDING_PX = 1

const event = (id: number, category: string): EventSummary => ({
  id,
  title: `Zastupitelstvo schválilo opravu mostu číslo ${id}`,
  summary: 'Práce začnou na jaře a potrvají do podzimu. Objízdná trasa povede přes sousední obec a autobusy budou jezdit podle upraveného řádu.',
  category,
  significance: 6, sensationalism: 3, negativity: 5,
  sourceCount: 3,
  articleCount: 4,
  verdict: 'confirmed',
  lastArticleAt: '2027-01-01T05:00:00Z',
  isRead: false,
  topics: [],
  image: { url: 'https://i.test/most.png', source: 'Příklad', articleUrl: 'https://example.cz/most' },
})
const allCategories = Object.keys(CATEGORIES).flatMap((category, index) =>
  Array.from({ length: EVENTS_PER_CATEGORY }, (_, offset) => event(index * EVENTS_PER_CATEGORY + offset + 1, category)),
)

const list = (page: Page) => page.getByRole('navigation', { name: 'Přejít na kategorii' })
const jump = (page: Page, name: string) => list(page).getByRole('button', { name, exact: true })
const section = (page: Page, name: string) => page.getByRole('region', { name, exact: true })
const current = (page: Page) => list(page).locator('[aria-current]')
const header = (page: Page) => page.getByRole('banner')
const overflow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
const scrollY = (page: Page) => page.evaluate(() => window.scrollY)

async function open(page: Page, events = allCategories) {
  await page.route((url) => url.pathname === '/api/events', (route) => route.fulfill({ json: events }))
  await page.route((url) => /^\/api\/events\/\d+$/.test(url.pathname), (route) =>
    route.fulfill({ json: { ...events.find(({ id }) => route.request().url().endsWith(`/${id}`)), review: null, articles: [] } }),
  )
  await page.route((url) => url.pathname.endsWith('/read'), (route) => route.fulfill({ status: 204 }))
  await page.route('https://i.test/**', (route) => route.fulfill({ path: 'public/icon-512.png' }))
  // The install dialog would cover the list.
  await page.addInitScript(() =>
    window.addEventListener('beforeinstallprompt', (event) => event.isTrusted && event.stopImmediatePropagation(), true),
  )
  await page.goto('/')
  await expect(page.getByRole('article').first()).toBeVisible()
}

test('the news are roomier and have the categories on their left', async ({ page }, info) => {
  await open(page)
  const news = (await section(page, 'Domácí politika').boundingBox())!
  const categories = (await list(page).boundingBox())!
  expect(news.width).toBeCloseTo(800, 0)
  expect(categories.x + categories.width).toBeLessThan(news.x)
  expect((await page.locator('article img').first().boundingBox())!.width).toBeCloseTo(192, 0)
  await page.waitForTimeout(1500)
  await page.screenshot({ path: info.outputPath('overview.png') })
})

test('the header stays in place when an event is opened and the event stays narrow', async ({ page }, info) => {
  await open(page)
  const before = (await header(page).boundingBox())!
  await page.getByRole('article').first().getByRole('link').click()
  const article = page.getByRole('heading', { level: 1, name: allCategories[0]!.title })
  await expect(article).toBeVisible()
  const after = (await header(page).boundingBox())!
  expect([after.x, after.width]).toEqual([before.x, before.width])
  expect((await page.getByRole('article').boundingBox())!.width).toBeCloseTo(608, 0)
  await page.screenshot({ path: info.outputPath('detail.png') })
})

test('the list appears at 1024 px and does not overflow', async ({ page }, info) => {
  await page.setViewportSize({ width: 1023, height: 720 })
  await open(page)
  await expect(list(page)).toBeHidden()
  expect((await section(page, 'Domácí politika').boundingBox())!.width).toBeCloseTo(608, 0)
  await page.setViewportSize({ width: 1024, height: 720 })
  await expect(list(page)).toBeVisible()
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  await page.waitForTimeout(1500)
  await page.screenshot({ path: info.outputPath('overview-1024.png') })
})

test('the list stays in view and follows scrolling', async ({ page }, info) => {
  await open(page)
  await expect(current(page)).toHaveText('Domácí politika')
  await section(page, 'Justice').evaluate((element) => window.scrollTo(0, element.getBoundingClientRect().top + window.scrollY))
  await expect(current(page)).toHaveText('Justice')
  await expect(list(page)).toBeInViewport({ ratio: 1 })
  await page.screenshot({ path: info.outputPath('scrolled.png') })
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
  await expect(current(page)).toHaveText('Z regionů')
  await expect(list(page)).toBeInViewport({ ratio: 1 })
})

test('a jump to a short section near the end highlights it until the reader scrolls', async ({ page }) => {
  // So tall that the section cannot reach the top.
  await page.setViewportSize({ width: 1280, height: 1400 })
  await open(page, [...allCategories.slice(0, -4), event(101, 'weather_disasters'), event(102, 'local')])
  await jump(page, 'Počasí a katastrofy').click()
  await expect(section(page, 'Počasí a katastrofy').getByRole('heading', { level: 2 })).toBeInViewport()
  expect((await section(page, 'Počasí a katastrofy').boundingBox())!.y).toBeGreaterThan(200)
  await page.waitForTimeout(200)
  await expect(current(page)).toHaveText('Počasí a katastrofy')
  await section(page, 'Justice').evaluate((element) => element.scrollIntoView())
  await expect(current(page)).toHaveText('Justice')
})

test('going back from an event opened after a jump returns to the same place', async ({ page }) => {
  await open(page)
  await jump(page, 'Věda').click()
  const leftAt = await scrollY(page)
  expect(leftAt).toBeGreaterThan(0)
  await section(page, 'Věda').getByRole('link').first().click()
  await expect(page).toHaveURL(/\/udalost\/\d+$/)
  await page.goBack()
  await expect(section(page, 'Věda')).toBeInViewport()
  await expect.poll(async () => Math.abs((await scrollY(page)) - leftAt)).toBeLessThanOrEqual(ROUNDING_PX)
  await expect(current(page)).toHaveText('Věda')
})

test('events far down do not enter later than the first ones by much', async ({ page }) => {
  await open(page)
  const delay = await page.getByRole('article').last().evaluate((article) => parseFloat(getComputedStyle(article.closest('li')!).animationDelay))
  expect(delay).toBeLessThan(0.5)
})

test('the last category can be reached in a low window', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 400 })
  await open(page)
  await jump(page, 'Z regionů').click()
  await expect(section(page, 'Z regionů').getByRole('heading', { level: 2 })).toBeInViewport()
  await expect(jump(page, 'Z regionů')).toBeInViewport()
})

test('the highlighted category scrolls into view in a low window', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 400 })
  await open(page)
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
  await expect(current(page)).toHaveText('Z regionů')
  await expect(current(page)).toBeInViewport()
})

test('more and less are buttons under the event, and the confirmation takes their place', async ({ page }, info) => {
  const topics = ['hokej', 'sparta praha', 'přestupy hráčů', 'národní hokejová liga', 'extraliga ledního hokeje', 'hokejová reprezentace']
  const [withTopics, ...others] = allCategories
  await page.route((url) => url.pathname.endsWith('/preference'), (route) =>
    route.fulfill({ json: topics.map((keyword) => ({ keyword, level: -1 })) }),
  )
  await open(page, [{ ...withTopics!, topics }, ...others])
  const article = page.getByRole('article').first()
  const more = article.getByRole('button', { name: 'Více takových' })
  const less = article.getByRole('button', { name: 'Méně takových' })
  await expect(article.getByRole('button', { name: 'Více nebo méně takových' })).toBeHidden()
  await page.waitForTimeout(1500)

  const title = (await article.getByRole('heading').boundingBox())!
  const scores = (await article.getByRole('list', { name: 'Hodnocení' }).boundingBox())!
  const [moreBox, lessBox] = [(await more.boundingBox())!, (await less.boundingBox())!]
  expect(moreBox.x).toBeCloseTo(title.x, 0)
  expect(moreBox.y).toBeGreaterThan(scores.y + scores.height)
  expect(lessBox.y).toBeCloseTo(moreBox.y, 0)
  const before = (await article.boundingBox())!
  await less.hover()
  await page.screenshot({ path: info.outputPath('buttons.png') })

  await less.click()
  await expect(article.getByText('Příště méně: hokej, sparta praha a další 4.')).toBeVisible()
  await expect(less).toBeHidden()
  const after = (await article.boundingBox())!
  expect([after.x, after.height]).toEqual([before.x, before.height])
  await expect(page).toHaveURL('/')
  await page.screenshot({ path: info.outputPath('confirmed.png') })

  await article.getByRole('button', { name: 'Zpět' }).click()
  await expect(less).toBeVisible()
})

test('a double click on more or less does not open the event', async ({ page }) => {
  const topics = ['hokej', 'sparta praha']
  const [withTopics, ...others] = allCategories
  await page.route((url) => url.pathname.endsWith('/preference'), (route) =>
    route.fulfill({ json: topics.map((keyword) => ({ keyword, level: -1 })) }),
  )
  await open(page, [{ ...withTopics!, topics }, ...others])
  const article = page.getByRole('article').first()
  const confirmation = article.getByText('Příště méně: hokej, sparta praha.')
  await article.getByRole('button', { name: 'Méně takových' }).click()
  await expect(confirmation).toBeVisible()

  // The second click, at the same place, when the confirmation is already there.
  await page.mouse.down({ clickCount: 2 })
  await page.mouse.up({ clickCount: 2 })
  // Opening the event would take a moment.
  await page.waitForTimeout(300)
  await expect(page).toHaveURL('/')
  await expect(confirmation).toBeVisible()
})
