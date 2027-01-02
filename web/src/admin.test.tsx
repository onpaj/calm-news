import { act, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, test, vi } from 'vitest'
import { invites, openAdmin, revokedInvite, sentInvite, unsentInvite, usedInvite } from './adminTesting'
import { open, profile, type Reply } from './testSupport'

const SENT = 'Pozvánka odeslána.'
const NOT_SENT = 'Pozvánka je vytvořená, ale e-mail se nepodařilo odeslat. Zkopíruj odkaz a pošli ho jinak.'
const COPY_IT = 'Pozvánka je vytvořená. Zkopíruj odkaz a pošli ho.'
const NOT_RESENT = 'E-mail se nepodařilo odeslat. Zkopíruj odkaz a pošli ho jinak.'
const CANNOT_RESEND = 'Pozvánku už nejde poslat: je zrušená, vyčerpaná nebo nemá adresu.'

const invitations = async () => (await screen.findByRole('heading', { name: 'Pozvánky' })).closest('section')!
/** A reader can have the same name as an invitation, so the row is looked up among the invitations. */
const row = async (note: string) => (await within(await invitations()).findByText(note)).closest('li')!
/** The accessible name of a row button goes on after its visible text, so it is looked up by how it starts. */
const named = (text: string) => ({ name: new RegExp(`^${text}`) })
const button = (scope: HTMLElement, name: string) => within(scope).getByRole('button', named(name))
const calls = (fetchMock: ReturnType<typeof open>, method: string, url: string) =>
  fetchMock.mock.calls.filter(([calledUrl, init]) => calledUrl === url && (init?.method ?? 'GET') === method)
const listLoads = (fetchMock: ReturnType<typeof open>) => calls(fetchMock, 'GET', '/api/admin/invites').length

/** A reply that waits until the test lets it go. */
function held(reply: Reply) {
  let release = () => {}
  const promise = new Promise<Reply>((resolve) => {
    release = () => resolve(reply)
  })
  return { route: () => promise, release: () => release() }
}

async function invite(note: string, email: string) {
  await userEvent.type(await screen.findByLabelText('Pro koho'), note)
  if (email) await userEvent.type(screen.getByLabelText('E-mail (nepovinný)'), email)
  await userEvent.click(screen.getByRole('button', { name: 'Pozvat' }))
}

afterEach(() => {
  vi.restoreAllMocks()
})

describe('link in the navigation', () => {
  test.each<[string, Reply, boolean]>([
    ['an admin', [200, { ...profile, isAdmin: true }], true],
    ['a reader', [200, { ...profile, isAdmin: false }], false],
    ['a profile without the flag', [200, profile], false],
    ['nobody', [401, null], false],
  ])('link to the admin page shows only to an admin: %s', async (_name, reply, isShown) => {
    const fetchMock = open('/chybi', { 'GET /api/profile': reply })

    await waitFor(() => expect(calls(fetchMock, 'GET', '/api/profile')).toHaveLength(1))
    // Lets the answer arrive, so that a missing link is not only a link that is not there yet.
    await act(() => new Promise((resolve) => setTimeout(resolve)))
    if (isShown) expect((await screen.findByRole('link', { name: 'Správa' })).getAttribute('href')).toBe('/admin')
    else expect(screen.queryByRole('link', { name: 'Správa' })).toBeNull()
  })

  test.each([
    ['invitation', '/pozvanka/abc', 'POST /api/invites/abc/accept'],
    ['device link', '/profil', 'POST /api/profile/open/'],
  ])('link shows after an admin opens an %s', async (_name, path, openRoute) => {
    let isSignedIn = false
    open(path, {
      'GET /api/profile': async () => (isSignedIn ? [200, { ...profile, isAdmin: true }] : [401, null]),
      [openRoute]: async () => {
        isSignedIn = true
        return [200, profile]
      },
    })

    await userEvent.click(await screen.findByRole('button', { name: 'Otevřít přehled' }))

    expect(await screen.findByRole('link', { name: 'Správa' })).toBeTruthy()
  })
})

test('admin page does not exist for a reader', async () => {
  openAdmin({ 'GET /api/profile': [200, profile], 'GET /api/admin/invites': [401, null], 'GET /api/admin/profiles': [401, null] })

  expect(await screen.findByText('Tahle stránka neexistuje.')).toBeTruthy()
  expect(screen.queryByRole('heading', { name: 'Správa' })).toBeNull()
})

