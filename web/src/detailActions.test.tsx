import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { App } from './App'
import type { EventDetail } from './api'
import { SHAPES } from './components/Pictogram'
import { forgetOverview } from './overviewMemory'

const first: EventDetail = {
  id: 7, title: 'Vláda schválila rozpočet', summary: 'Shrnutí.', category: 'economy', significance: 7, sourceCount: 3, articleCount: 4,
  verdict: 'confirmed', lastArticleAt: '2027-01-01T05:00:00Z', isRead: false, sensationalism: 2, negativity: 3, review: null, articles: [],
}
const second: EventDetail = { ...first, id: 8, title: 'Inflace zpomalila', verdict: null }
const third: EventDetail = { ...first, id: 9, title: 'Koruna posílila' }

type Reply = [number, unknown]
type Routes = Record<string, Reply | (() => Promise<Reply>)>

const baseRoutes: Routes = {
  'GET /api/events': [200, [first, second, third]],
  'GET /api/events/7': [200, first],
  'GET /api/events/8': [200, second],
  'GET /api/events/9': [200, third],
}

const scrollTo = vi.fn()

function open(path: string, routes: Routes = {}) {
  const all = { ...baseRoutes, ...routes }
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    const route = all[`${init?.method ?? 'GET'} ${url}`] ?? [404, null]
    const [status, body] = typeof route === 'function' ? await route() : route
    return new Response(status === 204 ? null : JSON.stringify(body), { status })
  })
  vi.stubGlobal('fetch', fetchMock)
  render(<MemoryRouter initialEntries={[path]}><App /></MemoryRouter>)
  return {
    listRequests: () => fetchMock.mock.calls.filter(([url]) => url === '/api/events').length,
    sent: (method: string) => fetchMock.mock.calls.filter(([, init]) => init?.method === method).map(([url, init]) => [url, init?.body]),
  }
}

const title = (event: EventDetail) => screen.findByRole('heading', { level: 1, name: event.title })
const openEvent = async (event: EventDetail) => {
  await userEvent.click(await screen.findByRole('link', { name: event.title }))
  await title(event)
}
const step = (name: 'Předchozí' | 'Další') => userEvent.click(screen.getByRole('link', { name }))
const press = (name: string) => userEvent.click(screen.getByRole('button', { name }))
const back = () => userEvent.click(within(screen.getByRole('main')).getByRole('link', { name: 'Přehled' }))

beforeEach(() => {
  vi.stubGlobal('scrollTo', scrollTo)
})

afterEach(() => {
  cleanup()
  forgetOverview()
  scrollTo.mockReset()
  vi.unstubAllGlobals()
})

test('detail steps through the events of the overview and ends at both ends', async () => {
  open('/')
  await openEvent(first)
  expect(screen.queryByRole('link', { name: 'Předchozí' })).toBeNull()

  await step('Další')
  await title(second)
  expect(scrollTo).toHaveBeenLastCalledWith(0, 0)
  await step('Další')
  await title(third)
  expect(screen.queryByRole('link', { name: 'Další' })).toBeNull()

  await step('Předchozí')
  expect(await title(second)).toBeTruthy()
})

const drawing = (control: HTMLElement) => control.querySelector('svg path')?.getAttribute('d')

test('previous and next are pictograms alone, named for screen readers and in a tooltip', async () => {
  open('/')
  await openEvent(second)
  const previous = screen.getByRole('link', { name: 'Předchozí' })
  const next = screen.getByRole('link', { name: 'Další' })

  expect([drawing(previous), previous.textContent, previous.title]).toEqual([SHAPES.previous, '', 'Předchozí'])
  expect([drawing(next), next.textContent, next.title]).toEqual([SHAPES.next, '', 'Další'])
})

test('overview link and read button have a pictogram next to the word', async () => {
  open('/udalost/7', { 'PUT /api/events/7/read': [204, null] })
  await title(first)
  const overview = within(screen.getByRole('main')).getByRole('link', { name: 'Přehled' })
  expect([drawing(overview), overview.textContent]).toEqual([SHAPES.overview, 'Přehled'])
  const markRead = screen.getByRole('button', { name: 'Přečteno' })
  expect([drawing(markRead), markRead.textContent]).toEqual([SHAPES.markRead, 'Přečteno'])
  await press('Přečteno')

  const markUnread = screen.getByRole('button', { name: 'Vrátit mezi nepřečtené' })
  expect([drawing(markUnread), markUnread.textContent]).toEqual([SHAPES.markUnread, 'Vrátit mezi nepřečtené'])
})

