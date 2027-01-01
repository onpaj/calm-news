import { expect, test } from '@playwright/test'

// The service worker would bypass the mocks.
test.use({ serviceWorkers: 'block' })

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

const event = {
  id: 7, title: 'Evropská komise prověřuje, jak velké sociální sítě plní nařízení o digitálních službách', category: 'world_politics',
  significance: 6.2, sensationalism: 3, negativity: 5.3, sourceCount: 3, articleCount: 4, verdict: 'misleading',
  summary: 'Komise si od provozovatelů vyžádala dokumenty o tom, jak nakládají s nahlášeným obsahem. Na odpověď mají čtyři týdny.',
  lastArticleAt: '2027-01-04T05:00:00Z', isRead: false, image: null, keywords: KEYWORDS, review: null,
  articles: [{ title: 'Brusel si posvítil na sítě', url: 'https://a.test/1', source: 'ČT24', publishedAt: '2027-01-04T05:00:00Z' }],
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
  expect((await page.locator('article svg').first().boundingBox())!.width).toBe(MOON_SIZE)
  if (info.project.name === 'mobile') {
    expect(scores.y).toBeGreaterThanOrEqual(hint.y + hint.height)
  } else {
    expect(scores.x).toBeGreaterThanOrEqual(hint.x + hint.width)
    expect(scores.y).toBeLessThan(hint.y + hint.height)
  }
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)
  expect(problems).toEqual([])
})
