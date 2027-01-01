import { act, cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { App } from './App'
import type { EventDetail } from './api'
import { forgetOverview } from './overviewMemory'

const first: EventDetail = {
  id: 7, title: 'Vláda schválila rozpočet', summary: 'Shrnutí.', category: 'economy', significance: 7, sourceCount: 3, articleCount: 4,
  verdict: 'confirmed', lastArticleAt: '2027-01-01T05:00:00Z', isRead: false, review: null, articles: [],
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

test('event marked in the detail is gone from the restored overview and its neighbours stay', async () => {
  const { listRequests } = open('/', { 'PUT /api/events/8/read': [204, null] })
  await openEvent(second)
  await press('Přečteno')
  expect(screen.getByRole('link', { name: 'Předchozí' })).toBeTruthy()
  await step('Další')
  await title(third)
  await back()

  expect(screen.queryByRole('link', { name: second.title })).toBeNull()
  expect(screen.getByRole('link', { name: first.title })).toBeTruthy()
  expect(listRequests()).toBe(1)
})

test('event returned to unread in the detail is in the overview again', async () => {
  const { listRequests } = open('/', { 'PUT /api/events/7/read': [204, null], 'DELETE /api/events/7/read': [204, null] })
  await openEvent(first)
  await press('Přečteno')
  await press('Vrátit mezi nepřečtené')
  await back()

  expect(screen.getByRole('link', { name: first.title })).toBeTruthy()
  expect(listRequests()).toBe(1)
})

test('refused mark is taken back, says so and the overview loads again', async () => {
  const { listRequests } = open('/', { 'PUT /api/events/7/read': [500, null] })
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

test('mark refused after stepping on is announced at the next event, until the reader steps again', async () => {
  const put = heldBack(500)
  open('/', { 'PUT /api/events/7/read': put.reply })
  await openEvent(first)
  await press('Přečteno')
  await step('Další')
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
  open('/', { 'PUT /api/events/7/read': put.reply, 'DELETE /api/events/7/read': del.reply })
  await openEvent(first)
  await press('Přečteno')
  await press('Vrátit mezi nepřečtené')
  await back()
  await put.settle()
  await del.settle()

  expect(screen.getByRole('link', { name: first.title })).toBeTruthy()
})
