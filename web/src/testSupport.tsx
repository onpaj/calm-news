// Setup shared by the test files of the app. Importing it also registers the cleanup after each test.
import { act, cleanup, fireEvent, render } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, vi } from 'vitest'
import { App } from './App'
import type { EventDetail, EventSummary, Profile } from './api'
import { forgetOverview } from './overviewMemory'

export const event: EventDetail & EventSummary = {
  id: 7, title: 'Vláda schválila rozpočet', summary: 'Shrnutí.', category: 'economy', significance: 7, sensationalism: 3, negativity: 5, sourceCount: 3, articleCount: 4,
  verdict: 'disputed', lastArticleAt: '2027-01-04T05:00:00Z', isRead: false, topics: ['hokej', 'sparta praha'],
  review: {
    claims: [{ text: 'Schodek klesne.', status: 'reported', sources: ['https://www.urad.cz/tz', 'javascript:alert(1)'] }],
    context: 'Kontext', unknowns: '', primarySourceUrl: null, hypeScore: 2, confidence: 'high', sources: [], createdAt: '2027-01-04T05:10:00Z',
  },
  articles: [{ title: 'ŠOK v rozpočtu!', url: 'https://a.cz/1', source: 'A', publishedAt: '2027-01-04T05:00:00Z' }],
}
export const profile: Profile = {
  name: '', digestEmail: null, digestHour: 7, accessKey: 'klic',
  thresholds: { minSignificance: 5, maxSensationalism: 7, maxNegativity: 10, categories: {}, categoryOrder: [] },
}

export type Reply = [number, unknown]

/** A function instead of a reply lets a test decide when, and with what, each call is answered. */
export function open(path: string, routes: Record<string, Reply | (() => Promise<Reply>)>) {
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    const route = routes[`${init?.method ?? 'GET'} ${url}`] ?? [404, null]
    const [status, body] = typeof route === 'function' ? await route() : route
    return new Response(status === 204 ? null : JSON.stringify(body), { status })
  })
  vi.stubGlobal('fetch', fetchMock)
  vi.stubGlobal('scrollTo', vi.fn())
  render(<MemoryRouter initialEntries={[path]}><App /></MemoryRouter>)
  return fetchMock
}

/** Sets whether the main pointer is a mouse. Without this, tests get the form for touch: jsdom has no matchMedia. Returns a function that changes the pointer while the page is open. */
export function stubPointer(isFineAtFirst: boolean) {
  let isFine = isFineAtFirst
  const listeners = new Set<() => void>()
  vi.stubGlobal('matchMedia', (query: string) => ({
    get matches() {
      return query === '(pointer: fine)' && isFine
    },
    addEventListener: (_type: string, listener: () => void) => listeners.add(listener),
    removeEventListener: (_type: string, listener: () => void) => listeners.delete(listener),
  }))
  return (next: boolean) =>
    act(() => {
      isFine = next
      listeners.forEach((listener) => listener())
    })
}

afterEach(() => {
  cleanup()
  forgetOverview()
  vi.unstubAllGlobals()
  vi.useRealTimers()
})

export function drag(element: Element, moves: [number, number][], pointerType = 'touch') {
  fireEvent.pointerDown(element, { pointerId: 1, pointerType, clientX: 300, clientY: 100 })
  for (const [x, y] of moves) fireEvent.pointerMove(element, { pointerId: 1, pointerType, clientX: x, clientY: y })
  const [x, y] = moves.at(-1)!
  fireEvent.pointerUp(element, { pointerId: 1, pointerType, clientX: x, clientY: y })
}
