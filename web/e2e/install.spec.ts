import { devices, expect, test, type APIRequestContext, type Page } from '@playwright/test'

const ADMIN_KEY = process.env.E2E_ADMIN_KEY ?? 'e2e'

const acceptInvitation = async (page: Page, request: APIRequestContext) => {
  const invite = (await (await request.post('/api/admin/invites', { headers: { 'X-Admin-Key': ADMIN_KEY }, data: { note: 'e2e' } })).json()) as { token: string }
  await page.goto(`/pozvanka/${invite.token}`)
  await page.getByRole('button', { name: 'Otevřít přehled' }).click()
}

test('installing is offered in a dialog once, then at the end of the overview and in settings', async ({ request, browser }, info) => {
  // An iPhone in both projects: it is offered the instruction without waiting for an event from the browser.
  const context = await browser.newContext({ baseURL: info.project.use.baseURL, locale: 'cs-CZ', userAgent: devices['iPhone 15'].userAgent, hasTouch: true, viewport: info.project.use.viewport })
  const page = await context.newPage()
  const problems: string[] = []
  page.on('console', (message) => message.type() === 'error' && problems.push(message.text()))
  const dialog = page.getByRole('dialog', { name: 'Měj přehled po ruce' })
  const line = page.getByText('Přehled můžeš mít na ploše jako aplikaci.')
  const overflow = () => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)

  await acceptInvitation(page, request)
  await expect(dialog).toBeVisible()
  await page.screenshot({ path: info.outputPath('dialog.png') })
  expect(await overflow()).toBeLessThanOrEqual(0)
  await page.keyboard.press('Escape')
  await expect(dialog).toBeHidden()

  await page.reload()
  await expect(line).toBeVisible()
  await expect(dialog).toBeHidden()
  expect(await overflow()).toBeLessThanOrEqual(0)

  await page.getByRole('link', { name: 'Nastavení' }).click()
  // Waited for first: the overview has a button of the same name.
  await expect(page.getByRole('heading', { name: 'Nastavení' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Přidat na plochu' })).toBeVisible()
  expect(await overflow()).toBeLessThanOrEqual(0)
  expect(problems).toEqual([])
  await context.close()
})

test('on Android the dialog opens the system one only when asked to', async ({ request, browser }, info) => {
  const context = await browser.newContext({ baseURL: info.project.use.baseURL, locale: 'cs-CZ', userAgent: devices['Pixel 7'].userAgent, hasTouch: true, viewport: info.project.use.viewport })
  const page = await context.newPage()
  const problems: string[] = []
  page.on('console', (message) => message.type() === 'error' && problems.push(message.text()))
  // The browser's own event would come at a time of its choosing; only the one fired below gets through.
  await page.addInitScript(() =>
    window.addEventListener('beforeinstallprompt', (event) => event.isTrusted && event.stopImmediatePropagation(), true),
  )
  const dialog = page.getByRole('dialog', { name: 'Měj přehled po ruce' })
  const search = page.getByRole('searchbox', { name: 'Hledat v událostech' })
  const promptCalls = () => page.evaluate(() => (window as unknown as { promptCalls: number }).promptCalls)

  await acceptInvitation(page, request)
  await expect(page.getByText(/To je vše podstatné|nestalo nic/)).toBeVisible()
  await search.focus()
  await page.evaluate(() => {
    const page = window as unknown as { promptCalls: number }
    page.promptCalls = 0
    const prompt = () => {
      page.promptCalls += 1
      return Promise.resolve()
    }
    window.dispatchEvent(Object.assign(new Event('beforeinstallprompt', { cancelable: true }), { prompt }))
  })
  await expect(dialog).toBeVisible()

  await page.keyboard.press('Enter')
  expect(await promptCalls()).toBe(0)
  await expect(dialog).toBeVisible()
  const heading = dialog.getByRole('heading')
  await expect(heading).toBeFocused()
  await expect(heading).toHaveCSS('outline-style', 'none')
  await page.screenshot({ path: info.outputPath('dialog-android.png') })

  await dialog.getByRole('button', { name: 'Přidat na plochu' }).click()
  await expect(dialog).toBeHidden()
  expect(await promptCalls()).toBe(1)
  await expect(search).toBeFocused()
  expect(problems).toEqual([])
  await context.close()
})