test('a list that fails to load shows the problem', async () => {
  openAdmin({ 'GET /api/admin/profiles': [500, null] })

  expect((await screen.findByRole('alert')).textContent).toBe('Server teď neodpovídá správně. Zkus to za chvíli znovu.')
})

test.each([
  ['invitations', 'GET /api/admin/invites', 'GET /api/admin/profiles'],
  ['readers', 'GET /api/admin/profiles', 'GET /api/admin/invites'],
])('a 401 that arrives after another failure still means no page: from %s', async (_name, unauthorized, failed) => {
  const late = held([401, null])
  const fetchMock = openAdmin({ [failed]: [500, null], [unauthorized]: late.route })
  await waitFor(() => expect(calls(fetchMock, 'GET', '/api/admin/profiles')).toHaveLength(1))
  // Lets the other failure arrive first.
  await act(() => new Promise((resolve) => setTimeout(resolve)))

  late.release()

  expect(await screen.findByText('Tahle stránka neexistuje.')).toBeTruthy()
  expect(screen.queryByRole('alert')).toBeNull()
})

test('invitations show their states', async () => {
  openAdmin()

  const petr = await row('Petr')
  expect(petr.textContent).toContain('čeká, odesláno 2. 1.')
  expect(petr.textContent).toContain('petr@example.cz')
  for (const name of ['Poslat znovu', 'Kopírovat', 'Zrušit']) expect(button(petr, name)).toBeTruthy()

  const eva = await row('Eva')
  expect(eva.textContent).toContain('čeká, neodesláno')
  expect(button(eva, 'Poslat znovu')).toBeTruthy()

  const parents = await row('Rodiče')
  expect(parents.textContent).toContain('použito 2/5')
  expect(parents.textContent).toContain('28. 12.')
  expect(within(parents).queryByRole('button', named('Poslat znovu'))).toBeNull()
  expect(button(parents, 'Kopírovat')).toBeTruthy()
  expect(button(parents, 'Zrušit')).toBeTruthy()

  const jana = await row('Jana')
  expect(jana.textContent).toContain('zrušeno')
  expect(jana.textContent).toContain('20. 12.')
  expect(within(jana).queryAllByRole('button')).toHaveLength(0)

  expect(screen.getByRole('heading', { name: 'Čtenáři' })).toBeTruthy()
  expect(screen.getByText('E-mail je odeslaný, ne nutně doručený. Když nedorazí, zkopíruj odkaz a pošli ho jinak.')).toBeTruthy()
})

test('used up invitation has no buttons and one without a note says so', async () => {
  openAdmin({ 'GET /api/admin/invites': [200, [{ ...usedInvite, note: '', uses: 5 }]] })

  const exhausted = await row('Bez poznámky')
  expect(exhausted.textContent).toContain('vyčerpáno')
  expect(within(exhausted).queryAllByRole('button')).toHaveLength(0)
})

describe('creating', () => {
  test.each([
    ['with an e-mail says it was sent', 'tom@example.cz', true, SENT],
    ['without one asks to copy', '', undefined, COPY_IT],
    ['with a failed sending asks to copy', 'tom@example.cz', false, NOT_SENT],
  ])('creating %s', async (_name, email, isSent, message) => {
    const fetchMock = openAdmin({ 'POST /api/admin/invites': [200, { ...revokedInvite, token: 'tom', isSent }] })

    await invite('Tom', email)

    expect(await screen.findByText(message)).toBeTruthy()
    expect(calls(fetchMock, 'POST', '/api/admin/invites')[0]![1]!.body).toBe(JSON.stringify({ note: 'Tom', email }))
    expect(listLoads(fetchMock)).toBe(2)
    expect((screen.getByLabelText('Pro koho') as HTMLInputElement).value).toBe('')
    expect((screen.getByLabelText('E-mail (nepovinný)') as HTMLInputElement).value).toBe('')
  })

  test('invalid e-mail shows the message of the server', async () => {
    const fetchMock = openAdmin({ 'POST /api/admin/invites': [400, 'E-mail nemá správný tvar.'] })

    await invite('Tom', 'tom@example')

    expect((await screen.findByRole('alert')).textContent).toBe('E-mail nemá správný tvar.')
    expect(calls(fetchMock, 'POST', '/api/admin/invites')[0]![1]!.body).toBe(JSON.stringify({ note: 'Tom', email: 'tom@example' }))
    expect(listLoads(fetchMock)).toBe(2)
    expect((screen.getByLabelText('Pro koho') as HTMLInputElement).value).toBe('Tom')
  })

  test('double click sends one request', async () => {
    const answer = held([200, sentInvite])
    const fetchMock = openAdmin({ 'POST /api/admin/invites': answer.route })
    await userEvent.type(await screen.findByLabelText('Pro koho'), 'Tom')

    await userEvent.dblClick(screen.getByRole('button', { name: 'Pozvat' }))
    answer.release()

    expect(await screen.findByText(COPY_IT)).toBeTruthy()
    expect(calls(fetchMock, 'POST', '/api/admin/invites')).toHaveLength(1)
  })
})

