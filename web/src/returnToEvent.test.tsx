import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { StrictMode, type MouseEvent } from 'react'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { App } from './App'
import type { EventDetail, EventSummary, Profile } from './api'
import { forgetOverview, isPlainClick, recallOverview, rememberOverview, type OverviewSnapshot } from './overviewMemory'
import { stubPointer } from './testSupport'

// With a mouse there are no swipes and no menu, see topicButtons.test.tsx.
beforeEach(() => {
  stubPointer(false)
})

const event: EventDetail & EventSummary = {
  id: 7, title: 'Vláda schválila rozpočet', summary: 'Shrnutí.', category: 'economy', significance: 7, sensationalism: 3, negativity: 5, sourceCount: 3, articleCount: 4,
  verdict: 'confirmed', lastArticleAt: '2027-01-01T05:00:00Z', isRead: false, topics: ['hokej'], review: null, articles: [],
}
const other: EventDetail & EventSummary = { ...event, id: 8, title: 'Inflace zpomalila' }
const profile: Profile = {
  name: '', digestEmail: null, digestHour: 7, accessKey: 'klic',
  thresholds: { minSignificance: 5, maxSensationalism: 7, maxNegativity: 10, categories: {}, categoryOrder: [] },
}
const snapshot: OverviewSnapshot = { locationKey: 'key', filter: { q: '', category: '', includeRead: false }, events: [event], doneActions: new Map(), scrollY: 0, top: 0 }

const SCROLL_Y = 840
const SEARCH = new URLSearchParams({ q: 'rozpočet' })

type Reply = [number, unknown]
type Routes = Record<string, Reply | (() => Promise<Reply>)>

const baseRoutes: Routes = {
  'GET /api/events': [200, [event, other]],
  'GET /api/events/7': [200, event],
  'GET /api/events/8': [200, other],
}

const scrollTo = vi.fn()

function open(path: string, routes: Routes = {}, isStrict = false) {
  const all = { ...baseRoutes, ...routes }
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    const route = all[`${init?.method ?? 'GET'} ${url}`] ?? [404, null]
    const [status, body] = typeof route === 'function' ? await route() : route
    return new Response(status === 204 ? null : JSON.stringify(body), { status })
  })
  vi.stubGlobal('fetch', fetchMock)
  const app = <MemoryRouter initialEntries={[path]}><App /></MemoryRouter>
  render(isStrict ? <StrictMode>{app}</StrictMode> : app)
  /** How many times the list was asked for, with whatever filter. */
  return () => fetchMock.mock.calls.filter(([url, init]) => /^\/api\/events(\?|$)/.test(url) && (init?.method ?? 'GET') === 'GET').length
}

const eventLink = (title = event.title) => screen.getByRole('link', { name: title })

async function openEvent(title = event.title) {
  const link = await screen.findByRole('link', { name: title })
  vi.stubGlobal('scrollY', SCROLL_Y)
  await userEvent.click(link)
  await screen.findByRole('heading', { level: 1, name: title })
}

const backAboveTitle = () => userEvent.click(within(screen.getByRole('main')).getByRole('link', { name: 'Přehled' }))
const backInHeader = () => userEvent.click(within(screen.getByRole('banner')).getByRole('link', { name: 'Přehled' }))

beforeEach(() => {
  vi.stubGlobal('scrollTo', scrollTo)
})

afterEach(() => {
  cleanup()
  forgetOverview()
  scrollTo.mockReset()
  vi.unstubAllGlobals()
})

test('link above the title returns to the same place without loading', async () => {
  const listRequests = open('/')
  await openEvent()
  await backAboveTitle()

  expect(eventLink()).toBeTruthy()
  expect(listRequests()).toBe(1)
  expect(scrollTo).toHaveBeenCalledWith(0, SCROLL_Y)
  expect(document.querySelector('.rise')).toBeNull()
})

