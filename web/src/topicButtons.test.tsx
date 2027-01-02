// "More" and "less" with a mouse, where they are buttons under the event. The touch form is in topics.test.tsx.
import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, expect, test } from 'vitest'
import { drag, event, open, stubPointer, type Reply } from './testSupport'

const TOGGLE = 'Více nebo méně takových'
const MORE = 'Více takových'
const LESS = 'Méně takových'
const PREFER = 'POST /api/events/7/preference'
const moved = (...keywords: string[]) => keywords.map((keyword) => ({ keyword, level: -1 }))

const button = (name: string) => screen.getByRole('button', { name })
const queryButton = (name: string) => screen.queryByRole('button', { name })
const findButton = (name: string) => screen.findByRole('button', { name })
const posts = (fetchMock: ReturnType<typeof open>) =>
  fetchMock.mock.calls.filter(([, init]) => init?.method === 'POST').map(([, init]) => JSON.parse(init!.body as string).direction)

function openTopics(routes: Record<string, Reply | (() => Promise<Reply>)> = {}) {
  return open('/', { 'GET /api/events': [200, [event]], [PREFER]: [200, moved('hokej', 'sparta praha')], ...routes })
}

let changePointer: ReturnType<typeof stubPointer>
beforeEach(() => {
  changePointer = stubPointer(true)
})

test('one click asks for less and "Zpět" takes it back', async () => {
  const fetchMock = openTopics()
  await userEvent.click(await findButton(LESS))

  expect(await screen.findByText('Příště méně: hokej, sparta praha.')).toBeTruthy()
  expect([queryButton(MORE), queryButton(LESS)]).toEqual([null, null])

  await userEvent.click(button('Zpět'))
  expect(await findButton(LESS)).toBeTruthy()
  expect(button(MORE)).toBeTruthy()
  expect(posts(fetchMock)).toEqual(['less', 'more'])
  expect(fetchMock.mock.calls.some(([url]) => url === '/api/events/7')).toBe(false)
})

test('the buttons replace the menu and say what they belong to and what they move', async () => {
  openTopics()
  for (const name of [MORE, LESS]) {
    const action = await findButton(name)
    expect(document.getElementById(action.getAttribute('aria-describedby')!)!.textContent).toBe(event.title)
    expect(action.title).toBe('hokej, sparta praha')
  }
  expect(queryButton(TOGGLE)).toBeNull()
})

test('event without topics has no buttons', async () => {
  openTopics({ 'GET /api/events': [200, [{ ...event, topics: [] }]] })
  await findButton('Přečteno')
  expect(queryButton(MORE)).toBeNull()
})

test.each([MORE, LESS])('after a failure "%s" stays and keeps the focus', async (name) => {
  openTopics({ [PREFER]: [500, null] })
  await userEvent.click(await findButton(name))

  expect((await screen.findByRole('alert')).textContent).toBe('Nepodařilo se to uložit. Zkus to znovu.')
  expect([button(MORE), button(LESS)]).toHaveLength(2)
  expect(document.activeElement).toBe(button(name))
})

test.each([MORE, LESS])('the focus goes from "%s" to "Zpět" and returns', async (name) => {
  openTopics()
  ;(await findButton(name)).focus()
  await userEvent.keyboard('{Enter}')
  await waitFor(() => expect(document.activeElement).toBe(button('Zpět')))

  await userEvent.keyboard('{Enter}')
  await waitFor(() => expect(document.activeElement).toBe(button(name)))
})

test('a double click sends one request', async () => {
  const fetchMock = openTopics({ [PREFER]: () => new Promise(() => {}) })
  await userEvent.dblClick(await findButton(LESS))
  expect(posts(fetchMock)).toEqual(['less'])
})

test('the second click of a double click does not use the control that has just appeared', async () => {
  const fetchMock = openTopics()
  await userEvent.click(await findButton(LESS))
  fireEvent.click(await findButton('Zpět'), { detail: 2 })
  expect(posts(fetchMock)).toEqual(['less'])

  fireEvent.click(button('Zpět'), { detail: 1 })
  fireEvent.click(await findButton(MORE), { detail: 2 })
  expect(posts(fetchMock)).toEqual(['less', 'more'])
})

test('a finger on a device with a mouse opens no strip beside the buttons', async () => {
  openTopics()
  await findButton(LESS)
  const article = screen.getByRole('article')
  drag(article, [[320, 100], [420, 100]])
  expect(screen.getAllByRole('button', { name: LESS })).toHaveLength(1)
  expect(article.parentElement!.style.transform).toBe('')
})

test('a mouse connected while the strip is open leaves only the buttons', async () => {
  changePointer(false)
  openTopics()
  await userEvent.click(await findButton(TOGGLE))
  changePointer(true)
  expect(screen.getAllByRole('button', { name: LESS })).toHaveLength(1)
  expect(screen.getByRole('article').parentElement!.style.transform).toBe('')

  // Without the mouse the strip must not come back on its own.
  changePointer(false)
  expect(button(TOGGLE).getAttribute('aria-expanded')).toBe('false')
  expect(screen.getByRole('article').parentElement!.style.transform).toBe('')
})

test('trying again takes the error away until the answer', async () => {
  const replies = [async (): Promise<Reply> => [500, null], () => new Promise<Reply>(() => {})]
  openTopics({ [PREFER]: () => replies.shift()!() })
  await userEvent.click(await findButton(LESS))
  await screen.findByRole('alert')
  await userEvent.click(button(MORE))
  expect(screen.queryByRole('alert')).toBeNull()
  expect(document.activeElement).toBe(button(MORE))
})

test('a failure leaves the focus on the other button when the reader has moved there', async () => {
  let fail: () => void = () => {}
  openTopics({ [PREFER]: () => new Promise<Reply>((resolve) => (fail = () => resolve([500, null]))) })
  await userEvent.click(await findButton(LESS))
  button(MORE).focus()
  await act(async () => fail())
  await screen.findByRole('alert')
  expect(document.activeElement).toBe(button(MORE))
})

test('the form follows the pointer and the confirmation stays', async () => {
  openTopics()
  await findButton(LESS)
  changePointer(false)
  expect(button(TOGGLE)).toBeTruthy()
  expect(queryButton(LESS)).toBeNull()

  changePointer(true)
  await userEvent.click(button(LESS))
  await findButton('Zpět')
  changePointer(false)
  expect(screen.getByText('Příště méně: hokej, sparta praha.')).toBeTruthy()
  expect(button('Zpět')).toBeTruthy()
})

test.each([
  [['hokej', 'sparta praha', 'přestup'], 'Příště méně: hokej, sparta praha, přestup.'],
  [['hokej', 'sparta praha', 'přestup', 'nhl'], 'Příště méně: hokej, sparta praha a další 2.'],
  [['hokej', 'sparta praha', 'přestup', 'nhl', 'liga', 'útočník'], 'Příště méně: hokej, sparta praha a další 4.'],
])('the confirmation of %j stays short', async (keywords, text) => {
  openTopics({ [PREFER]: [200, moved(...keywords)] })
  await userEvent.click(await findButton(LESS))
  expect(await screen.findByText(text)).toBeTruthy()
})
