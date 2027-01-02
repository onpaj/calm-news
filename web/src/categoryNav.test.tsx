import { cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { App } from './App'
import type { EventSummary } from './api'
import { forgetOverview } from './overviewMemory'

const event = (id: number, category: string): EventSummary => ({
  id, title: `Událost ${id}`, summary: 'Shrnutí.', category, significance: 7, sensationalism: 3, negativity: 5, sourceCount: 3, articleCount: 4,
  verdict: 'confirmed', lastArticleAt: '2027-01-04T05:00:00Z', isRead: false, topics: [],
})
const events = [event(1, 'sport'), event(2, 'economy'), event(3, 'economy'), event(4, '')]

const findList = () => screen.findByRole('navigation', { name: 'Přejít na kategorii' })
const queryList = () => screen.queryByRole('navigation', { name: 'Přejít na kategorii' })
const names = (list: HTMLElement) => within(list).getAllByRole('button').map((button) => button.textContent)

beforeEach(() => {
  vi.stubGlobal('fetch', vi.fn(async (_url: string, init?: RequestInit) =>
    init?.method === 'PUT' ? new Response(null, { status: 204 }) : new Response(JSON.stringify(events)),
  ))
  // Missing in jsdom.
  Element.prototype.scrollIntoView = vi.fn()
  render(<MemoryRouter><App /></MemoryRouter>)
})

afterEach(() => {
  cleanup()
  forgetOverview()
  vi.unstubAllGlobals()
  Reflect.deleteProperty(Element.prototype, 'scrollIntoView')
})

test('lists the categories in the order of the sections', async () => {
  expect(names(await findList())).toEqual(['Sport', 'Ekonomika', 'Ostatní'])
})

test('is hidden while a category is filtered', async () => {
  await findList()
  await userEvent.selectOptions(screen.getByLabelText('Kategorie'), 'Ekonomika')
  await screen.findByText('Víc toho k hledání není.')
  expect(queryList()).toBeNull()
})

test('is hidden while searching', async () => {
  await findList()
  await userEvent.type(screen.getByLabelText('Hledat v událostech'), 'rozpočet{Enter}')
  await screen.findByText('Víc toho k hledání není.')
  expect(queryList()).toBeNull()
})

test('category leaves the list with its last unread event', async () => {
  const list = await findList()
  const sport = screen.getByRole('region', { name: 'Sport' })
  await userEvent.click(within(sport).getByRole('button', { name: /Přečteno/ }))
  expect(names(list)).toEqual(['Ekonomika', 'Ostatní'])
})

test('jump scrolls to the section and moves the focus to its heading', async () => {
  const list = await findList()
  await userEvent.click(within(list).getByRole('button', { name: 'Ekonomika' }))
  expect(vi.mocked(Element.prototype.scrollIntoView).mock.contexts).toEqual([screen.getByRole('region', { name: 'Ekonomika' })])
  expect(document.activeElement).toBe(screen.getByRole('heading', { name: 'Ekonomika' }))
  expect(within(list).getByRole('button', { name: 'Ekonomika' }).getAttribute('aria-current')).toBe('true')
})
