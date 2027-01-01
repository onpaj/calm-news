import { cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import type { EventDetail, Profile } from './api'
import { CATEGORIES } from './labels'

const event: EventDetail = {
  id: 7, title: 'Vláda schválila rozpočet', summary: 'Shrnutí.', category: 'economy', significance: 7, sourceCount: 3, articleCount: 4,
  verdict: 'disputed', lastArticleAt: '2027-01-04T05:00:00Z',
  review: {
    claims: [{ text: 'Schodek klesne.', status: 'reported', sources: ['https://www.urad.cz/tz', 'javascript:alert(1)'] }],
    context: 'Kontext', unknowns: '', primarySourceUrl: null, hypeScore: 2, confidence: 'high', sources: [], createdAt: '2027-01-04T05:10:00Z',
  },
  articles: [{ title: 'ŠOK v rozpočtu!', url: 'https://a.cz/1', source: 'A', publishedAt: '2027-01-04T05:00:00Z' }],
}
const profile: Profile = {
  name: '', digestEmail: null, digestHour: 7, accessKey: 'klic',
  thresholds: { minSignificance: 5, maxSensationalism: 7, maxNegativity: 10, categories: {}, categoryOrder: [] },
}

function open(path: string, routes: Record<string, [number, unknown]>) {
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    const [status, body] = routes[`${init?.method ?? 'GET'} ${url}`] ?? [404, null]
    return new Response(status === 204 ? null : JSON.stringify(body), { status })
  })
  vi.stubGlobal('fetch', fetchMock)
  render(<MemoryRouter initialEntries={[path]}><App /></MemoryRouter>)
  return fetchMock
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

test('overview lists events with verdict and ends', async () => {
  open('/', { 'GET /api/events': [200, [event]] })
  expect(await screen.findByRole('link', { name: event.title })).toBeTruthy()
  expect(screen.getByText('Sporné')).toBeTruthy()
  expect(screen.getByRole('heading', { level: 2, name: 'Ekonomika' })).toBeTruthy()
  expect(screen.getByText(/To je vše podstatné/)).toBeTruthy()
})

test('overview groups events under category headings in the order they arrive', async () => {
  const events = [
    { ...event, id: 1, title: 'Hokej', category: 'sport' },
    { ...event, id: 2, title: 'Inflace' },
    { ...event, id: 3, title: 'Koruna' },
  ]
  open('/', { 'GET /api/events': [200, events] })

  const economy = await screen.findByRole('region', { name: 'Ekonomika' })
  expect(screen.getAllByRole('heading', { level: 2 }).map((heading) => heading.textContent)).toEqual(['Sport', 'Ekonomika'])
  expect(within(economy).getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent)).toEqual(['Inflace', 'Koruna'])
  expect(screen.queryByText(/3 zdroje · Ekonomika/)).toBeNull()
})

test('event without a category is under Ostatní', async () => {
  open('/', { 'GET /api/events': [200, [{ ...event, category: '' }]] })
  expect(await screen.findByRole('heading', { level: 2, name: 'Ostatní' })).toBeTruthy()
})

test('search results stay one list with the category on each event', async () => {
  open('/', { 'GET /api/events': [200, []], [`GET /api/events?${new URLSearchParams({ q: 'rozpočet' })}`]: [200, [event]] })
  await userEvent.type(screen.getByLabelText('Hledat v událostech'), 'rozpočet{Enter}')

  expect(await screen.findByRole('heading', { level: 2, name: event.title })).toBeTruthy()
  expect(screen.getByText(/3 zdroje · Ekonomika/)).toBeTruthy()
  expect(screen.queryByRole('heading', { name: 'Ekonomika' })).toBeNull()
})

test('visitor without access learns what to do', async () => {
  open('/', { 'GET /api/events': [401, null] })
  expect(await screen.findByText('Přehled je jen na pozvánku')).toBeTruthy()
})

test('detail shows claims and original titles but no unsafe links', async () => {
  open('/udalost/7', { 'GET /api/events/7': [200, event] })
  expect(await screen.findByText('ŠOK v rozpočtu!')).toBeTruthy()
  expect(screen.getByText('Uvádí zdroj')).toBeTruthy()
  expect(screen.getByRole('link', { name: 'urad.cz' })).toBeTruthy()
  expect(screen.getAllByRole('link').every((a) => !a.getAttribute('href')?.startsWith('javascript'))).toBe(true)
})

