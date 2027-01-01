import { act, fireEvent, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import { event, open, profile, type Reply } from './testSupport'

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
