import { cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import type { EventDetail, Profile } from './api'
import { CATEGORIES } from './labels'

const event: EventDetail = {
  id: 7, title: 'Vláda schválila rozpočet', summary: 'Shrnutí.', category: 'economy', significance: 7, sourceCount: 3, articleCount: 4,
  verdict: 'disputed', lastArticleAt: '2027-01-04T05:00:00Z', isRead: false,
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

type Reply = [number, unknown]

/** A function instead of a reply lets a test decide when, and with what, each call is answered. */
function open(path: string, routes: Record<string, Reply | (() => Promise<Reply>)>) {
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    const route = routes[`${init?.method ?? 'GET'} ${url}`] ?? [404, null]
    const [status, body] = typeof route === 'function' ? await route() : route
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

test('button marks an event read with the label seen and removes it', async () => {
  const fetchMock = open('/', { 'GET /api/events': [200, [event]], 'PUT /api/events/7/read': [204, null] })
  await userEvent.click(await screen.findByRole('button', { name: 'Přečteno' }))
  expect(screen.queryByRole('link', { name: event.title })).toBeNull()
  expect(await screen.findByText('Všechno přečteno. Hezký den.')).toBeTruthy()
  const [url, init] = fetchMock.mock.calls.at(-1)!
  expect([url, init!.method, JSON.parse(init!.body as string)]).toEqual(['/api/events/7/read', 'PUT', { verdict: 'disputed' }])
})

test('event returns when the server refuses', async () => {
  open('/', { 'GET /api/events': [200, [event]], 'PUT /api/events/7/read': [500, null] })
  await userEvent.click(await screen.findByRole('button', { name: 'Přečteno' }))
  expect((await screen.findByRole('alert')).textContent).toBe('Nepodařilo se to uložit. Zkus to znovu.')
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()
})

test('read events are shown on request and can be returned', async () => {
  const fetchMock = open('/', {
    'GET /api/events': [200, []],
    'GET /api/events?includeRead=true': [200, [{ ...event, isRead: true }]],
    'DELETE /api/events/7/read': [204, null],
  })
  await userEvent.click(await screen.findByLabelText('Zobrazit přečtené'))
  await userEvent.click(await screen.findByRole('button', { name: 'Vrátit mezi nepřečtené' }))
  expect(await screen.findByRole('button', { name: 'Přečteno' })).toBeTruthy()
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()
  expect(fetchMock.mock.calls.at(-1)![1]!.method).toBe('DELETE')
})

test('empty overview says nothing new happened', async () => {
  open('/', { 'GET /api/events': [200, []] })
  expect(await screen.findByText(/nestalo nic nového/)).toBeTruthy()
})

test('late failure does not overwrite a newer toggle of the same event', async () => {
  // Arrange: only the first PUT is left unanswered
  let fail = () => {}
  const first = new Promise<Reply>((resolve) => (fail = () => resolve([500, null])))
  const replies = [first, Promise.resolve<Reply>([204, null])]
  open('/', {
    'GET /api/events': [200, []],
    'GET /api/events?includeRead=true': [200, [event]],
    'PUT /api/events/7/read': () => replies.shift()!,
    'DELETE /api/events/7/read': [204, null],
  })
  await userEvent.click(await screen.findByLabelText('Zobrazit přečtené'))
  await userEvent.click(await screen.findByRole('button', { name: 'Přečteno' }))
  await userEvent.click(screen.getByRole('button', { name: 'Vrátit mezi nepřečtené' }))
  await userEvent.click(screen.getByRole('button', { name: 'Přečteno' }))

  // Act
  fail()

  // Assert
  expect(await screen.findByRole('alert')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Vrátit mezi nepřečtené' })).toBeTruthy()
})

test('failed return keeps the earlier saved mark, and the next success clears the message', async () => {
  const replies: Reply[] = [[500, null], [204, null]]
  open('/', {
    'GET /api/events': [200, []],
    'GET /api/events?includeRead=true': [200, [event]],
    'PUT /api/events/7/read': [204, null],
    'DELETE /api/events/7/read': async () => replies.shift()!,
  })
  await userEvent.click(await screen.findByLabelText('Zobrazit přečtené'))
  await userEvent.click(await screen.findByRole('button', { name: 'Přečteno' }))
  await userEvent.click(screen.getByRole('button', { name: 'Vrátit mezi nepřečtené' }))
  expect(await screen.findByRole('alert')).toBeTruthy()

  await userEvent.click(screen.getByRole('button', { name: 'Vrátit mezi nepřečtené' }))

  expect(await screen.findByRole('button', { name: 'Přečteno' })).toBeTruthy()
  expect(screen.queryByRole('alert')).toBeNull()
})

test('reloaded list replaces what was toggled before', async () => {
  open('/', {
    'GET /api/events': [200, [event]],
    'GET /api/events?category=economy': [200, [event]],
    'PUT /api/events/7/read': [204, null],
  })
  await userEvent.click(await screen.findByRole('button', { name: 'Přečteno' }))

  await userEvent.selectOptions(screen.getByLabelText('Kategorie'), 'Ekonomika')

  expect(await screen.findByRole('button', { name: 'Přečteno' })).toBeTruthy()
})

test('search shows read events and says they are read', async () => {
  open('/', { 'GET /api/events': [200, []], 'GET /api/events?q=rozpo%C4%8Det': [200, [{ ...event, isRead: true }]] })
  await userEvent.type(await screen.findByLabelText('Hledat v událostech'), 'rozpočet{Enter}')
  expect(await screen.findByText('(přečteno)')).toBeTruthy()
  const button = screen.getByRole('button', { name: 'Vrátit mezi nepřečtené' })
  expect(document.getElementById(button.getAttribute('aria-describedby')!)!.textContent).toBe(event.title)
})