test('settings save the changed category and show server validation', async () => {
  const fetchMock = open('/nastaveni', { 'GET /api/profile': [200, profile], 'PUT /api/profile': [400, 'E-mail nemá správný tvar.'] })
  await userEvent.selectOptions(await screen.findByLabelText('Sport'), 'Skrýt')
  await userEvent.click(screen.getByRole('button', { name: 'Uložit nastavení' }))
  expect(await screen.findByText('E-mail nemá správný tvar.')).toBeTruthy()
  const sent = JSON.parse(fetchMock.mock.calls.at(-1)![1]!.body as string) as Profile
  expect(sent.thresholds.categories).toEqual({ sport: 0 })
})

test('settings move a category up and save the order', async () => {
  const fetchMock = open('/nastaveni', { 'GET /api/profile': [200, profile], 'PUT /api/profile': [200, profile] })
  const up = await screen.findByRole('button', { name: 'Posunout Sport výš' })
  await userEvent.click(up)
  await userEvent.click(up)
  await userEvent.click(screen.getByRole('button', { name: 'Uložit nastavení' }))
  await screen.findByText('Uloženo.')

  const { thresholds } = JSON.parse(fetchMock.mock.calls.at(-1)![1]!.body as string) as Profile
  const original = Object.keys(CATEGORIES)
  expect(thresholds.categoryOrder.indexOf('sport')).toBe(original.indexOf('sport') - 2)
  expect(thresholds.categoryOrder.toSorted()).toEqual(original.toSorted())
})

test('first category cannot go up and the last cannot go down', async () => {
  open('/nastaveni', { 'GET /api/profile': [200, profile] })
  const button = (name: string) => screen.getByRole<HTMLButtonElement>('button', { name })
  await screen.findByText('Kategorie')
  expect(button('Posunout Domácí politika výš').disabled).toBe(true)
  expect(button('Posunout Domácí politika níž').disabled).toBe(false)
  expect(button('Posunout Z regionů níž').disabled).toBe(true)
  expect(button('Posunout Z regionů výš').disabled).toBe(false)
})

test('hidden category stays in the list and can be moved', async () => {
  const hidden = { ...profile, thresholds: { ...profile.thresholds, categories: { sport: 0 }, categoryOrder: ['economy', 'sport'] } }
  open('/nastaveni', { 'GET /api/profile': [200, hidden] })
  await userEvent.click(await screen.findByRole('button', { name: 'Posunout Sport výš' }))

  expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Posunout Sport výš' }).disabled).toBe(true)
  expect(screen.getByLabelText<HTMLSelectElement>('Sport').value).toBe('0')
})

test.each([
  ['Nejnižší významnost', /2 = běžná nehoda/],
  ['Nejvyšší míra senzace', /5 = zjevné přikrášlení/],
  ['Nejvyšší míra negativity', /6,5 a víc/],
  ['Kategorie', /Méně“ totéž co „Skrýt/],
  ['Denní přehled e-mailem', /nejvýš 3 události z každé kategorie/],
])('settings explain %s on request', async (topic, explanation) => {
  // Arrange
  open('/nastaveni', { 'GET /api/profile': [200, profile] })
  const button = await screen.findByRole('button', { name: `Vysvětlení: ${topic}` })
  expect(screen.queryByText(explanation)).toBeNull()

  // Act
  await userEvent.click(button)

  // Assert
  expect(screen.getByText(explanation)).toBeTruthy()
  expect(button.getAttribute('aria-expanded')).toBe('true')
  await userEvent.click(button)
  expect(screen.queryByText(explanation)).toBeNull()
})

test('settings say what both ends of a slider do', async () => {
  open('/nastaveni', { 'GET /api/profile': [200, profile] })
  const slider = await screen.findByRole('slider', { name: 'Nejnižší významnost' })
  const ends = document.getElementById(slider.getAttribute('aria-describedby')!)!
  expect(ends.textContent).toMatch(/0 · delší přehled.*kratší přehled · 10/)
})

test('invitation is used only after a click', async () => {
  const fetchMock = open('/pozvanka/abc', { 'POST /api/invites/abc/accept': [200, profile], 'GET /api/events': [200, []] })
  expect(fetchMock).not.toHaveBeenCalled()
  await userEvent.click(screen.getByRole('button', { name: 'Otevřít přehled' }))
  expect(await screen.findByText(/nestalo nic/)).toBeTruthy()
})

test('invalid invitation says so', async () => {
  open('/pozvanka/stara', {})
  await userEvent.click(screen.getByRole('button', { name: 'Otevřít přehled' }))
  expect((await screen.findByRole('alert')).textContent).toContain('neplatí')
})
