import { act, cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { StrictMode } from 'react'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeAll, beforeEach, expect, test, vi } from 'vitest'
import { App } from '../App'
import type { EventSummary, Profile } from '../api'
import { DIALOG_SHOWN_KEY, LINE_HIDDEN_KEY, startInstall } from '../install'
import { ANDROID, IPHONE, MAC, fireInstallEvent, stubDialog, useDevice } from '../installTesting'

const TITLE = 'Měj přehled po ruce'
const INSTRUCTION = 'V prohlížeči klepni na Sdílet a vyber Přidat na plochu.'

const event: EventSummary = {
  id: 7, title: 'Vláda schválila rozpočet', summary: 'Shrnutí.', category: 'economy', significance: 7, sensationalism: 3, negativity: 5, sourceCount: 3, articleCount: 4,
  verdict: 'disputed', lastArticleAt: '2027-01-04T05:00:00Z', isRead: false, topics: [],
}

const profile: Profile = {
  name: '', digestEmail: null, digestHour: 7, accessKey: 'klic',
  thresholds: { minSignificance: 5, maxSensationalism: 7, maxNegativity: 10, categories: {}, categoryOrder: [] },
}

let stop = () => {}
const start = (userAgent: string, maxTouchPoints = 5) => {
  stop()
  useDevice(userAgent, maxTouchPoints)
  stop = startInstall()
}

// StrictMode as in main.tsx: effects run twice and the dialog must survive that.
const open = (status = 200, path = '/', events: EventSummary[] = [event]) => {
  vi.stubGlobal('fetch', vi.fn(async (url: string) => new Response(JSON.stringify(url === '/api/profile' ? profile : events), { status })))
  return render(
    <StrictMode>
      <MemoryRouter initialEntries={[path]}>
        <App />
      </MemoryRouter>
    </StrictMode>,
  )
}

const dialog = () => screen.queryByRole('dialog')
const findDialog = () => screen.findByRole<HTMLDialogElement>('dialog', { name: TITLE })
const findEventList = () => screen.findByRole('link', { name: event.title })
// Waits for the button: an install event that comes before React has subscribed shows it only a moment later.
const click = async (name: string) => userEvent.click(await screen.findByRole('button', { name }))
const line = () => screen.queryByText('Přehled můžeš mít na ploše jako aplikaci.')
const installButton = () => screen.queryByRole('button', { name: 'Přidat na plochu' })
const findSettings = () => screen.findByRole('heading', { name: 'Nastavení' })

beforeAll(stubDialog)

beforeEach(() => localStorage.clear())