test('returning makes no request when effects run twice, as in the real app', async () => {
  const listRequests = open('/', {}, true)
  await openEvent()
  const before = listRequests()
  await backAboveTitle()

  expect(eventLink()).toBeTruthy()
  expect(listRequests()).toBe(before)
})

test('returning keeps the search and the category', async () => {
  const listRequests = open('/', {
    [`GET /api/events?${SEARCH}`]: [200, [event]],
    [`GET /api/events?${SEARCH}&category=economy`]: [200, [event]],
  })
  await userEvent.type(screen.getByLabelText('Hledat v událostech'), 'rozpočet{Enter}')
  await userEvent.selectOptions(screen.getByLabelText('Kategorie'), 'economy')
  await openEvent()
  const before = listRequests()
  await backAboveTitle()

  expect(screen.getByLabelText<HTMLInputElement>('Hledat v událostech').value).toBe('rozpočet')
  expect(screen.getByLabelText<HTMLSelectElement>('Kategorie').value).toBe('economy')
  expect(screen.getByRole('heading', { level: 2, name: event.title })).toBeTruthy()
  expect(listRequests()).toBe(before)
})

test('filter changed after returning and set back loads events', async () => {
  open('/', { 'GET /api/events?category=sport': [200, []] })
  await openEvent()
  await backAboveTitle()
  await userEvent.selectOptions(screen.getByLabelText('Kategorie'), 'sport')
  await screen.findByText(/Nic takového/)
  await userEvent.selectOptions(screen.getByLabelText('Kategorie'), '')

  expect(await screen.findByRole('link', { name: event.title })).toBeTruthy()
  expect(document.querySelector('.rise')).not.toBeNull()
})

test('link in the header loads a fresh overview', async () => {
  const listRequests = open('/')
  await openEvent()
  scrollTo.mockClear()
  await backInHeader()

  expect(await screen.findByRole('link', { name: event.title })).toBeTruthy()
  expect(listRequests()).toBe(2)
  expect(scrollTo).not.toHaveBeenCalled()
})

test('link in the header of a restored overview loads it again', async () => {
  const listRequests = open('/')
  await openEvent()
  await backAboveTitle()
  await backInHeader()

  expect(await screen.findByRole('link', { name: event.title })).toBeTruthy()
  expect(listRequests()).toBe(2)
})

test.each([
  ['category', () => userEvent.selectOptions(screen.getByLabelText('Kategorie'), 'sport')],
  ['search', () => userEvent.type(screen.getByLabelText('Hledat v událostech'), 'rozpočet{Enter}')],
  ['read events', () => userEvent.click(screen.getByLabelText('Zobrazit přečtené'))],
])('changing the filter (%s) after returning forgets the overview', async (_, change) => {
  open('/')
  await openEvent()
  await backAboveTitle()
  expect(recallOverview('default')).toBeDefined()
  await change()

  expect(recallOverview('default')).toBeUndefined()
})

test('event opened directly links to a fresh overview', async () => {
  const listRequests = open('/udalost/7')
  await screen.findByRole('heading', { level: 1, name: event.title })
  await backAboveTitle()

  expect(await screen.findByRole('link', { name: event.title })).toBeTruthy()
  expect(listRequests()).toBe(1)
})

test('opening an event in a new tab remembers nothing', async () => {
  const plain = { button: 0, ctrlKey: false, metaKey: false, shiftKey: false, altKey: false } as MouseEvent
  expect(isPlainClick(plain)).toBe(true)
  for (const change of [{ ctrlKey: true }, { metaKey: true }, { shiftKey: true }, { altKey: true }, { button: 1 }]) {
    expect(isPlainClick({ ...plain, ...change })).toBe(false)
  }

  open('/')
  const link = await screen.findByRole('link', { name: event.title })
  // jsdom cannot open tabs and would complain.
  const stay = (click: Event) => click.preventDefault()
  window.addEventListener('click', stay)
  fireEvent.click(link, { ctrlKey: true })
  window.removeEventListener('click', stay)

  expect(recallOverview('default')).toBeUndefined()
})

