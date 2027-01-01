import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import type { EventDetail, EventSummary, Profile } from './api'
import { CATEGORIES } from './labels'

const event: EventDetail & EventSummary = {
  id: 7, title: 'Vláda schválila rozpočet', summary: 'Shrnutí.', category: 'economy', significance: 7, sourceCount: 3, articleCount: 4,
  verdict: 'disputed', lastArticleAt: '2027-01-04T05:00:00Z', isRead: false, topics: ['hokej', 'sparta praha'],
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
  vi.useRealTimers()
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

test('section disappears with its last unread event', async () => {
  const events = [{ ...event, id: 1, title: 'Hokej', category: 'sport' }, event]
  open('/', { 'GET /api/events': [200, events], 'PUT /api/events/1/read': [204, null] })
  const sport = await screen.findByRole('region', { name: 'Sport' })
  await userEvent.click(within(sport).getByRole('button', { name: 'Přečteno' }))
  expect(screen.getAllByRole('heading', { level: 2 }).map((heading) => heading.textContent)).toEqual(['Ekonomika'])
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()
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

function drag(element: Element, moves: [number, number][], pointerType = 'touch') {
  fireEvent.pointerDown(element, { pointerId: 1, pointerType, clientX: 300, clientY: 100 })
  for (const [x, y] of moves) fireEvent.pointerMove(element, { pointerId: 1, pointerType, clientX: x, clientY: y })
  const [x, y] = moves.at(-1)!
  fireEvent.pointerUp(element, { pointerId: 1, pointerType, clientX: x, clientY: y })
}
const markRoutes: Record<string, Reply> = { 'GET /api/events': [200, [event]], 'PUT /api/events/7/read': [204, null] }
const wasMarked = (fetchMock: ReturnType<typeof open>) => fetchMock.mock.calls.some(([, init]) => init?.method === 'PUT')
const wasOpened = (fetchMock: ReturnType<typeof open>) => fetchMock.mock.calls.some(([url]) => url === '/api/events/7')

test('swiping left marks an event read', async () => {
  const fetchMock = open('/', { ...markRoutes })
  drag(await screen.findByRole('article'), [[280, 102], [190, 104]])
  expect(await screen.findByText('Všechno přečteno. Hezký den.')).toBeTruthy()
  expect(wasMarked(fetchMock)).toBe(true)
})

test.each([
  ['short swipe', [[280, 100], [250, 100]], 'touch'],
  ['swipe to the right', [[320, 100], [420, 100]], 'touch'],
  ['vertical drag', [[296, 160], [150, 240]], 'touch'],
  ['mouse drag', [[280, 100], [150, 100]], 'mouse'],
] as const)('%s does not swipe', async (_name, moves, pointerType) => {
  const fetchMock = open('/', { ...markRoutes })
  drag(await screen.findByRole('article'), moves.map(([x, y]) => [x, y]), pointerType)
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()
  expect(wasMarked(fetchMock)).toBe(false)
})

test('drag does not open the detail', async () => {
  const fetchMock = open('/', { ...markRoutes, 'GET /api/events/7': [200, event] })
  drag(await screen.findByRole('article'), [[280, 100], [250, 100]])
  fireEvent.click(screen.getByRole('link', { name: event.title }))
  expect(wasOpened(fetchMock)).toBe(false)
})

test.each([
  ['to the right', [[320, 100], [420, 100]]],
  ['downwards', [[300, 160]]],
] as const)('drag %s does not open the detail either', async (_name, moves) => {
  const fetchMock = open('/', { ...markRoutes, 'GET /api/events/7': [200, event] })
  drag(await screen.findByRole('article'), moves.map(([x, y]) => [x, y]))
  fireEvent.click(screen.getByRole('link', { name: event.title }))
  expect(wasOpened(fetchMock)).toBe(false)
})

test('a tap after a drag opens the detail', async () => {
  const fetchMock = open('/', { ...markRoutes, 'GET /api/events/7': [200, event] })
  drag(await screen.findByRole('article'), [[250, 100]])
  const link = screen.getByRole('link', { name: event.title })
  fireEvent.pointerDown(link, { pointerId: 2, pointerType: 'touch', clientX: 300, clientY: 100 })
  fireEvent.pointerUp(link, { pointerId: 2, pointerType: 'touch', clientX: 300, clientY: 100 })
  fireEvent.click(link)
  expect(wasOpened(fetchMock)).toBe(true)
})

test('a click without a pointer opens the detail once the drag is over', async () => {
  const fetchMock = open('/', { ...markRoutes, 'GET /api/events/7': [200, event] })
  const article = await screen.findByRole('article')
  vi.useFakeTimers()
  drag(article, [[250, 100]])
  vi.advanceTimersByTime(1000)
  fireEvent.click(screen.getByRole('link', { name: event.title }))
  expect(wasOpened(fetchMock)).toBe(true)
})

test('content follows the finger over a labelled strip', async () => {
  const fetchMock = open('/', { ...markRoutes })
  const article = await screen.findByRole('article')
  fireEvent.pointerDown(article, { pointerId: 1, pointerType: 'pen', clientX: 300, clientY: 100 })
  fireEvent.pointerMove(article, { pointerId: 1, pointerType: 'pen', clientX: 250, clientY: 100 })
  expect(article.parentElement!.style.transform).toBe('translateX(-50px)')
  expect(article.parentElement!.previousElementSibling!.getAttribute('aria-hidden')).toBe('true')
  expect(article.parentElement!.previousElementSibling!.textContent).toBe('Přečteno')

  fireEvent.pointerMove(article, { pointerId: 1, pointerType: 'pen', clientX: 380, clientY: 100 })
  expect(article.parentElement!.style.transform).toBe('')

  fireEvent.pointerMove(article, { pointerId: 1, pointerType: 'pen', clientX: 100, clientY: 100 })
  fireEvent.pointerCancel(article, { pointerId: 1, pointerType: 'pen' })
  expect(article.parentElement!.style.transform).toBe('')
  expect(wasMarked(fetchMock)).toBe(false)
})

test('a mouse press during a swipe returns the content to its place', async () => {
  const fetchMock = open('/', { ...markRoutes })
  const article = await screen.findByRole('article')
  const finger = { pointerId: 1, pointerType: 'touch', isPrimary: true, clientY: 100 }
  fireEvent.pointerDown(article, { ...finger, clientX: 300 })
  fireEvent.pointerMove(article, { ...finger, clientX: 150 })

  fireEvent.pointerDown(article, { pointerId: 2, pointerType: 'mouse', isPrimary: true, clientX: 300, clientY: 100 })

  expect(article.parentElement!.style.transform).toBe('')
  fireEvent.pointerUp(article, { ...finger, clientX: 150 })
  expect(wasMarked(fetchMock)).toBe(false)
})

test('a second finger neither disturbs nor completes a drag', async () => {
  const fetchMock = open('/', { ...markRoutes })
  const article = await screen.findByRole('article')
  const first = { pointerId: 1, pointerType: 'touch', clientY: 100 }
  const second = { pointerId: 2, pointerType: 'touch', clientY: 100 }
  fireEvent.pointerDown(article, { ...first, clientX: 300 })
  fireEvent.pointerMove(article, { ...first, clientX: 250 })

  fireEvent.pointerDown(article, { ...second, clientX: 300 })
  fireEvent.pointerMove(article, { ...second, clientX: 100 })
  fireEvent.pointerUp(article, { ...second, clientX: 100 })
  expect(wasMarked(fetchMock)).toBe(false)
  expect(article.parentElement!.style.transform).toBe('translateX(-50px)')

  fireEvent.pointerUp(article, { ...first, clientX: 150 })
  expect(wasMarked(fetchMock)).toBe(true)
})

test('one drag swipes once, and an item that stays returns to its place', async () => {
  const fetchMock = open('/', { 'GET /api/events': [200, []], 'GET /api/events?includeRead=true': [200, [event]], 'PUT /api/events/7/read': [204, null] })
  await userEvent.click(await screen.findByLabelText('Zobrazit přečtené'))
  const article = await screen.findByRole('article')
  drag(article, [[190, 100]])
  fireEvent.pointerUp(article, { pointerId: 1, pointerType: 'touch', clientX: 190, clientY: 100 })
  expect(await screen.findByRole('button', { name: 'Vrátit mezi nepřečtené' })).toBeTruthy()
  expect(article.parentElement!.style.transform).toBe('')
  expect(fetchMock.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(1)
})

test.each([
  ['touch', false],
  ['pen', false],
  ['mouse', true],
])('native dragging of the title during a %s drag is allowed: %s', async (pointerType, isAllowed) => {
  open('/', { ...markRoutes })
  const link = await screen.findByRole('link', { name: event.title })
  fireEvent.pointerDown(link, { pointerId: 1, pointerType, clientX: 300, clientY: 100 })
  expect(fireEvent.dragStart(link)).toBe(isAllowed)
})

const learned = [{ keyword: 'daně & odvody', level: -3 }, { keyword: 'hokej', level: 2 }]
const NOTHING_LEARNED = 'Zatím nic. V přehledu u události zvol „Více takových“ nebo „Méně takových“ a přehled se podle toho příště upraví.'
const FORGET_FAILED = 'Nepodařilo se to uložit. Zkus to znovu.'

function openSettings(routes: Record<string, [number, unknown]> = {}) {
  return open('/nastaveni', { 'GET /api/profile': [200, profile], 'GET /api/profile/topics': [200, learned], ...routes })
}

const forgetButton = (keyword: string) => screen.findByRole('button', { name: `Zapomenout ${keyword}` })
const listedKeywords = () => screen.queryAllByRole('button', { name: /^Zapomenout (?!vše$)/ }).map((button) => button.getAttribute('aria-label'))
const deletes = (fetchMock: ReturnType<typeof open>) => fetchMock.mock.calls.filter(([, init]) => init?.method === 'DELETE')

/** Holds every DELETE back, so that a test decides when and how the server answers. */
function holdDeletes(fetchMock: ReturnType<typeof open>) {
  const answers = new Map<string, (status: number) => void>()
  const answerNow = fetchMock.getMockImplementation()!
  fetchMock.mockImplementation((url, init) =>
    init?.method === 'DELETE'
      ? new Promise<Response>((resolve) => answers.set(url, (status) => resolve(new Response(null, { status }))))
      : answerNow(url, init),
  )
  return (url: string, status: number) => act(async () => answers.get(url)!(status))
}

test('settings list learned topics and forget one', async () => {
  const fetchMock = openSettings({ 'DELETE /api/profile/topics?keyword=dan%C4%9B%20%26%20odvody': [204, null] })
  await userEvent.click(await forgetButton('daně & odvody'))
  expect(screen.queryByText('daně & odvody')).toBeNull()
  expect(screen.getByText('hokej')).toBeTruthy()
  expect(screen.getByLabelText('stupeň 2 ze 6')).toBeTruthy()
  expect(screen.queryByRole('heading', { name: 'Méně' })).toBeNull()
  expect(fetchMock.mock.calls.at(-1)![1]!.method).toBe('DELETE')
  expect(screen.queryByRole('alert')).toBeNull()
})

test('settings split learned topics by direction and show the level as marks', async () => {
  openSettings()
  expect(await screen.findByRole('heading', { level: 3, name: 'Více' })).toBeTruthy()
  expect(screen.getByRole('heading', { level: 3, name: 'Méně' })).toBeTruthy()
  expect(screen.getByRole('img', { name: 'stupeň 3 ze 6' }).textContent).toBe('●●●○○○')
  expect(screen.getByRole('img', { name: 'stupeň 2 ze 6' }).textContent).toBe('●●○○○○')
  expect(listedKeywords()).toEqual(['Zapomenout hokej', 'Zapomenout daně & odvody'])
})

test('settings explain the learned topics on request', async () => {
  openSettings()
  await userEvent.click(await screen.findByRole('button', { name: 'Vysvětlení: Co se přehled naučil' }))
  expect(screen.getByText(/nejvýš o šest na každou stranu/)).toBeTruthy()
})

test('a topic comes back when forgetting fails', async () => {
  openSettings()
  await userEvent.click(await forgetButton('hokej'))
  expect((await screen.findByRole('alert')).textContent).toBe(FORGET_FAILED)
  expect(screen.getByText('hokej')).toBeTruthy()
})

test('only the topic that failed returns, to its original place', async () => {
  const topics = [{ keyword: 'fotbal', level: 3 }, { keyword: 'hokej', level: 2 }, { keyword: 'tenis', level: 1 }]
  const answer = holdDeletes(openSettings({ 'GET /api/profile/topics': [200, topics] }))
  await userEvent.click(await forgetButton('hokej'))
  await userEvent.click(await forgetButton('fotbal'))
  expect(listedKeywords()).toEqual(['Zapomenout tenis'])

  await answer('/api/profile/topics?keyword=fotbal', 204)
  await answer('/api/profile/topics?keyword=hokej', 500)

  expect(listedKeywords()).toEqual(['Zapomenout hokej', 'Zapomenout tenis'])
  expect(screen.getByRole('alert').textContent).toBe(FORGET_FAILED)
})

test('a new attempt clears the old alert', async () => {
  const answer = holdDeletes(openSettings())
  await userEvent.click(await forgetButton('hokej'))
  await answer('/api/profile/topics?keyword=hokej', 500)
  expect(screen.getByRole('alert')).toBeTruthy()

  await userEvent.click(await forgetButton('hokej'))

  expect(screen.queryByRole('alert')).toBeNull()
})

test('forgetting everything asks first', async () => {
  const fetchMock = openSettings({ 'DELETE /api/profile/topics': [204, null] })
  await userEvent.click(await screen.findByRole('button', { name: 'Zapomenout vše' }))
  expect(screen.getByText(/Přehled zapomene všechna témata\./)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Zapomenout vše' })).toBeNull()
  expect(deletes(fetchMock)).toHaveLength(0)

  await userEvent.click(screen.getByRole('button', { name: 'Opravdu zapomenout vše' }))

  expect(screen.getByText(NOTHING_LEARNED)).toBeTruthy()
  expect(deletes(fetchMock).map(([url]) => url)).toEqual(['/api/profile/topics'])
})

test('everything comes back when forgetting it all fails', async () => {
  openSettings()
  await userEvent.click(await screen.findByRole('button', { name: 'Zapomenout vše' }))
  await userEvent.click(screen.getByRole('button', { name: 'Opravdu zapomenout vše' }))
  expect((await screen.findByRole('alert')).textContent).toBe(FORGET_FAILED)
  expect(listedKeywords()).toEqual(['Zapomenout hokej', 'Zapomenout daně & odvody'])
  expect(screen.getByRole('button', { name: 'Zapomenout vše' })).toBeTruthy()
})

test('a late failure does not bring back a topic already forgotten with everything', async () => {
  const answer = holdDeletes(openSettings())
  await userEvent.click(await forgetButton('hokej'))
  await userEvent.click(screen.getByRole('button', { name: 'Zapomenout vše' }))
  await userEvent.click(screen.getByRole('button', { name: 'Opravdu zapomenout vše' }))

  await answer('/api/profile/topics', 204)
  await answer('/api/profile/topics?keyword=hokej', 500)

  expect(screen.queryByText('hokej')).toBeNull()
  expect(screen.getByText(NOTHING_LEARNED)).toBeTruthy()
})

test('forgetting the last topic explains how to teach the overview', async () => {
  openSettings({ 'GET /api/profile/topics': [200, [learned[1]]], 'DELETE /api/profile/topics?keyword=hokej': [204, null] })
  await userEvent.click(await forgetButton('hokej'))
  expect(screen.getByText(NOTHING_LEARNED)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Zapomenout vše' })).toBeNull()
})

test('settings explain how to teach the overview when nothing is learned', async () => {
  openSettings({ 'GET /api/profile/topics': [200, []] })
  expect(await screen.findByText(NOTHING_LEARNED)).toBeTruthy()
  expect(screen.queryByRole('heading', { level: 3 })).toBeNull()
})

test('settings claim nothing about learned topics while they load', async () => {
  const fetchMock = openSettings()
  const answerNow = fetchMock.getMockImplementation()!
  fetchMock.mockImplementation((url, init) => (url === '/api/profile/topics' ? new Promise<Response>(() => {}) : answerNow(url, init)))
  expect(await screen.findByRole('button', { name: 'Vysvětlení: Co se přehled naučil' })).toBeTruthy()
  expect(screen.queryByText(/Zatím nic|nepodařilo načíst/)).toBeNull()
})

test('settings keep working when learned topics fail to load', async () => {
  openSettings({ 'GET /api/profile/topics': [500, null], 'PUT /api/profile': [200, profile] })
  expect(await screen.findByText('Naučená témata se nepodařilo načíst.')).toBeTruthy()
  expect(screen.queryByText(/Zatím nic/)).toBeNull()
  await userEvent.click(screen.getByRole('button', { name: 'Uložit nastavení' }))
  expect(await screen.findByText('Uloženo.')).toBeTruthy()
})

const TOPICS_BUTTON = 'Více nebo méně takových'
const PREFER_FAILED = 'Nepodařilo se to uložit. Zkus to znovu.'
const PREFER = 'POST /api/events/7/preference'
const lessAnswer = [{ keyword: 'hokej', level: -1 }, { keyword: 'sparta praha', level: -1 }]
const moreAnswer = [{ keyword: 'hokej', level: 1 }, { keyword: 'sparta praha', level: 1 }]

function openTopics(routes: Record<string, Reply | (() => Promise<Reply>)> = {}) {
  return open('/', { 'GET /api/events': [200, [event]], [PREFER]: [200, lessAnswer], ...routes })
}

const button = (name: string) => screen.getByRole('button', { name })
const queryButton = (name: string) => screen.queryByRole('button', { name })
const posts = (fetchMock: ReturnType<typeof open>) => fetchMock.mock.calls.filter(([, init]) => init?.method === 'POST')

async function choose(name: 'Více takových' | 'Méně takových') {
  await userEvent.click(await screen.findByRole('button', { name: TOPICS_BUTTON }))
  await userEvent.click(button(name))
}

/** A reply the test sends when it wants to. */
function heldReply() {
  let send: (reply: Reply) => void = () => {}
  const reply = new Promise<Reply>((resolve) => (send = resolve))
  return { route: () => reply, answer: (status: number, body: unknown) => act(async () => send([status, body])) }
}

test('reader asks for less of an event and takes it back', async () => {
  const fetchMock = openTopics()
  await userEvent.click(await screen.findByRole('button', { name: TOPICS_BUTTON }))
  await userEvent.click(button('Méně takových'))
  expect((await screen.findByText('Příště méně: hokej, sparta praha.')).getAttribute('role')).toBe('status')
  expect(JSON.parse(fetchMock.mock.calls.at(-1)![1]!.body as string)).toEqual({ direction: 'less' })
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()
  expect(queryButton(TOPICS_BUTTON)).toBeNull()

  await userEvent.click(button('Zpět'))
  expect(await screen.findByRole('button', { name: TOPICS_BUTTON })).toBeTruthy()
  expect(JSON.parse(fetchMock.mock.calls.at(-1)![1]!.body as string)).toEqual({ direction: 'more' })
  expect(screen.queryByText(/Příště/)).toBeNull()
  // The list is not loaded again.
  expect(fetchMock.mock.calls.filter(([url]) => url === '/api/events')).toHaveLength(1)
})

test('nothing is claimed when the server refuses the action', async () => {
  openTopics({ [PREFER]: [500, null] })
  await choose('Více takových')

  expect((await screen.findByRole('alert')).textContent).toBe(PREFER_FAILED)
  expect(screen.queryByText(/Příště/)).toBeNull()
  expect(button(TOPICS_BUTTON).getAttribute('aria-expanded')).toBe('false')
  await userEvent.click(button(TOPICS_BUTTON))
  expect(screen.queryByRole('alert')).toBeNull()
  expect(button('Méně takových')).toBeTruthy()
})

test('event without topics offers no actions', async () => {
  openTopics({ 'GET /api/events': [200, [{ ...event, topics: [] }]] })
  expect(await screen.findByRole('button', { name: 'Přečteno' })).toBeTruthy()
  expect(queryButton(TOPICS_BUTTON)).toBeNull()
})

test('an overview cached before events had topics is still shown', async () => {
  const { topics: _, ...cached } = event
  openTopics({ 'GET /api/events': [200, [cached]] })
  expect(await screen.findByRole('link', { name: event.title })).toBeTruthy()
  expect(button('Přečteno')).toBeTruthy()
  expect(queryButton(TOPICS_BUTTON)).toBeNull()
})

test('the menu closes without sending anything', async () => {
  const fetchMock = openTopics()
  const toggle = await screen.findByRole('button', { name: TOPICS_BUTTON })
  expect(toggle.getAttribute('aria-expanded')).toBe('false')

  await userEvent.click(toggle)
  expect(toggle.getAttribute('aria-expanded')).toBe('true')
  await userEvent.click(toggle)

  expect(toggle.getAttribute('aria-expanded')).toBe('false')
  expect(queryButton('Více takových')).toBeNull()
  expect(queryButton('Méně takových')).toBeNull()
  expect(posts(fetchMock)).toHaveLength(0)
})

test('every action says which event it belongs to', async () => {
  openTopics()
  const describedBy = (name: string) => document.getElementById(button(name).getAttribute('aria-describedby')!)!.textContent
  await userEvent.click(await screen.findByRole('button', { name: TOPICS_BUTTON }))
  for (const name of [TOPICS_BUTTON, 'Více takových', 'Méně takových']) {
    expect(describedBy(name)).toBe(event.title)
    expect(button(name).getAttribute('type')).toBe('button')
  }

  await userEvent.click(button('Méně takových'))
  await screen.findByRole('button', { name: 'Zpět' })
  expect(describedBy('Zpět')).toBe(event.title)
})

test('a failing return claims nothing', async () => {
  const replies: Reply[] = [[200, moreAnswer], [500, null]]
  const fetchMock = openTopics({ [PREFER]: async () => replies.shift()! })
  await choose('Více takových')
  expect(await screen.findByText('Příště více: hokej, sparta praha.')).toBeTruthy()

  await userEvent.click(button('Zpět'))

  expect((await screen.findByRole('alert')).textContent).toBe(PREFER_FAILED)
  expect(JSON.parse(fetchMock.mock.calls.at(-1)![1]!.body as string)).toEqual({ direction: 'less' })
  expect(screen.queryByText(/Příště/)).toBeNull()
  expect(queryButton('Zpět')).toBeNull()
  expect(button(TOPICS_BUTTON)).toBeTruthy()
})

test('an answer that moved nothing claims nothing', async () => {
  openTopics({ [PREFER]: [200, []] })
  await choose('Méně takových')

  expect(await screen.findByRole('button', { name: TOPICS_BUTTON })).toBeTruthy()
  expect(queryButton('Méně takových')).toBeNull()
  expect(screen.queryByText(/Příště/)).toBeNull()
  expect(screen.queryByRole('alert')).toBeNull()
})

test('a second tap while the server has not answered sends nothing', async () => {
  const first = heldReply()
  const second = heldReply()
  const replies = [first, second]
  const fetchMock = openTopics({ [PREFER]: () => replies.shift()!.route() })
  await choose('Méně takových')
  await userEvent.click(button('Méně takových'))
  await userEvent.click(button('Více takových'))
  await userEvent.click(button(TOPICS_BUTTON))
  expect(posts(fetchMock)).toHaveLength(1)

  await first.answer(200, lessAnswer)
  await userEvent.dblClick(button('Zpět'))
  expect(posts(fetchMock)).toHaveLength(2)

  await second.answer(200, moreAnswer)
  expect(button(TOPICS_BUTTON)).toBeTruthy()
})

test('focus follows what the reader does', async () => {
  openTopics()
  const toggle = await screen.findByRole('button', { name: TOPICS_BUTTON })
  expect(document.activeElement).toBe(document.body)

  // Closing with focus inside the menu. Unlike userEvent, fireEvent does not focus what it clicks, like a mouse in Safari.
  await userEvent.click(toggle)
  button('Méně takových').focus()
  fireEvent.click(toggle)
  expect(document.activeElement).toBe(toggle)

  await choose('Méně takových')
  expect(document.activeElement).toBe(await screen.findByRole('button', { name: 'Zpět' }))

  await userEvent.click(button('Zpět'))
  expect(document.activeElement).toBe(await screen.findByRole('button', { name: TOPICS_BUTTON }))
})

test('focus returns to the button after a failure', async () => {
  openTopics({ [PREFER]: [500, null] })
  await choose('Méně takových')

  await screen.findByRole('alert')
  expect(document.activeElement).toBe(button(TOPICS_BUTTON))
})

test('a late answer does not take focus away from elsewhere', async () => {
  const held = heldReply()
  openTopics({ [PREFER]: held.route })
  await choose('Méně takových')
  const search = screen.getByLabelText('Hledat v událostech')
  search.focus()

  await held.answer(200, lessAnswer)

  expect(button('Zpět')).toBeTruthy()
  expect(document.activeElement).toBe(search)
})
