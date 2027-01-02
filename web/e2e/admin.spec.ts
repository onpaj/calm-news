import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { ADMIN_KEY, ignoreInstallEvent } from './helpers'

const adminHeaders = { 'X-Admin-Key': ADMIN_KEY }

const setAdmin = async (request: APIRequestContext, accessKey: string, isAdmin: boolean) => {
  const response = await request.put('/api/admin/admins', { headers: adminHeaders, data: { accessKey, isAdmin } })
  expect(response.status()).toBe(204)
}

const acceptInvite = async (page: Page, path: string) => {
  await ignoreInstallEvent(page)
  await page.goto(path)
  await page.getByRole('button', { name: 'Otevřít přehled' }).click()
  await expect(page).toHaveURL('/')
}

const overflow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)

test('admin invites a reader, sees them and removes them', async ({ page, request, browser }, info) => {
  const problems: string[] = []
  page.on('console', (message) => message.type() === 'error' && problems.push(message.text()))
  const own = (await (await request.post('/api/admin/invites', { headers: adminHeaders, data: { note: 'e2e' } })).json()) as { token: string }
  await acceptInvite(page, `/pozvanka/${own.token}`)
  const { accessKey } = (await (await page.request.get('/api/profile')).json()) as { accessKey: string }

  await setAdmin(request, accessKey, true)
  try {
    await page.reload()
    await page.getByRole('link', { name: 'Správa' }).click()
    await expect(page.getByRole('heading', { name: 'Správa' })).toBeVisible()

    // Other tests create invitations and readers too, and so does the other project: only the note tells them apart.
    const note = `e2e-admin-${info.project.name}-${Date.now()}`
    await page.getByRole('textbox', { name: 'Pro koho' }).fill(note)
    const created = page.waitForResponse((response) => response.request().method() === 'POST' && response.url().endsWith('/api/admin/invites'))
    await page.getByRole('button', { name: 'Pozvat' }).click()
    const { url } = (await (await created).json()) as { url: string }
    const section = (name: string) => page.locator('section').filter({ has: page.getByRole('heading', { name }) })
    const inviteRow = section('Pozvánky').getByRole('listitem').filter({ hasText: note })
    await expect(inviteRow).toContainText('čeká')

    const other = await browser.newContext({ baseURL: info.project.use.baseURL })
    const guest = await other.newPage()
    // Only the path, so that the test also runs where the application does not know its public address.
    await acceptInvite(guest, new URL(url).pathname)

    await page.reload()
    const readerRow = section('Čtenáři').getByRole('listitem').filter({ hasText: `z pozvánky „${note}“` })
    await expect(readerRow).toBeVisible()
    await expect(inviteRow).toContainText('použito 1/5')
    await page.screenshot({ path: info.outputPath('sprava.png'), fullPage: true })
    expect(await overflow(page)).toBeLessThanOrEqual(0)

    await readerRow.getByRole('button', { name: 'Odebrat' }).click()
    await expect(readerRow.getByRole('checkbox', { name: 'Zrušit i pozvánku' })).toBeChecked()
    await page.screenshot({ path: info.outputPath('odebrat.png'), fullPage: true })
    expect(await overflow(page)).toBeLessThanOrEqual(0)
    await readerRow.getByRole('button', { name: 'Opravdu odebrat' }).click()
    await expect(readerRow).toHaveCount(0)
    await expect(inviteRow).toContainText('zrušeno')

    await guest.reload()
    await expect(guest.getByText('Přehled je jen na pozvánku')).toBeVisible()
    await other.close()
    expect(problems).toEqual([])
  } finally {
    await setAdmin(request, accessKey, false)
  }
})

// Mocked: the server limits a note to 100 characters, and a name of that length needs no real reader.
test('long text without spaces stays inside the screen', async ({ page }) => {
  const note = 'p'.repeat(100)
  const name = 'č'.repeat(100)
  const date = '2027-01-02T12:00:00Z'
  const invite = { token: 't', url: 'https://calm.example.cz/pozvanka/t', note, email: `${'e'.repeat(100)}@example.cz`, sentAt: null, createdAt: date, revokedAt: null, uses: 0, maxUses: 5 }
  const reader = { adminId: 'a', name, createdAt: date, isAdmin: false, inviteToken: 't', inviteNote: note }
  const answer = (path: string, json: unknown) => page.route((url) => url.pathname === path, (route) => route.fulfill({ json }))
  await ignoreInstallEvent(page)
  await answer('/api/profile', { isAdmin: true })
  await answer('/api/admin/invites', [invite])
  await answer('/api/admin/profiles', [reader])

  await page.goto('/admin')

  const width = page.viewportSize()!.width
  // Only across: a row further down is reached by scrolling, one pushed to the side is not.
  for (const button of ['Zrušit', 'Odebrat']) {
    const box = (await page.getByRole('button', { name: button }).boundingBox())!
    expect(box.x).toBeGreaterThanOrEqual(0)
    expect(box.x + box.width).toBeLessThanOrEqual(width)
  }
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  // Text can also be cut off without the page getting wider.
  const clipped = await page.getByRole('listitem').locator('span').evaluateAll((spans) =>
    spans.filter((span) => span.getBoundingClientRect().right > window.innerWidth || span.scrollWidth > span.clientWidth + 1).length)
  expect(clipped).toBe(0)
})