describe('sending again', () => {
  test.each([
    [true, SENT],
    [false, NOT_RESENT],
  ])('sending again reports the result: %s', async (isSent, message) => {
    const fetchMock = openAdmin({ 'POST /api/admin/invites/eva/send': [200, { ...unsentInvite, isSent }] })

    await userEvent.click(button(await row('Eva'), 'Poslat znovu'))

    expect(await within(await row('Eva')).findByText(message)).toBeTruthy()
    expect(listLoads(fetchMock)).toBe(2)
  })

  test('refusal says why the invitation cannot be sent', async () => {
    const fetchMock = openAdmin({ 'POST /api/admin/invites/eva/send': [409, null] })

    await userEvent.click(button(await row('Eva'), 'Poslat znovu'))

    expect((await screen.findByRole('alert')).textContent).toBe(CANNOT_RESEND)
    expect(listLoads(fetchMock)).toBe(2)
  })

  test('double click sends one request', async () => {
    const answer = held([200, { ...unsentInvite, isSent: true }])
    const fetchMock = openAdmin({ 'POST /api/admin/invites/eva/send': answer.route })

    await userEvent.dblClick(button(await row('Eva'), 'Poslat znovu'))
    answer.release()

    expect(await screen.findByText(SENT)).toBeTruthy()
    expect(calls(fetchMock, 'POST', '/api/admin/invites/eva/send')).toHaveLength(1)
  })
})

describe('copying', () => {
  test('copying puts the link on the clipboard', async () => {
    const user = userEvent.setup()
    openAdmin()

    await user.click(button(await row('Petr'), 'Kopírovat'))

    expect(await within(await row('Petr')).findByText('Zkopírováno.')).toBeTruthy()
    expect(await navigator.clipboard.readText()).toBe(sentInvite.url)
    expect(screen.queryByText(sentInvite.url)).toBeNull()
  })

  test.each([
    ['rejects', { writeText: () => Promise.reject(new Error('denied')) }],
    ['is missing', undefined],
  ])('link is shown when the clipboard %s', async (_name, clipboard) => {
    const user = userEvent.setup()
    vi.spyOn(navigator, 'clipboard', 'get').mockReturnValue(clipboard as unknown as Clipboard)
    openAdmin()

    await user.click(button(await row('Petr'), 'Kopírovat'))

    expect((await screen.findByText(sentInvite.url)).className).toContain('select-all')
    expect(screen.queryByText('Zkopírováno.')).toBeNull()
  })
})

describe('row buttons for a screen reader', () => {
  test('are named after the invitation and keep their visible text', async () => {
    openAdmin({ 'GET /api/admin/invites': [200, [sentInvite, { ...unsentInvite, note: '' }]] })

    const petr = await row('Petr')
    for (const [name, text] of [
      ['Poslat znovu pozvánku Petr', 'Poslat znovu'],
      ['Kopírovat odkaz pozvánky Petr', 'Kopírovat'],
      ['Zrušit pozvánku Petr', 'Zrušit'],
    ] as const) {
      expect(within(petr).getByRole('button', { name }).textContent).toBe(text)
    }
    expect(within(await row('Bez poznámky')).getByRole('button', { name: 'Zrušit pozvánku bez poznámky' })).toBeTruthy()
  })

  test('focus returns to the button after keeping the invitation', async () => {
    openAdmin()
    const petr = await row('Petr')

    await userEvent.click(button(petr, 'Zrušit'))
    await userEvent.click(button(petr, 'Ponechat'))

    expect(document.activeElement).toBe(button(petr, 'Zrušit'))
  })
})

