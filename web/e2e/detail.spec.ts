import { expect, test } from '@playwright/test'
import { mockProfile } from './helpers'

// The service worker would bypass the mocks.
test.use({ serviceWorkers: 'block' })
test.beforeEach(({ page }) => mockProfile(page))

const HINT = 'Jádro je pravdivé, ale zprávy ho podávají zavádějícím způsobem.'
const MOON_SIZE = 28
const LONG_WORD = 'nejneobhospodařovávatelnějšími'.repeat(2)

const KEYWORDS = [
  { text: 'Donald Trump', kind: 'person' }, { text: 'DSA', kind: 'org' }, { text: 'USA', kind: 'place' },
  { text: 'komunismus', kind: 'topic' }, { text: LONG_WORD, kind: 'topic' }, { text: 'Evropská komise', kind: 'org' },
  { text: 'Brusel', kind: 'place' }, { text: 'Ursula von der Leyenová', kind: 'person' }, { text: 'sociální sítě', kind: 'topic' },
  { text: 'svoboda slova', kind: 'topic' }, { text: 'Meta', kind: 'org' }, { text: 'Elon Musk', kind: 'person' },
  { text: 'Irsko', kind: 'place' }, { text: 'pokuta', kind: 'topic' }, { text: 'Soudní dvůr EU', kind: 'org' },
  { text: 'Lucemburk', kind: 'place' }, { text: 'dezinformace', kind: 'topic' }, { text: 'Věra Jourová', kind: 'person' },
  { text: 'volby', kind: 'topic' }, { text: 'digitální trh', kind: 'topic' },
]

const ARTICLE = { title: 'Brusel si posvítil na sítě', url: 'https://a.test/1', source: 'ČT24', publishedAt: '2027-01-04T05:00:00Z' }

const event = {
  id: 7, title: 'Evropská komise prověřuje, jak velké sociální sítě plní nařízení o digitálních službách', category: 'world_politics',
  significance: 6.2, sensationalism: 3, negativity: 5.3, sourceCount: 3, articleCount: 4, verdict: 'misleading',
  summary: 'Komise si od provozovatelů vyžádala dokumenty o tom, jak nakládají s nahlášeným obsahem. Na odpověď mají čtyři týdny.',
  lastArticleAt: '2027-01-04T05:00:00Z', isRead: false, image: null, keywords: KEYWORDS, review: null,
  articles: [ARTICLE],
}

test('scores are beside the verdict on a wide screen and below it on a phone', async ({ page }, info) => {
  const problems: string[] = []
  page.on('console', (message) => message.type() === 'error' && problems.push(message.text()))
  await page.route('**/api/events/7', (route) => route.fulfill({ json: event }))

  await page.goto('/udalost/7')
  await expect(page.getByRole('list', { name: 'Klíčová slova' }).getByRole('listitem')).toHaveCount(KEYWORDS.length)
  await page.waitForTimeout(700)
  await page.screenshot({ path: info.outputPath('detail-hodnoceni.png'), fullPage: true })

  const hint = (await page.getByText(HINT).boundingBox())!
  const scores = (await page.getByRole('list', { name: 'Hodnocení' }).boundingBox())!
  // A long hint must not squeeze the moon.
  expect((await page.locator('article h1 ~ * svg').first().boundingBox())!.width).toBe(MOON_SIZE)
  if (info.project.name === 'mobile') {
    expect(scores.y).toBeGreaterThanOrEqual(hint.y + hint.height)
  } else {
    expect(scores.x).toBeGreaterThanOrEqual(hint.x + hint.width)
    expect(scores.y).toBeLessThan(hint.y + hint.height)
  }
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)
  expect(problems).toEqual([])
})

test('keywords are below the article and its sources', async ({ page }, info) => {
  await page.route('**/api/events/7', (route) => route.fulfill({ json: event }))

  await page.goto('/udalost/7')
  const keywords = page.getByRole('list', { name: 'Klíčová slova' })
  await expect(keywords).toBeVisible()
  await page.waitForTimeout(700)
  await page.screenshot({ path: info.outputPath('detail-keywords.png'), fullPage: true })

  const source = (await page.getByRole('link', { name: ARTICLE.title }).boundingBox())!
  expect((await keywords.boundingBox())!.y).toBeGreaterThanOrEqual(source.y + source.height)
})

test('scores in the overview are in the line with the sources and leave the link clickable', async ({ page }, info) => {
  // The photo narrows the line.
  const image = { url: 'https://i.test/site.png', source: 'ČT24', articleUrl: ARTICLE.url }
  await page.route('https://i.test/**', (route) => route.fulfill({ path: 'public/icon-512.png' }))
  await page.route('**/api/events', (route) => route.fulfill({ json: [{ ...event, image }] }))
  await page.route('**/api/events/7', (route) => route.fulfill({ json: event }))

  await page.goto('/')
  const scores = page.getByRole('list', { name: 'Hodnocení' })
  await expect(scores.getByRole('listitem')).toHaveText([/Významnost 6,2 z 10/, /Míra senzace 3 z 10/, /Míra negativity 5,3 z 10/])
  await page.waitForTimeout(700)
  await page.screenshot({ path: info.outputPath('overview-scores.png') })

  const box = (await scores.boundingBox())!
  const sources = (await page.getByText('3 zdroje').boundingBox())!
  if (info.project.name === 'desktop') expect(Math.abs(box.y - sources.y)).toBeLessThanOrEqual(1)
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)
  await page.mouse.click(box.x + 10, box.y + box.height / 2)
  await expect(page).toHaveURL(/\/udalost\/7$/)
})