test('event marked as read stays hidden after returning', async () => {
  const listRequests = open('/', { 'PUT /api/events/7/read': [204, null] })
  await screen.findByRole('link', { name: event.title })
  await userEvent.click(screen.getAllByRole('button', { name: 'Přečteno' })[0]!)
  await openEvent(other.title)
  await backAboveTitle()

  expect(screen.queryByRole('link', { name: event.title })).toBeNull()
  expect(eventLink(other.title)).toBeTruthy()
  expect(listRequests()).toBe(1)
})

test('refused read mark loads the overview again', async () => {
  let refuse = () => {}
  const listRequests = open('/', {
    'PUT /api/events/7/read': () => new Promise<Reply>((resolve) => (refuse = () => resolve([500, null]))),
  })
  await screen.findByRole('link', { name: event.title })
  await userEvent.click(screen.getAllByRole('button', { name: 'Přečteno' })[0]!)
  await openEvent(other.title)
  await act(async () => {
    refuse()
    await new Promise((resolve) => setTimeout(resolve))
  })
  await backAboveTitle()

  expect(await screen.findByRole('link', { name: event.title })).toBeTruthy()
  expect(listRequests()).toBe(2)
})

test('marking an event forgets an older snapshot', async () => {
  open('/', { 'PUT /api/events/7/read': [204, null] })
  await screen.findByRole('link', { name: event.title })
  rememberOverview(snapshot)
  await userEvent.click(screen.getAllByRole('button', { name: 'Přečteno' })[0]!)

  expect(recallOverview(snapshot.locationKey)).toBeUndefined()
})

test('saving settings forgets the overview', async () => {
  open('/nastaveni', { 'GET /api/profile': [200, profile], 'PUT /api/profile': [200, profile] })
  const button = await screen.findByRole('button', { name: 'Uložit nastavení' })
  rememberOverview(snapshot)
  await userEvent.click(button)
  await screen.findByText('Uloženo.')

  expect(recallOverview(snapshot.locationKey)).toBeUndefined()
})

test('save with a lost answer forgets the overview too', async () => {
  open('/nastaveni', { 'GET /api/profile': [200, profile], 'PUT /api/profile': () => Promise.reject(new TypeError('Failed to fetch')) })
  const button = await screen.findByRole('button', { name: 'Uložit nastavení' })
  rememberOverview(snapshot)
  await userEvent.click(button)
  await screen.findByText(/Nejde se spojit/)

  expect(recallOverview(snapshot.locationKey)).toBeUndefined()
})

const PREFER = 'POST /api/events/7/preference'
const lessButton = () => screen.findByRole('button', { name: 'Méně takových' })

async function askForLess() {
  const item = (await screen.findByRole('link', { name: event.title })).closest('li')!
  await userEvent.click(within(item).getByRole('button', { name: 'Více nebo méně takových' }))
  await userEvent.click(await lessButton())
  await screen.findByText('Příště méně: hokej.')
}

test('returning keeps what the reader asked for and the way back', async () => {
  open('/', { [PREFER]: [200, [{ keyword: 'hokej', level: -1 }]] })
  await askForLess()
  await openEvent(other.title)
  await backAboveTitle()

  expect(screen.getByText('Příště méně: hokej.')).toBeTruthy()
  await userEvent.click(screen.getByRole('button', { name: 'Zpět' }))
  await vi.waitFor(() => expect(screen.queryByText('Příště méně: hokej.')).toBeNull())

  await openEvent(other.title)
  await backAboveTitle()
  expect(screen.queryByText('Příště méně: hokej.')).toBeNull()
})

test('a fresh overview does not repeat what the reader asked for', async () => {
  open('/', { [PREFER]: [200, [{ keyword: 'hokej', level: -1 }]] })
  await askForLess()
  await openEvent(other.title)
  await backInHeader()

  await screen.findByRole('link', { name: event.title })
  expect(screen.queryByText('Příště méně: hokej.')).toBeNull()
})