describe('revoking', () => {
  test('an invitation already revoked elsewhere is no error and the list is loaded again', async () => {
    const fetchMock = openAdmin({ 'DELETE /api/admin/invites/petr': [404, null] })
    const petr = await row('Petr')

    await userEvent.click(button(petr, 'Zrušit'))
    await userEvent.click(button(petr, 'Opravdu zrušit'))

    await waitFor(() => expect(listLoads(fetchMock)).toBe(2))
    await waitFor(() => expect((button(petr, 'Zrušit') as HTMLButtonElement).disabled).toBe(false))
    expect(screen.queryByRole('alert')).toBeNull()
  })

  test('another failure of revoking is shown', async () => {
    openAdmin({ 'DELETE /api/admin/invites/petr': [500, null] })
    const petr = await row('Petr')

    await userEvent.click(button(petr, 'Zrušit'))
    await userEvent.click(button(petr, 'Opravdu zrušit'))

    expect(await within(petr).findByRole('alert')).toBeTruthy()
  })

  test('revoking asks first', async () => {
    const fetchMock = openAdmin({ 'DELETE /api/admin/invites/petr': [204, null] })
    const petr = await row('Petr')

    await userEvent.click(button(petr, 'Zrušit'))
    expect(petr.textContent).toContain('Pozvánka přestane platit. Kdo ji už použil, čte dál.')
    await userEvent.click(button(petr, 'Ponechat'))

    expect(within(petr).queryByRole('button', { name: 'Opravdu zrušit' })).toBeNull()
    expect(calls(fetchMock, 'DELETE', '/api/admin/invites/petr')).toHaveLength(0)

    await userEvent.click(button(petr, 'Zrušit'))
    await userEvent.click(button(petr, 'Opravdu zrušit'))

    await waitFor(() => expect(listLoads(fetchMock)).toBe(2))
    expect(calls(fetchMock, 'DELETE', '/api/admin/invites/petr')).toHaveLength(1)
    expect(within(petr).queryByRole('button', { name: 'Opravdu zrušit' })).toBeNull()
  })
})

test('revocation cannot be confirmed while the row is busy, and works after', async () => {
  const answer = held([200, { ...unsentInvite, isSent: true }])
  const fetchMock = openAdmin({ 'POST /api/admin/invites/eva/send': answer.route, 'DELETE /api/admin/invites/eva': [204, null] })
  const eva = await row('Eva')
  await userEvent.click(button(eva, 'Zrušit'))
  await userEvent.click(button(eva, 'Poslat znovu'))

  expect((button(eva, 'Opravdu zrušit') as HTMLButtonElement).disabled).toBe(true)
  await userEvent.click(button(eva, 'Opravdu zrušit'))
  answer.release()

  expect(await within(eva).findByText(SENT)).toBeTruthy()
  await waitFor(() => expect((button(eva, 'Opravdu zrušit') as HTMLButtonElement).disabled).toBe(false))
  expect(calls(fetchMock, 'DELETE', '/api/admin/invites/eva')).toHaveLength(0)
  await userEvent.click(button(eva, 'Opravdu zrušit'))

  await waitFor(() => expect(calls(fetchMock, 'DELETE', '/api/admin/invites/eva')).toHaveLength(1))
  await waitFor(() => expect(within(eva).queryByRole('button', { name: 'Opravdu zrušit' })).toBeNull())
})

test('action after losing admin rights shows an error', async () => {
  let isAdmin = true
  const list = async (): Promise<Reply> => (isAdmin ? [200, invites] : [401, null])
  openAdmin({
    'GET /api/admin/invites': list,
    'POST /api/admin/invites': async () => {
      isAdmin = false
      return [401, null]
    },
  })

  await invite('Tom', '')

  await waitFor(() => expect(screen.getAllByRole('alert')).toHaveLength(2))
  expect(screen.getByText('Server teď neodpovídá správně. Zkus to za chvíli znovu.')).toBeTruthy()
  expect(screen.getByText('Seznamy se nepodařilo obnovit. Zkus stránku načíst znovu.')).toBeTruthy()
  expect(await row('Petr')).toBeTruthy()
})