test('event opened from the overview starts at its top', async () => {
  open('/')
  await openEvent(first)

  expect(scrollTo).toHaveBeenLastCalledWith(0, 0)
})

test('event opened by address leaves scrolling to the browser', async () => {
  open('/udalost/7')
  await title(first)

  expect(scrollTo).not.toHaveBeenCalled()
})

test('overview is one step back however many events were stepped through', async () => {
  const { listRequests } = open('/')
  await openEvent(first)
  await step('Další')
  await title(second)
  await step('Další')
  await title(third)
  await back()

  expect(screen.getByRole('link', { name: first.title })).toBeTruthy()
  expect(listRequests()).toBe(1)
})

test('stepping skips events hidden in the overview as read', async () => {
  open('/', { 'PUT /api/events/8/read': [204, null] })
  await screen.findByRole('link', { name: second.title })
  await userEvent.click(screen.getAllByRole('button', { name: 'Přečteno' })[1]!)
  await openEvent(first)
  await step('Další')

  expect(await title(third)).toBeTruthy()
})

test('event opened directly can be marked as read but has no neighbours', async () => {
  const { sent } = open('/udalost/7', { 'PUT /api/events/7/read': [204, null] })
  await title(first)
  expect(screen.queryByRole('link', { name: 'Předchozí' })).toBeNull()
  expect(screen.queryByRole('link', { name: 'Další' })).toBeNull()

  await press('Přečteno')
  expect(screen.getByRole('button', { name: 'Vrátit mezi nepřečtené' })).toBeTruthy()
  expect(sent('PUT')).toEqual([['/api/events/7/read', JSON.stringify({ verdict: 'confirmed' })]])
})

test('read event can be returned to unread in the detail', async () => {
  const { sent } = open('/udalost/7', { 'GET /api/events/7': [200, { ...first, isRead: true }], 'DELETE /api/events/7/read': [204, null] })
  await title(first)
  await press('Vrátit mezi nepřečtené')

  expect(screen.getByRole('button', { name: 'Přečteno' })).toBeTruthy()
  expect(sent('DELETE')).toHaveLength(1)
})

test('marking goes to the top of the next event, one step from the overview', async () => {
  const { sent } = open('/', { 'PUT /api/events/7/read': [204, null] })
  await openEvent(first)
  await press('Přečteno')

  await title(second)
  expect(scrollTo).toHaveBeenLastCalledWith(0, 0)
  expect(sent('PUT')).toHaveLength(1)
  expect(screen.getByRole('button', { name: 'Přečteno' })).toBeTruthy()
  await back()
  expect(screen.getByRole('link', { name: second.title })).toBeTruthy()
})

test('marking the last event stays on it', async () => {
  open('/', { 'PUT /api/events/9/read': [204, null] })
  await openEvent(third)
  await press('Přečteno')

  expect(screen.getByRole('button', { name: 'Vrátit mezi nepřečtené' })).toBeTruthy()
  expect(await title(third)).toBeTruthy()
})

test('returning an event to unread stays on it', async () => {
  open('/', { 'GET /api/events/7': [200, { ...first, isRead: true }], 'DELETE /api/events/7/read': [204, null] })
  await openEvent(first)
  await press('Vrátit mezi nepřečtené')

  expect(screen.getByRole('button', { name: 'Přečteno' })).toBeTruthy()
  expect(await title(first)).toBeTruthy()
})

test('event marked in the detail is gone from the restored overview and its neighbours stay', async () => {
  const { listRequests } = open('/', { 'PUT /api/events/8/read': [204, null] })
  await openEvent(second)
  await press('Přečteno')
  await title(third)
  expect(screen.getByRole('link', { name: 'Předchozí' })).toBeTruthy()
  await back()

  expect(screen.queryByRole('link', { name: second.title })).toBeNull()
  expect(screen.getByRole('link', { name: first.title })).toBeTruthy()
  expect(listRequests()).toBe(1)
})

test('event returned to unread in the detail is in the overview again', async () => {
  const { listRequests } = open('/', { 'GET /api/events': [200, [first]], 'PUT /api/events/7/read': [204, null], 'DELETE /api/events/7/read': [204, null] })
  await openEvent(first)
  await press('Přečteno')
  await press('Vrátit mezi nepřečtené')
  await back()

  expect(screen.getByRole('link', { name: first.title })).toBeTruthy()
  expect(listRequests()).toBe(1)
})

