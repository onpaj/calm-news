import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, expect, test } from 'vitest'
import { recallOverview, rememberOverview } from './overviewMemory'
import { drag, event, open, profile, stubPointer, type Reply } from './testSupport'

// With a mouse there are no swipes and no menu, see topicButtons.test.tsx.
beforeEach(() => {
  stubPointer(false)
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

test.each<[string, [string, number], [string, number]]>([
  ['before', ['/api/profile/topics?keyword=hokej', 500], ['/api/profile/topics', 204]],
  ['after', ['/api/profile/topics', 204], ['/api/profile/topics?keyword=hokej', 500]],
])('no alert stays when forgetting one topic fails %s everything is forgotten', async (_name, first, second) => {
  const answer = holdDeletes(openSettings())
  await userEvent.click(await forgetButton('hokej'))
  await userEvent.click(screen.getByRole('button', { name: 'Zapomenout vše' }))
  await userEvent.click(screen.getByRole('button', { name: 'Opravdu zapomenout vše' }))

  await answer(...first)
  await answer(...second)

  expect(screen.getByText(NOTHING_LEARNED)).toBeTruthy()
  expect(screen.queryByRole('alert')).toBeNull()
})

test('the digest help says what comes first inside a category', async () => {
  openSettings()
  await userEvent.click(await screen.findByRole('button', { name: 'Vysvětlení: Denní přehled e-mailem' }))
  expect(
    screen.getByText(
      /Uvnitř kategorie jsou první události s významností od 6,5, od nejvýznamnější\. Pořadí ostatních určuje významnost a tvoje volby „Více takových“ a „Méně takových“\./,
    ),
  ).toBeTruthy()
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

test('a failing return keeps what still holds and can be tried again', async () => {
  const retry = heldReply()
  const replies = [async (): Promise<Reply> => [200, moreAnswer], async (): Promise<Reply> => [500, null], retry.route]
  const fetchMock = openTopics({ [PREFER]: () => replies.shift()!() })
  await choose('Více takových')
  expect(await screen.findByText('Příště více: hokej, sparta praha.')).toBeTruthy()

  await userEvent.click(button('Zpět'))

  expect((await screen.findByRole('alert')).textContent).toBe(PREFER_FAILED)
  expect(screen.getByText('Příště více: hokej, sparta praha.')).toBeTruthy()
  expect(queryButton(TOPICS_BUTTON)).toBeNull()
  expect(document.activeElement).toBe(button('Zpět'))

  await userEvent.click(button('Zpět'))
  expect(screen.queryByRole('alert')).toBeNull()
  expect(screen.getByText('Příště více: hokej, sparta praha.')).toBeTruthy()

  await retry.answer(200, lessAnswer)
  expect(posts(fetchMock).map(([, init]) => JSON.parse(init!.body as string).direction)).toEqual(['more', 'less', 'less'])
  expect(button(TOPICS_BUTTON)).toBeTruthy()
  expect(screen.queryByText(/Příště/)).toBeNull()
  expect(screen.queryByRole('alert')).toBeNull()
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
  await waitFor(() => expect(document.activeElement).toBe(button('Zpět')))

  await userEvent.click(button('Zpět'))
  await waitFor(() => expect(document.activeElement).toBe(button(TOPICS_BUTTON)))
})

test('focus returns to the button after a failure', async () => {
  openTopics({ [PREFER]: [500, null] })
  await choose('Méně takových')

  await screen.findByRole('alert')
  await waitFor(() => expect(document.activeElement).toBe(button(TOPICS_BUTTON)))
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

const MORE = 'Více takových'
const LESS = 'Méně takových'
const SWIPE_RIGHT: [number, number][] = [[320, 100], [420, 100]]
const SWIPE_LEFT: [number, number][] = [[280, 100], [180, 100]]
const MARK_READ = 'PUT /api/events/7/read'
const puts = (fetchMock: ReturnType<typeof open>) => fetchMock.mock.calls.filter(([, init]) => init?.method === 'PUT')
const countButtons = (name: string) => screen.queryAllByRole('button', { name }).length
/** The element the finger moves. */
const shift = () => screen.getByRole('article').parentElement!.style.transform
/** Pointer down, pointer up and click, as a finger sends them. */
const tap = (target: Element) => userEvent.pointer({ keys: '[TouchA]', target })

async function openBySwipe(routes: Record<string, Reply | (() => Promise<Reply>)> = {}) {
  const fetchMock = openTopics({ [MARK_READ]: [204, null], 'GET /api/events/7': [200, event], ...routes })
  drag(await screen.findByRole('article'), SWIPE_LEFT)
  expect(button(MORE)).toBeTruthy()
  return fetchMock
}

test('swipe left opens the actions and one of them is sent', async () => {
  const fetchMock = await openBySwipe({ [PREFER]: [200, [{ keyword: 'hokej', level: 1 }]] })
  expect(shift()).toBe('translateX(-96px)')
  const strip = button(MORE).closest<HTMLElement>('[data-actions-control]')!
  expect(strip.className).toContain('right-0')
  expect(strip.style.width).toBe('96px')
  expect(posts(fetchMock)).toEqual([])

  await tap(button(MORE))

  expect(await screen.findByText('Příště více: hokej.')).toBeTruthy()
  expect(JSON.parse(posts(fetchMock)[0]![1]!.body as string)).toEqual({ direction: 'more' })
  expect(puts(fetchMock)).toEqual([])
  expect(queryButton(MORE)).toBeNull()
  expect(shift()).toBe('')
})

test.each([
  ['short swipe left', [[280, 100], [240, 100]], 'touch'],
  ['vertical drag', [[295, 160], [290, 260]], 'touch'],
  ['mouse drag left', [[280, 100], [180, 100]], 'mouse'],
] as const)('%s opens nothing', async (_name, moves, pointerType) => {
  openTopics()
  drag(await screen.findByRole('article'), moves.map(([x, y]) => [x, y]), pointerType)
  expect(queryButton(MORE)).toBeNull()
  expect(queryButton(LESS)).toBeNull()
  expect(shift()).toBe('')
})

test('content follows the finger to the left no further than the strip', async () => {
  openTopics()
  const article = await screen.findByRole('article')
  const finger = { pointerId: 1, pointerType: 'touch', clientY: 100 }
  fireEvent.pointerDown(article, { ...finger, clientX: 100 })
  fireEvent.pointerMove(article, { ...finger, clientX: 50 })
  expect(shift()).toBe('translateX(-50px)')
  fireEvent.pointerMove(article, { ...finger, clientX: -150 })
  expect(shift()).toBe('translateX(-96px)')
  // The direction is decided once: the same drag cannot turn into the right swipe.
  fireEvent.pointerMove(article, { ...finger, clientX: 200 })
  expect(shift()).toBe('')
})

test('a cancelled left drag opens nothing', async () => {
  openTopics()
  const article = await screen.findByRole('article')
  const finger = { pointerId: 1, pointerType: 'touch', clientY: 100 }
  fireEvent.pointerDown(article, { ...finger, clientX: 100 })
  fireEvent.pointerMove(article, { ...finger, clientX: -50 })
  fireEvent.pointerCancel(article, finger)
  expect(shift()).toBe('')
  expect(queryButton(MORE)).toBeNull()
})

test('a drag that turns back to the right does not mark the event read', async () => {
  const fetchMock = openTopics({ [MARK_READ]: [204, null] })
  drag(await screen.findByRole('article'), [[270, 100], [450, 100]])
  expect(queryButton(MORE)).toBeNull()
  expect(puts(fetchMock)).toEqual([])
})

test('swiping back closes the actions without marking the event read', async () => {
  const fetchMock = await openBySwipe()
  drag(screen.getByRole('article'), SWIPE_RIGHT)
  expect(queryButton(MORE)).toBeNull()
  expect(shift()).toBe('')
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()
  expect(puts(fetchMock)).toEqual([])
})

test('swiping back from one of the actions closes them and sends nothing', async () => {
  const fetchMock = await openBySwipe()
  const more = button(MORE)
  const finger = { pointerId: 1, pointerType: 'touch', clientY: 100 }
  fireEvent.pointerDown(more, { ...finger, clientX: 80 })
  fireEvent.pointerMove(more, { ...finger, clientX: 120 })
  expect(shift()).toBe('translateX(-56px)')
  fireEvent.pointerUp(more, { ...finger, clientX: 120 })
  fireEvent.click(screen.getByRole('article'))

  expect(queryButton(MORE)).toBeNull()
  expect(posts(fetchMock)).toEqual([])
  expect(puts(fetchMock)).toEqual([])
})

test('a cancelled drag back leaves the actions open', async () => {
  await openBySwipe()
  const finger = { pointerId: 1, pointerType: 'touch', clientY: 100 }
  fireEvent.pointerDown(button(MORE), { ...finger, clientX: 80 })
  fireEvent.pointerMove(button(MORE), { ...finger, clientX: 160 })
  fireEvent.pointerCancel(button(MORE), finger)
  expect(button(MORE)).toBeTruthy()
  expect(shift()).toBe('translateX(-96px)')
})

test('swipe left never opens the detail', async () => {
  const fetchMock = await openBySwipe()
  fireEvent.click(screen.getByRole('link', { name: event.title }))
  fireEvent.click(screen.getByRole('article'))
  expect(screen.getByLabelText('Hledat v událostech')).toBeTruthy()
  expect(fetchMock.mock.calls.some(([url]) => url === '/api/events/7')).toBe(false)
})

test('event without topics does not swipe left', async () => {
  openTopics({ 'GET /api/events': [200, [{ ...event, topics: [] }]] })
  const article = await screen.findByRole('article')
  fireEvent.pointerDown(article, { pointerId: 1, pointerType: 'touch', clientX: 300, clientY: 100 })
  fireEvent.pointerMove(article, { pointerId: 1, pointerType: 'touch', clientX: 180, clientY: 100 })
  expect(shift()).toBe('')
  fireEvent.pointerUp(article, { pointerId: 1, pointerType: 'touch', clientX: 180, clientY: 100 })
  expect(queryButton(MORE)).toBeNull()
  expect(shift()).toBe('')
})

test.each(['[TouchA]', '[MouseLeft]'])('the button of the item opens and closes the strip with %s', async (keys) => {
  openTopics()
  const toggle = await screen.findByRole('button', { name: TOPICS_BUTTON })
  await userEvent.pointer({ keys, target: toggle })
  expect(toggle.getAttribute('aria-expanded')).toBe('true')
  expect(shift()).toBe('translateX(-96px)')
  expect([countButtons(MORE), countButtons(LESS)]).toEqual([1, 1])

  await userEvent.pointer({ keys, target: toggle })
  expect(toggle.getAttribute('aria-expanded')).toBe('false')
  expect([countButtons(MORE), countButtons(LESS)]).toEqual([0, 0])
  expect(shift()).toBe('')
})

test('each action exists once after a swipe', async () => {
  await openBySwipe()
  expect([countButtons(MORE), countButtons(LESS)]).toEqual([1, 1])
  expect(button(TOPICS_BUTTON).getAttribute('aria-expanded')).toBe('true')
})

test('pointer down elsewhere on the page closes the strip', async () => {
  await openBySwipe()
  fireEvent.pointerDown(screen.getByRole('link', { name: 'Nastavení' }))
  expect(queryButton(MORE)).toBeNull()
  expect(shift()).toBe('')
})

test('opening the actions of another item closes the first ones', async () => {
  const other = { ...event, id: 8, title: 'Sparta vyhrála' }
  openTopics({ 'GET /api/events': [200, [event, other]] })
  const toggles = await screen.findAllByRole('button', { name: TOPICS_BUTTON })
  await tap(toggles[0]!)
  await tap(toggles[1]!)
  expect(toggles.map((toggle) => toggle.getAttribute('aria-expanded'))).toEqual(['false', 'true'])
  expect([countButtons(MORE), countButtons(LESS)]).toEqual([1, 1])
})

test.each(['touch', 'pen'])('%s on the content of an open item only closes the strip', async (pointerType) => {
  const fetchMock = await openBySwipe()
  const wasOpened = () => fetchMock.mock.calls.some(([url]) => url === '/api/events/7')
  const link = screen.getByRole('link', { name: event.title })
  const tapLink = () => {
    fireEvent.pointerDown(link, { pointerId: 1, pointerType })
    fireEvent.pointerUp(link, { pointerId: 1, pointerType })
    fireEvent.click(link, { detail: 1 })
  }
  tapLink()
  expect(queryButton(MORE)).toBeNull()
  expect(wasOpened()).toBe(false)

  tapLink()
  expect(wasOpened()).toBe(true)
})

test('a mouse click on the title of an open item opens the detail', async () => {
  const fetchMock = await openBySwipe()
  await userEvent.pointer({ keys: '[MouseLeft]', target: screen.getByRole('link', { name: event.title }) })
  expect(fetchMock.mock.calls.some(([url]) => url === '/api/events/7')).toBe(true)
})

test('a mouse click on "Přečteno" of an open item marks it read and closes the strip', async () => {
  const fetchMock = openTopics({ 'GET /api/events?includeRead=true': [200, [event]], [MARK_READ]: [204, null] })
  await userEvent.click(await screen.findByLabelText('Zobrazit přečtené'))
  await userEvent.click(await screen.findByRole('button', { name: TOPICS_BUTTON }))

  const user = userEvent.setup()
  await user.pointer({ keys: '[MouseLeft>]', target: button('Přečteno') })
  // Content that moved under a pressed mouse would take the click away from the button.
  expect(shift()).toBe('translateX(-96px)')
  await user.pointer('[/MouseLeft]')

  expect(puts(fetchMock)).toHaveLength(1)
  expect(button('Vrátit mezi nepřečtené')).toBeTruthy()
  expect(queryButton(MORE)).toBeNull()
  expect(shift()).toBe('')
})

test('the strip stays open until the server answers', async () => {
  const held = heldReply()
  const fetchMock = await openBySwipe({ [PREFER]: held.route })
  await tap(button(LESS))
  drag(screen.getByRole('article'), SWIPE_RIGHT)
  drag(button(MORE), SWIPE_RIGHT)
  fireEvent.pointerDown(document.body)
  expect(button(MORE)).toBeTruthy()
  expect(shift()).toBe('translateX(-96px)')

  await held.answer(200, lessAnswer)
  expect(screen.getByText('Příště méně: hokej, sparta praha.')).toBeTruthy()
  expect(queryButton(MORE)).toBeNull()
  expect(shift()).toBe('')
  expect(puts(fetchMock)).toEqual([])
})

test('the actions follow the button for the keyboard and keep the focus in the item', async () => {
  openTopics()
  const toggle = await screen.findByRole('button', { name: TOPICS_BUTTON })
  toggle.focus()
  await userEvent.keyboard('{Enter}')
  expect(document.activeElement).toBe(toggle)
  await userEvent.tab()
  expect(document.activeElement).toBe(button(MORE))
  await userEvent.tab()
  expect(document.activeElement).toBe(button(LESS))

  await userEvent.keyboard('{Enter}')
  await waitFor(() => expect(document.activeElement).toBe(button('Zpět')))
})

test.each([
  ['a press outside', () => fireEvent.pointerDown(screen.getByRole('link', { name: 'Nastavení' }))],
  ['a swipe back from the content', () => drag(screen.getByRole('article'), SWIPE_RIGHT)],
  ['a swipe back from an action', () => drag(button(MORE), SWIPE_RIGHT)],
])('%s gives the item no focus it did not have', async (_name, closeStrip) => {
  await openBySwipe()
  closeStrip()
  expect(queryButton(MORE)).toBeNull()
  expect(document.activeElement).toBe(document.body)
})

test('a press outside returns the focus from an action to the button', async () => {
  await openBySwipe()
  button(MORE).focus()
  fireEvent.pointerDown(document.body)
  expect(queryButton(MORE)).toBeNull()
  expect(document.activeElement).toBe(button(TOPICS_BUTTON))
})

test('a late answer leaves the focus on another item', async () => {
  const held = heldReply()
  openTopics({ 'GET /api/events': [200, [event, { ...event, id: 8, title: 'Sparta vyhrála' }]], [PREFER]: held.route })
  const [first, second] = await screen.findAllByRole('button', { name: TOPICS_BUTTON })
  await userEvent.click(first!)
  await userEvent.click(button(LESS))
  second!.focus()

  await held.answer(200, lessAnswer)

  expect(button('Zpět')).toBeTruthy()
  expect(document.activeElement).toBe(second)
})

test.each([
  ['an answer', 200, 'Zpět'],
  ['a failure', 500, TOPICS_BUTTON],
])('%s takes the focus even when the browser did not focus the tapped action', async (_name, status, focused) => {
  await openBySwipe({ [PREFER]: [status, lessAnswer] })
  // Unlike userEvent, fireEvent does not focus what it clicks, like Safari.
  fireEvent.pointerDown(button(LESS))
  fireEvent.pointerUp(button(LESS))
  fireEvent.click(button(LESS))
  await screen.findByText(status === 200 ? /Příště méně/ : PREFER_FAILED)
  // The focus moves in an effect, which can run a moment after the text appears.
  await waitFor(() => expect(document.activeElement).toBe(button(focused)))
})

test.each([
  ['clicked away', () => userEvent.click(document.body)],
  ['visited the search', async () => {
    screen.getByLabelText('Hledat v událostech').focus()
    screen.getByLabelText('Hledat v událostech').blur()
  }],
])('a late answer takes no focus from a reader who %s', async (_name, leave) => {
  const held = heldReply()
  await openBySwipe({ [PREFER]: held.route })
  await userEvent.click(button(LESS))
  await leave()
  expect(document.activeElement).toBe(document.body)

  await held.answer(200, lessAnswer)

  expect(button('Zpět')).toBeTruthy()
  expect(document.activeElement).toBe(document.body)
})

test('an answer that comes during a drag back is not erased by the release', async () => {
  const held = heldReply()
  await openBySwipe({ [PREFER]: held.route })
  await tap(button(LESS))
  const finger = { pointerId: 1, pointerType: 'touch', clientY: 100 }
  fireEvent.pointerDown(button(LESS), { ...finger, clientX: 80 })
  fireEvent.pointerMove(button(LESS), { ...finger, clientX: 140 })

  await held.answer(200, lessAnswer)
  // The browser sends the rest of a captured drag to the item, whose strip is gone.
  fireEvent.pointerUp(screen.getByRole('article'), { ...finger, clientX: 140 })

  expect(screen.getByText('Příště méně: hokej, sparta praha.')).toBeTruthy()
  expect(button('Zpět')).toBeTruthy()
  expect(shift()).toBe('')
})

test('swipe left after an action keeps the confirmation and the way back', async () => {
  const fetchMock = await openBySwipe()
  await tap(button(LESS))
  await screen.findByText('Příště méně: hokej, sparta praha.')

  drag(screen.getByRole('article'), SWIPE_LEFT)

  expect(screen.getByText('Příště méně: hokej, sparta praha.')).toBeTruthy()
  expect(button('Zpět')).toBeTruthy()
  expect(queryButton(LESS)).toBeNull()
  expect(shift()).toBe('')
  expect(posts(fetchMock)).toHaveLength(1)
})

test('forgetting topics also forgets the remembered overview', async () => {
  const remember = () =>
    rememberOverview({ locationKey: 'key', filter: { q: '', category: '', includeRead: false }, events: [event], doneActions: new Map(), scrollY: 0, top: 0 })
  const answer = holdDeletes(openSettings())
  remember()

  await userEvent.click(await forgetButton('hokej'))
  expect(recallOverview('key')).toBeUndefined()

  // One taken while the server was still deciding.
  remember()
  await answer('/api/profile/topics?keyword=hokej', 204)
  expect(recallOverview('key')).toBeUndefined()
})

test('focus moves to a neighbouring topic when one is forgotten', async () => {
  const topics = [{ keyword: 'fotbal', level: 3 }, { keyword: 'hokej', level: 2 }, { keyword: 'daně', level: -1 }]
  holdDeletes(openSettings({ 'GET /api/profile/topics': [200, topics] }))

  await userEvent.click(await forgetButton('hokej'))
  expect(document.activeElement).toBe(button('Zapomenout daně'))

  await userEvent.click(button('Zapomenout daně'))
  expect(document.activeElement).toBe(button('Zapomenout fotbal'))
})

test('focus stays in the section when the last topic is forgotten', async () => {
  holdDeletes(openSettings({ 'GET /api/profile/topics': [200, [{ keyword: 'hokej', level: 2 }]] }))
  await userEvent.click(await forgetButton('hokej'))
  expect(document.activeElement).not.toBe(document.body)
  expect(document.activeElement!.contains(screen.getByText(NOTHING_LEARNED))).toBe(true)
})

test('focus goes to the question before everything is forgotten, not to its button', async () => {
  holdDeletes(openSettings())
  await userEvent.click(await screen.findByRole('button', { name: 'Zapomenout vše' }))
  expect(document.activeElement).toBe(screen.getByText(/Přehled zapomene všechna témata/))

  await userEvent.click(button('Opravdu zapomenout vše'))
  expect(document.activeElement).not.toBe(document.body)
  expect(document.activeElement!.contains(screen.getByText(NOTHING_LEARNED))).toBe(true)
})

test('settings order topics by strength, then by the Czech alphabet', async () => {
  const topics = [{ keyword: 'hokej', level: 2 }, { keyword: 'zdraví', level: 1 }, { keyword: 'čerpání', level: 1 }, { keyword: 'chmel', level: 1 }]
  openSettings({ 'GET /api/profile/topics': [200, topics] })
  await forgetButton('hokej')
  expect(listedKeywords()).toEqual(['hokej', 'čerpání', 'chmel', 'zdraví'].map((keyword) => `Zapomenout ${keyword}`))
})
