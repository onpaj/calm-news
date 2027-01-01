import { expect, test } from '@playwright/test'

const ADMIN_KEY = process.env.E2E_ADMIN_KEY ?? 'e2e'

test('reader accepts an invitation, changes settings and comes back from another device', async ({ page, request, browser }, info) => {
  const invite = (await (await request.post('/api/admin/invites', { headers: { 'X-Admin-Key': ADMIN_KEY }, data: { note: 'e2e' } })).json()) as { token: string }
  const problems: string[] = []
  page.on('console', (message) => message.type() === 'error' && problems.push(message.text()))

  await page.goto(`/pozvanka/${invite.token}`)
  await page.screenshot({ path: info.outputPath('pozvanka.png') })
  await page.getByRole('button', { name: 'Otevřít přehled' }).click()
  await expect(page).toHaveURL('/')
  await expect(page.getByText(/To je vše podstatné|nestalo nic/)).toBeVisible()
  await page.waitForTimeout(1000)
  await page.screenshot({ path: info.outputPath('prehled.png'), fullPage: true })

  const first = page.getByRole('article').first()
  if (await first.isVisible()) {
    await first.getByRole('link').click()
    await expect(page.getByText('Kdo o tom píše')).toBeVisible()
    await page.waitForTimeout(700)
    await page.screenshot({ path: info.outputPath('detail.png'), fullPage: true })
  }

  await page.getByRole('link', { name: 'Nastavení' }).click()
  await page.getByLabel('Sport').selectOption('Skrýt')
  await page.getByRole('button', { name: 'Uložit nastavení' }).click()
  await expect(page.getByText('Uloženo.')).toBeVisible()
  await page.getByRole('button', { name: 'Ukázat odkazy' }).click()
  await page.screenshot({ path: info.outputPath('nastaveni.png'), fullPage: true })
  const link = (await page.getByText(/\/profil#/).textContent())!

  const phone = await (await browser.newContext({ baseURL: info.project.use.baseURL })).newPage()
  await phone.goto(link)
  await phone.getByRole('button', { name: 'Otevřít přehled' }).click()
  await expect(phone).toHaveURL('/')
  await phone.getByRole('link', { name: 'Nastavení' }).click()
  await expect(phone.getByLabel('Sport')).toHaveValue('0')

  const width = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
  expect(width).toBeLessThanOrEqual(0)
  expect(problems).toEqual([])
})
