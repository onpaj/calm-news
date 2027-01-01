import { devices, expect, test } from '@playwright/test'

const ADMIN_KEY = process.env.E2E_ADMIN_KEY ?? 'e2e'

test('installing is offered in a dialog once, then at the end of the overview and in settings', async ({ request, browser }, info) => {
  const invite = (await (await request.post('/api/admin/invites', { headers: { 'X-Admin-Key': ADMIN_KEY }, data: { note: 'e2e' } })).json()) as { token: string }
  // An iPhone in both projects: it is offered the instruction without waiting for an event from the browser.
  const context = await browser.newContext({ baseURL: info.project.use.baseURL, locale: 'cs-CZ', userAgent: devices['iPhone 15'].userAgent, hasTouch: true, viewport: info.project.use.viewport })
  const page = await context.newPage()
  const problems: string[] = []
  page.on('console', (message) => message.type() === 'error' && problems.push(message.text()))
  const dialog = page.getByRole('dialog', { name: 'Měj přehled po ruce' })
  const line = page.getByText('Přehled můžeš mít na ploše jako aplikaci.')
  const overflow = () => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)

  await page.goto(`/pozvanka/${invite.token}`)
  await page.getByRole('button', { name: 'Otevřít přehled' }).click()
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
