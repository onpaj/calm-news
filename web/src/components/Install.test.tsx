import { act, cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { StrictMode } from 'react'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeAll, beforeEach, expect, test, vi } from 'vitest'
import { App } from '../App'
import type { EventSummary } from '../api'
import { DIALOG_SHOWN_KEY, startInstall } from '../install'
import { ANDROID, IPHONE, MAC, fireInstallEvent, stubDialog, useDevice } from '../installTesting'

const TITLE = 'Měj přehled po ruce'
const INSTRUCTION = 'V prohlížeči klepni na Sdílet a vyber Přidat na plochu.'

const event: EventSummary = {
  id: 7, title: 'Vláda schválila rozpočet', summary: 'Shrnutí.', category: 'economy', significance: 7, sourceCount: 3, articleCount: 4,
  verdict: 'disputed', lastArticleAt: '2027-01-04T05:00:00Z',
}

let stop = () => {}
const start = (userAgent: string, maxTouchPoints = 5) => {
  stop()
  useDevice(userAgent, maxTouchPoints)
  stop = startInstall()
}

// StrictMode as in main.tsx: effects run twice and the dialog must survive that.
const open = (status = 200) => {
  vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify([event]), { status })))
  return render(
    <StrictMode>
      <MemoryRouter>
        <App />
      </MemoryRouter>
    </StrictMode>,
  )
}

const dialog = () => screen.queryByRole('dialog')
const findDialog = () => screen.findByRole<HTMLDialogElement>('dialog', { name: TITLE })
const findEventList = () => screen.findByRole('link', { name: event.title })
const click = (name: string) => userEvent.click(screen.getByRole('button', { name }))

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

test('desktop shows no dialog', async () => {
  start(MAC, 0)
  open()
  fireInstallEvent()
  await findEventList()

  expect(dialog()).toBeNull()
})
