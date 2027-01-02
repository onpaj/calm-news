import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, test } from 'vitest'
import { invites, openAdmin, readers, revokedInvite, sentInvite } from './adminTesting'
import type { AdminInvite, AdminReader } from './api'
import type { open, Reply } from './testSupport'

const WARNING = 'Čtenář přijde o přístup i o své nastavení.'
const FAILED = 'Odebrání se nepovedlo.'
const CHECKBOX = 'Zrušit i pozvánku'

const [, petr] = readers as [AdminReader, AdminReader, AdminReader]
const petrUrl = (revokeInvite: boolean) => `/api/admin/profiles/a2?revokeInvite=${revokeInvite}`
const removed: Reply = [204, null]

const section = async () => (await screen.findByRole('heading', { name: 'Čtenáři' })).closest('section')!
const row = async (name: string) => (await within(await section()).findByText(name)).closest('li')!
/** The accessible name of a row button goes on after its visible text, so it is looked up by how it starts. */
const button = (scope: HTMLElement, name: string) => within(scope).getByRole('button', { name: new RegExp(`^${name}`) })
const deletions = (fetchMock: ReturnType<typeof open>) =>
  fetchMock.mock.calls.filter(([, init]) => init?.method === 'DELETE').map(([url]) => url)

async function askToRemove(name: string) {
  const reader = await row(name)
  await userEvent.click(button(reader, 'Odebrat'))
  return reader
}

test('readers show where they came from', async () => {
  openAdmin()

  const ondra = await row('Ondra')
  expect(ondra.textContent).toContain('správce')
  expect(ondra.textContent).toContain('od 1. 1.')
  expect(within(ondra).queryByRole('button')).toBeNull()

  const invited = await row('Petr')
  expect(invited.textContent).toContain('z pozvánky „Petr“')
  expect(invited.textContent).toContain('od 2. 1.')
  expect(button(invited, 'Odebrat')).toBeTruthy()

  const unnamed = await row('Beze jména')
  expect(unnamed.textContent).toContain('původ neznámý')
  expect(unnamed.textContent).toContain('od 29. 12.')
  expect(button(unnamed, 'Odebrat')).toBeTruthy()
})

test('an invitation with an empty note is named without it', async () => {
  openAdmin({ 'GET /api/admin/profiles': [200, [{ ...petr, inviteNote: '' }]] })

  const invited = await row('Petr')
  expect(invited.textContent).toContain('z pozvánky')
  expect(invited.textContent).not.toContain('„')
})

test('the button is named after the reader and keeps its visible text', async () => {
  openAdmin()

  expect(within(await row('Petr')).getByRole('button', { name: 'Odebrat čtenáře Petr' }).textContent).toBe('Odebrat')
  expect(within(await row('Beze jména')).getByRole('button', { name: 'Odebrat čtenáře beze jména' })).toBeTruthy()
})

describe('removing', () => {
  test('focus returns to the button after keeping the reader', async () => {
    openAdmin()
    const reader = await askToRemove('Petr')

    await userEvent.click(button(reader, 'Ponechat'))

    expect(document.activeElement).toBe(button(reader, 'Odebrat'))
  })

  test('removing asks first and revokes the invitation by default', async () => {
    const fetchMock = openAdmin({ [`DELETE ${petrUrl(true)}`]: removed })
    const reader = await askToRemove('Petr')

    expect(reader.textContent).toContain(WARNING)
    expect((within(reader).getByRole('checkbox', { name: CHECKBOX }) as HTMLInputElement).checked).toBe(true)
    expect(reader.textContent).not.toContain('Další čtenáři')
    await userEvent.click(button(reader, 'Ponechat'))
    expect(within(reader).queryByRole('button', { name: 'Opravdu odebrat' })).toBeNull()
    expect(deletions(fetchMock)).toEqual([])

    await userEvent.click(button(reader, 'Odebrat'))
    await userEvent.click(button(reader, 'Opravdu odebrat'))

    await waitFor(() => expect(deletions(fetchMock)).toEqual([petrUrl(true)]))
    await waitFor(() => expect(within(reader).queryByRole('button', { name: 'Opravdu odebrat' })).toBeNull())
    expect(within(reader).queryByRole('alert')).toBeNull()
  })

  test('unticking keeps the invitation', async () => {
    const fetchMock = openAdmin({ [`DELETE ${petrUrl(false)}`]: removed })
    const reader = await askToRemove('Petr')

    await userEvent.click(within(reader).getByRole('checkbox', { name: CHECKBOX }))
    await userEvent.click(button(reader, 'Opravdu odebrat'))

    await waitFor(() => expect(deletions(fetchMock)).toEqual([petrUrl(false)]))
  })

  test.each<[string, AdminInvite[], AdminReader]>([
    ['revoked', [{ ...revokedInvite, token: 'petr' }], petr],
    ['exhausted', [{ ...sentInvite, uses: 5 }], petr],
    ['not in the list', [], petr],
    ['of unknown origin', invites, { ...petr, inviteToken: null, inviteNote: null }],
  ])('checkbox is missing when the invitation no longer works: %s', async (_name, listed, reader) => {
    const fetchMock = openAdmin({
      'GET /api/admin/invites': [200, listed],
      'GET /api/admin/profiles': [200, [reader, { ...reader, adminId: 'a4', name: 'Tom' }]],
      [`DELETE ${petrUrl(false)}`]: removed,
    })
    const opened = await askToRemove('Petr')

    expect(opened.textContent).toContain(WARNING)
    expect(within(opened).queryByRole('checkbox')).toBeNull()
    expect(opened.textContent).not.toContain('Další čtenáři')
    await userEvent.click(button(opened, 'Opravdu odebrat'))

    await waitFor(() => expect(deletions(fetchMock)).toEqual([petrUrl(false)]))
  })

  test('others from the same invitation are counted', async () => {
    const others = ['a4', 'a5'].map((adminId) => ({ ...petr, adminId, name: `Čtenář ${adminId}` }))
    openAdmin({ 'GET /api/admin/profiles': [200, [...readers, ...others]] })

    const reader = await askToRemove('Petr')

    expect(reader.textContent).toContain('Další čtenáři z téže pozvánky: 2. Přístup jim zůstane.')
  })

  test.each([409, 500])('failed removal says so: %i', async (status) => {
    openAdmin({ [`DELETE ${petrUrl(true)}`]: [status, null] })
    const reader = await askToRemove('Petr')

    await userEvent.click(button(reader, 'Opravdu odebrat'))

    expect((await within(reader).findByRole('alert')).textContent).toBe(FAILED)
  })

  test('double click removes once', async () => {
    let release = () => {}
    const answer = new Promise<Reply>((resolve) => {
      release = () => resolve(removed)
    })
    const fetchMock = openAdmin({ [`DELETE ${petrUrl(true)}`]: () => answer })
    const reader = await askToRemove('Petr')

    await userEvent.dblClick(button(reader, 'Opravdu odebrat'))
    expect((button(reader, 'Odebrat') as HTMLButtonElement).disabled).toBe(true)
    release()

    await waitFor(() => expect((button(reader, 'Odebrat') as HTMLButtonElement).disabled).toBe(false))
    expect(deletions(fetchMock)).toEqual([petrUrl(true)])
  })
})