test('refused mark is taken back, says so and the overview loads again', async () => {
  const { listRequests } = open('/', { 'GET /api/events': [200, [first]], 'PUT /api/events/7/read': [500, null] })
  await openEvent(first)
  await press('Přečteno')

  expect((await screen.findByRole('alert')).textContent).toContain('Nepodařilo se to uložit')
  expect(screen.getByRole('button', { name: 'Přečteno' })).toBeTruthy()
  await back()
  expect(await screen.findByRole('link', { name: first.title })).toBeTruthy()
  expect(listRequests()).toBe(2)
})

test('mark refused only after returning brings the event back', async () => {
  const put = heldBack(500)
  open('/', { 'PUT /api/events/7/read': put.reply })
  await openEvent(first)
  await press('Přečteno')
  await title(second)
  await back()
  expect(screen.queryByRole('link', { name: first.title })).toBeNull()
  await put.settle()

  expect(await screen.findByRole('link', { name: first.title })).toBeTruthy()
  expect(screen.getByRole('alert')).toBeTruthy()
})

/** A request answered by the test, so that the reader can go elsewhere meanwhile. */
function heldBack(status: number) {
  let answer = () => {}
  const reply = () => new Promise<Reply>((resolve) => (answer = () => resolve([status, null])))
  const settle = () =>
    act(async () => {
      answer()
      await new Promise((resolve) => setTimeout(resolve))
    })
  return { reply, settle }
}

test('second refused mark leaves the event in the overview too', async () => {
  const put = heldBack(500)
  open('/', { 'GET /api/events': [200, [first]], 'PUT /api/events/7/read': put.reply })
  await openEvent(first)
  await press('Přečteno')
  await back()
  await put.settle()
  await press('Přečteno')
  await put.settle()

  expect(await screen.findByRole('link', { name: first.title })).toBeTruthy()
})

test('mark refused after going on is announced at the next event, until the reader steps again', async () => {
  const put = heldBack(500)
  open('/', { 'PUT /api/events/7/read': put.reply })
  await openEvent(first)
  await press('Přečteno')
  await title(second)
  await put.settle()

  expect(screen.getByRole('alert').textContent).toContain('u jiné události')
  expect(screen.getByRole('button', { name: 'Přečteno' })).toBeTruthy()
  await step('Další')
  await title(third)
  expect(screen.queryByRole('alert')).toBeNull()
})

test('mark and its return both refused after going back leave the event in the overview', async () => {
  const put = heldBack(500)
  const del = heldBack(500)
  open('/', { 'GET /api/events': [200, [first]], 'PUT /api/events/7/read': put.reply, 'DELETE /api/events/7/read': del.reply })
  await openEvent(first)
  await press('Přečteno')
  await press('Vrátit mezi nepřečtené')
  await back()
  await put.settle()
  await del.settle()

  expect(screen.getByRole('link', { name: first.title })).toBeTruthy()
})

test('refused mark is announced even when the next event does not load', async () => {
  open('/', { 'PUT /api/events/7/read': [500, null], 'GET /api/events/8': [500, null] })
  await openEvent(first)
  await press('Přečteno')

  expect(await screen.findByText(/u jiné události/)).toBeTruthy()
})
test('mark saved later does not hide that an earlier one was refused', async () => {
  const refused = heldBack(500)
  const saved = heldBack(204)
  open('/', { 'PUT /api/events/7/read': refused.reply, 'PUT /api/events/8/read': saved.reply })
  await openEvent(first)
  await press('Přečteno')
  await title(second)
  await press('Přečteno')
  await title(third)
  await refused.settle()
  await saved.settle()

  expect(screen.getByRole('alert').textContent).toContain('u jiné události')
})
test('second click of a double click does not mark the next event', async () => {
  const { sent } = open('/', { 'PUT /api/events/7/read': [204, null], 'PUT /api/events/8/read': [204, null] })
  await openEvent(first)
  await press('Přečteno')
  await title(second)
  fireEvent.click(screen.getByRole('button', { name: 'Přečteno' }), { detail: 2 })

  expect(sent('PUT')).toHaveLength(1)
  expect(await title(second)).toBeTruthy()
})
test('stepping back before the mark is saved shows the event as read', async () => {
  const put = heldBack(204)
  let isSaved = false
  open('/', {
    'GET /api/events/7': async () => [200, { ...first, isRead: isSaved }],
    'PUT /api/events/7/read': async () => {
      const reply = await put.reply()
      isSaved = true
      return reply
    },
  })
  await openEvent(first)
  await press('Přečteno')
  await title(second)
  await step('Předchozí')
  await put.settle()

  await title(first)
  expect(screen.getByRole('button', { name: 'Vrátit mezi nepřečtené' })).toBeTruthy()
})
