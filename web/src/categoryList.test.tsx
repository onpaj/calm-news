import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import type { Profile } from './api'
import { open, profile } from './testSupport'

const ROW_HEIGHT = 40

/** Names of the categories from the top. */
const rows = () => screen.getAllByRole('button', { name: /^Přesunout / }).map((handle) => handle.getAttribute('aria-label')!.replace('Přesunout ', ''))
const handle = (label: string) => screen.findByRole('button', { name: `Přesunout ${label}` })
const openMenu = async (label: string) => {
  await userEvent.click(await handle(label))
  return within(screen.getByRole('group', { name: `Přesunout ${label}` }))
}
const isUnavailable = (button: HTMLElement) => button.getAttribute('aria-disabled') === 'true'

const withOrder = (...categoryOrder: string[]): Profile => ({ ...profile, thresholds: { ...profile.thresholds, categoryOrder } })
const openSettings = (body: Profile) => open('/nastaveni', { 'GET /api/profile': [200, body], 'PUT /api/profile': [200, body] })

/** Sends a key the way the browser does and lets the sensor, which listens from the next task, catch up. */
const press = async (element: Element, code: string) => {
  fireEvent.keyDown(element, { code, key: code })
  await act(() => new Promise((resolve) => setTimeout(resolve, 20)))
}

beforeEach(() => {
  // jsdom has no layout. Rows are given the places they would have under each other.
  vi.spyOn(Element.prototype, 'getBoundingClientRect').mockImplementation(function (this: Element) {
    const row = this.closest('li')
    const index = row?.parentElement ? [...row.parentElement.children].indexOf(row) : 0
    return new DOMRect(0, index * ROW_HEIGHT, 300, ROW_HEIGHT)
  })
})
afterEach(() => vi.restoreAllMocks())

test('keyboard moves a category up and the new order is saved', async () => {
  const fetchMock = openSettings(withOrder('economy', 'justice', 'sport'))
  const sport = await handle('Sport')
  sport.focus()
  await press(sport, 'Space')
  await press(sport, 'ArrowUp')
  await press(sport, 'ArrowUp')
  await press(sport, 'Space')
  await waitFor(() => expect(rows().slice(0, 3)).toEqual(['Sport', 'Ekonomika', 'Justice']))

  await userEvent.click(screen.getByRole('button', { name: 'Uložit nastavení' }))
  await screen.findByText('Uloženo.')
  const { thresholds } = JSON.parse(fetchMock.mock.calls.at(-1)![1]!.body as string) as Profile
  expect(thresholds.categoryOrder.slice(0, 3)).toEqual(['sport', 'economy', 'justice'])
  expect(new Set(thresholds.categoryOrder).size).toBe(16)
})

test('keyboard move is announced in Czech with the position', async () => {
  openSettings(withOrder('economy', 'sport'))
  const sport = await handle('Sport')
  sport.focus()
  await press(sport, 'Space')
  expect(screen.getByText('Sport: zvednuto, 2. místo z 16.')).toBeTruthy()
  await press(sport, 'ArrowUp')
  expect(screen.getByText('Sport: 1. místo z 16.')).toBeTruthy()
  await press(sport, 'Space')
  expect(screen.getByText('Sport: přesunuto na 1. místo z 16.')).toBeTruthy()
})

test('Escape leaves the order as it was', async () => {
  openSettings(withOrder('economy', 'sport'))
  const sport = await handle('Sport')
  sport.focus()
  await press(sport, 'Space')
  await press(sport, 'ArrowUp')
  await press(sport, 'Escape')
  expect(screen.getByText('Sport: přesun zrušen, zůstává na 2. místě z 16.')).toBeTruthy()
  expect(rows().slice(0, 2)).toEqual(['Ekonomika', 'Sport'])
})

test.each([
  ['Výš', ['Ekonomika', 'Sport', 'Justice'], 2],
  ['Níž', ['Ekonomika', 'Justice', 'Kultura', 'Sport'], 4],
  ['Na začátek', ['Sport', 'Ekonomika', 'Justice', 'Kultura'], 1],
])('pressing the handle offers %s, which moves the category and announces it', async (name, expected, position) => {
  openSettings(withOrder('economy', 'justice', 'sport', 'culture'))
  const menu = await openMenu('Sport')
  await userEvent.click(menu.getByRole('button', { name }))
  expect(rows().slice(0, expected.length)).toEqual(expected)
  expect(screen.getByText(`Sport: přesunuto na ${position}. místo z 16.`)).toBeTruthy()
})

test('menu moves a category to the end and then offers no way down', async () => {
  openSettings(withOrder('economy', 'sport'))
  const menu = await openMenu('Sport')
  await userEvent.click(menu.getByRole('button', { name: 'Na konec' }))
  expect(rows().at(-1)).toBe('Sport')
  expect(['Výš', 'Níž', 'Na začátek', 'Na konec'].map((name) => isUnavailable(menu.getByRole('button', { name })))).toEqual([false, true, false, true])

  await userEvent.click(menu.getByRole('button', { name: 'Níž' }))
  expect(rows().at(-1)).toBe('Sport')
})

test('first category cannot go up', async () => {
  openSettings(withOrder('sport'))
  const menu = await openMenu('Sport')
  expect(['Výš', 'Níž', 'Na začátek', 'Na konec'].map((name) => isUnavailable(menu.getByRole('button', { name })))).toEqual([true, false, true, false])
})

test('only one menu is open and the handle closes it', async () => {
  openSettings(withOrder('economy', 'sport'))
  await openMenu('Ekonomika')
  await openMenu('Sport')
  expect(screen.queryByRole('group', { name: 'Přesunout Ekonomika' })).toBeNull()
  await userEvent.click(await handle('Sport'))
  expect(screen.queryByRole('group', { name: 'Přesunout Sport' })).toBeNull()
})

test('hidden category stays in the list and can be moved', async () => {
  const shown = withOrder('economy', 'sport')
  openSettings({ ...shown, thresholds: { ...shown.thresholds, categories: { sport: 0 } } })
  const menu = await openMenu('Sport')
  await userEvent.click(menu.getByRole('button', { name: 'Výš' }))
  expect(rows()[0]).toBe('Sport')
  expect(screen.getByLabelText<HTMLSelectElement>('Sport').value).toBe('0')
})