afterEach(() => {
  cleanup()
  stop()
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

test('first run on Android offers installing', async () => {
  start(ANDROID)
  const prompt = vi.fn(() => Promise.resolve())
  open()
  fireInstallEvent(prompt)
  await findDialog()

  await click('Přidat na plochu')

  expect(prompt).toHaveBeenCalledTimes(1)
  expect(dialog()).toBeNull()
})

test('declining the system dialog does not bring ours back', async () => {
  start(ANDROID)
  open()
  fireInstallEvent()
  await findDialog()
  await click('Přidat na plochu')

  fireInstallEvent()

  expect(dialog()).toBeNull()
})

test('dialog stays gone after the app was installed while it was open', async () => {
  start(ANDROID)
  open()
  fireInstallEvent()
  await findDialog()

  act(() => {
    window.dispatchEvent(new Event('appinstalled'))
  })
  expect(dialog()).toBeNull()
  fireInstallEvent()

  expect(dialog()).toBeNull()
})

// Closing, unlike removing the element, gives the focus back to where it was.
test.each([
  [ANDROID, 'Přidat na plochu'],
  [ANDROID, 'Teď ne'],
  [IPHONE, 'Rozumím'],
])('the dialog is closed, not just removed (%#: %s, %s)', async (userAgent, button) => {
  start(userAgent)
  open()
  if (userAgent === ANDROID) fireInstallEvent()
  const shown = await findDialog()

  await click(button)

  expect(shown.open).toBe(false)
  expect(dialog()).toBeNull()
})

test('the dialog focuses its heading, so that Enter does not press a button', async () => {
  start(ANDROID)
  const prompt = vi.fn(() => Promise.resolve())
  open()
  fireInstallEvent(prompt)
  await findDialog()
  expect(document.activeElement).toBe(screen.getByRole('heading', { name: TITLE }))

  await userEvent.keyboard('{Enter}')

  expect(prompt).not.toHaveBeenCalled()
  expect(dialog()).toBeTruthy()
})

const description = (element: HTMLElement) =>
  (element.getAttribute('aria-describedby') ?? '')
    .split(' ')
    .map((id) => document.getElementById(id)?.textContent)
    .join(' ')

test.each([
  ['Android', ANDROID, 'Přidej si ho na plochu. Otevře se jako aplikace.'],
  ['iPhone', IPHONE, `Přidej si ho na plochu. Otevře se jako aplikace. ${INSTRUCTION}`],
])('the dialog is described by its text on %s', async (_, userAgent, text) => {
  start(userAgent)
  open()
  if (userAgent === ANDROID) fireInstallEvent()

  expect(description(await findDialog())).toBe(text)
})

test('first run on iPhone shows the instruction', async () => {
  start(IPHONE)
  open()
  const shown = await findDialog()
  expect(within(shown).getByText(INSTRUCTION)).toBeTruthy()
  expect(within(shown).queryByRole('button', { name: 'Přidat na plochu' })).toBeNull()

  await click('Rozumím')

  expect(dialog()).toBeNull()
})

test('closing with Escape or the back gesture dismisses the dialog', async () => {
  start(IPHONE)
  open()
  const shown = await findDialog()

  act(() => shown.close())

  expect(dialog()).toBeNull()
})

test('dialog opens when the install event comes late', async () => {
  start(ANDROID)
  open()
  await findEventList()
  expect(dialog()).toBeNull()

  fireInstallEvent()

  expect(await findDialog()).toBeTruthy()
})

test('dialog waits for the overview when the install event comes on another page', async () => {
  start(ANDROID)
  open()
  await findEventList()
  await userEvent.click(screen.getByRole('link', { name: 'Nastavení' }))
  await findSettings()
  fireInstallEvent()
  expect(dialog()).toBeNull()

  await userEvent.click(screen.getByRole('link', { name: 'Přehled' }))

  expect(await findDialog()).toBeTruthy()
})

test('dismissed dialog does not open on the next visit', async () => {
  start(ANDROID)
  const visit = open()
  fireInstallEvent()
  await findDialog()
  await click('Teď ne')
  expect(dialog()).toBeNull()

  visit.unmount()
  start(ANDROID)
  open()
  fireInstallEvent()
  await findEventList()

  expect(dialog()).toBeNull()
})

test('dialog does not open again after leaving the overview', async () => {
  start(IPHONE)
  const visit = open()
  await findDialog()

  visit.unmount()
  open()
  await findEventList()

  expect(dialog()).toBeNull()
})

test('dialog does not cover search results', async () => {
  start(ANDROID)
  open()
  await userEvent.type(screen.getByLabelText('Hledat v událostech'), 'rozpočet{Enter}')
  await findEventList()

  fireInstallEvent()

  expect(dialog()).toBeNull()
})

test('dialog does not cover an error', async () => {
  start(IPHONE)
  open(401)
  expect(await screen.findByText('Přehled je jen na pozvánku')).toBeTruthy()

  expect(dialog()).toBeNull()
  expect(localStorage.getItem(DIALOG_SHOWN_KEY)).toBeNull()
})

test('line is not shown when the overview fails to load', async () => {
  localStorage.setItem(DIALOG_SHOWN_KEY, '1')
  start(IPHONE)
  open(401)
  expect(await screen.findByText('Přehled je jen na pozvánku')).toBeTruthy()

  expect(line()).toBeNull()
})

test('desktop shows no dialog', async () => {
  start(MAC, 0)
  open()
  fireInstallEvent()
  await findEventList()

  expect(dialog()).toBeNull()
})

test('line replaces the dialog from the next visit', async () => {
  localStorage.setItem(DIALOG_SHOWN_KEY, '1')
  start(IPHONE)
  open()
  await findEventList()
  expect(line()).toBeTruthy()
  expect(dialog()).toBeNull()
  expect(screen.queryByText(INSTRUCTION)).toBeNull()

  await click('Přidat na plochu')

  expect(within(screen.getByRole('main')).getByRole('status').textContent).toBe(INSTRUCTION)
})

test('line on Android opens the system dialog and goes away', async () => {
  localStorage.setItem(DIALOG_SHOWN_KEY, '1')
  start(ANDROID)
  const prompt = vi.fn(() => Promise.resolve())
  open()
  fireInstallEvent(prompt)
  await findEventList()

  await click('Přidat na plochu')

  expect(prompt).toHaveBeenCalledTimes(1)
  expect(line()).toBeNull()
})

test('line is offered under an empty overview too', async () => {
  localStorage.setItem(DIALOG_SHOWN_KEY, '1')
  start(IPHONE)
  open(200, '/', [])
  expect(await screen.findByText(/nestalo nic/)).toBeTruthy()

  expect(line()).toBeTruthy()
})

test('hidden line stays hidden', async () => {
  localStorage.setItem(DIALOG_SHOWN_KEY, '1')
  start(IPHONE)
  const visit = open()
  await findEventList()

  await click('Teď ne')

  expect(line()).toBeNull()
  visit.unmount()
  start(IPHONE)
  open()
  await findEventList()
  expect(line()).toBeNull()
})

// The pressed button disappears with the line; the focus must not fall back to the top of the page.
test.each([
  ['Přidat na plochu', [event], /To je vše podstatné/],
  ['Teď ne', [event], /To je vše podstatné/],
  ['Teď ne', [], /nestalo nic/],
])('the end of the overview takes the focus from the line (%#: %s)', async (button, events, end) => {
  localStorage.setItem(DIALOG_SHOWN_KEY, '1')
  start(ANDROID)
  open(200, '/', events)
  fireInstallEvent()
  const endOfOverview = await screen.findByText(end)

  await click(button)

  expect(line()).toBeNull()
  expect(document.activeElement).toBe(endOfOverview)
})

test('line is not shown in filtered results', async () => {
  localStorage.setItem(DIALOG_SHOWN_KEY, '1')
  start(IPHONE)
  open()
  await findEventList()
  expect(line()).toBeTruthy()

  await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Kategorie' }), 'Sport')
  await findEventList()

  expect(line()).toBeNull()
})

test('settings offer installing after everything was dismissed', async () => {
  localStorage.setItem(DIALOG_SHOWN_KEY, '1')
  localStorage.setItem(LINE_HIDDEN_KEY, '1')
  start(IPHONE)
  open(200, '/nastaveni')
  await findSettings()

  await click('Přidat na plochu')

  expect(screen.getByText(INSTRUCTION).getAttribute('role')).toBe('status')
})

test('settings on Android open the system dialog and keep the focus in their section', async () => {
  start(ANDROID)
  const prompt = vi.fn(() => Promise.resolve())
  open(200, '/nastaveni')
  await findSettings()
  fireInstallEvent(prompt)

  await click('Přidat na plochu')

  expect(prompt).toHaveBeenCalledTimes(1)
  expect(installButton()).toBeNull()
  expect(document.activeElement).toBe(screen.getByRole('heading', { name: 'Jinde než v tomhle prohlížeči' }))
})

test('settings offer installing when storage is blocked', async () => {
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
    throw new Error('blocked')
  })
  start(IPHONE)
  open(200, '/nastaveni')
  await findSettings()

  expect(installButton()).toBeTruthy()
})

test('settings offer nothing in the installed app', async () => {
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: query === '(display-mode: standalone)' }))
  start(IPHONE)
  open(200, '/nastaveni')
  await findSettings()

  expect(installButton()).toBeNull()
})
