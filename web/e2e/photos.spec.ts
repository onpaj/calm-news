import { expect, test, type Page } from '@playwright/test'
import { mockProfile } from './helpers'

// The service worker would bypass the mocks.
test.use({ serviceWorkers: 'block' })
test.beforeEach(({ page }) => mockProfile(page))

const withPhoto = {
  id: 7, title: 'Vláda schválila rozpočet na příští rok se schodkem 230 miliard korun', category: 'economy', significance: 7, sensationalism: 3, negativity: 5,
  summary: 'Ministři se shodli na návrhu, který počítá s vyššími výdaji na obranu a školství. Sněmovna ho má projednat do konce října.',
  sourceCount: 3, articleCount: 4, verdict: 'confirmed', lastArticleAt: '2027-01-04T05:00:00Z', isRead: false,
  image: { url: 'https://i.test/rozpocet.png', source: 'The Guardian World', articleUrl: 'https://guardian.test/rozpocet' },
}
const withoutPhoto = { ...withPhoto, id: 8, title: 'Inflace v září zpomalila na 2,1 procenta, hlavně kvůli levnějším potravinám', image: null }
const detail = {
  ...withPhoto,
  keywords: [{ text: 'rozpočet', kind: 'topic' }],
  review: null,
  articles: [{ title: 'Czech government approves budget', url: withPhoto.image.articleUrl, source: 'The Guardian World', publishedAt: '2027-01-04T05:00:00Z' }],
}

/** Returns the console errors seen so far. */
async function mock(page: Page) {
  const problems: string[] = []
  page.on('console', (message) => message.type() === 'error' && problems.push(message.text()))
  await page.route('**/api/events', (route) => route.fulfill({ json: [withPhoto, withoutPhoto] }))
  await page.route('**/api/events\\?includeRead=true', (route) => route.fulfill({ json: [{ ...withPhoto, isRead: true }, withoutPhoto] }))
  await page.route('**/api/events/7', (route) => route.fulfill({ json: detail }))
  await page.route('https://i.test/**', (route) => route.fulfill({ path: 'public/icon-512.png' }))
  return problems
}

const overflow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
const naturalWidth = (page: Page) => page.locator('article img').evaluate((img: HTMLImageElement) => img.naturalWidth)
const widthOf = async (page: Page, title: string) => (await page.getByRole('heading', { name: title }).boundingBox())!.width

/** Clicks whatever is on top there; locator.click() would refuse, because the title's link covers the thumbnail. */
async function clickThumbnail(page: Page) {
  const box = (await page.locator('article img').boundingBox())!
  await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2)
}

test('photos show in the overview and in the detail', async ({ page }, info) => {
  const problems = await mock(page)
  await page.goto('/')
  await expect.poll(() => naturalWidth(page)).toBeGreaterThan(0)
  await expect(page.getByText('The Guardian World')).toBeVisible()
  expect(await widthOf(page, withoutPhoto.title)).toBeGreaterThan(await widthOf(page, withPhoto.title))
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  await page.waitForTimeout(700)
  await page.screenshot({ path: info.outputPath('prehled-s-fotkou.png'), fullPage: true })

  await clickThumbnail(page)
  await expect(page).toHaveURL('/udalost/7')
  await expect(page.locator('article img')).toBeVisible()
  await expect.poll(() => naturalWidth(page)).toBeGreaterThan(0)
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  await page.waitForTimeout(700)
  await page.screenshot({ path: info.outputPath('detail-s-fotkou.png'), fullPage: true })
  expect(problems).toEqual([])
})

test('click on the dimmed thumbnail of a read event opens the detail', async ({ page }) => {
  const problems = await mock(page)
  await page.goto('/')
  await page.getByLabel('Zobrazit přečtené').check()
  await expect(page.getByText('(přečteno)')).toBeAttached()
  await expect.poll(() => naturalWidth(page)).toBeGreaterThan(0)
  await page.waitForTimeout(700)

  await clickThumbnail(page)

  await expect(page).toHaveURL('/udalost/7')
  expect(problems).toEqual([])
})

test('a long word in a headline does not run into the thumbnail on a narrow phone', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 700 })
  await mock(page)
  const title = 'Nejvýznamnějšího představitele východoslovenského hospodářství vyšetřují'
  await page.route('**/api/events', (route) => route.fulfill({ json: [{ ...withPhoto, title }] }))
  await page.goto('/')

  const heading = page.getByRole('heading', { name: title })
  await expect(heading).toBeVisible()
  expect(await heading.evaluate((h) => h.scrollWidth - h.clientWidth)).toBeLessThanOrEqual(0)
})

for (const width of [160, 330, 1200]) {
  test(`the text of the detail stays in place when a photo ${width} px wide loads`, async ({ page }, info) => {
    await mock(page)
    const { promise: isReleased, resolve: release } = Promise.withResolvers<void>()
    await page.route('https://i.test/**', async (route) => {
      await isReleased
      await route.fulfill({
        contentType: 'image/svg+xml',
        body: `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${Math.round(width / 1.5)}"><rect width="100%" height="100%" fill="slategray"/></svg>`,
      })
    })
    // The page's load event would wait for the photo.
    await page.goto('/udalost/7', { waitUntil: 'domcontentloaded' })
    const summary = page.getByText(withPhoto.summary)
    await expect(summary).toBeVisible()
    await page.waitForTimeout(700)
    const before = (await summary.boundingBox())!.y

    release()

    await expect.poll(() => naturalWidth(page)).toBe(width)
    await page.waitForTimeout(100)
    expect((await summary.boundingBox())!.y).toBeCloseTo(before, 0)
    await page.screenshot({ path: info.outputPath(`detail-${width}.png`) })
  })
}
