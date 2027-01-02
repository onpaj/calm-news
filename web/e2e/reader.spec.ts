import { expect, test, type Page } from '@playwright/test'

const ADMIN_KEY = process.env.E2E_ADMIN_KEY ?? 'e2e'

/** A browser may or may not offer installing the app; this test is about the rest. */
const ignoreInstallEvent = (page: Page) =>
  page.addInitScript(() => window.addEventListener('beforeinstallprompt', (event) => event.stopImmediatePropagation(), true))

/** Names of the categories in Settings, from the top. */
const rowLabels = async (page: Page) =>
  (await page.getByRole('button', { name: /^Přesunout / }).evaluateAll((buttons) => buttons.map((button) => button.getAttribute('aria-label')!)))
    .map((name) => name.replace(/^Přesunout /, ''))

test('reader accepts an invitation, changes settings and comes back from another device', async ({ page, request, browser }, info) => {
  const invite = (await (await request.post('/api/admin/invites', { headers: { 'X-Admin-Key': ADMIN_KEY }, data: { note: 'e2e' } })).json()) as { token: string }
  const problems: string[] = []
  page.on('console', (message) => message.type() === 'error' && problems.push(message.text()))

  await ignoreInstallEvent(page)
  await page.goto(`/pozvanka/${invite.token}`)
  await page.screenshot({ path: info.outputPath('pozvanka.png') })
  await page.getByRole('button', { name: 'Otevřít přehled' }).click()
  await expect(page).toHaveURL('/')
  await expect(page.getByText(/^calm-news (local|\d+\.\d+\.\d+)$/)).toBeVisible()
  await expect(page.getByText(/To je vše podstatné|nestalo nic/)).toBeVisible()
  await page.waitForTimeout(1000)
  await page.screenshot({ path: info.outputPath('prehled.png'), fullPage: true })

  const first = page.getByRole('article').first()
  let hasAskedForLess = false
  if (await first.isVisible()) {
    // On touch the choices wait behind this button, with a mouse they are in the article. Without topics there is neither.
    const ask = first.getByRole('button', { name: 'Více nebo méně takových' })
    const less = first.getByRole('button', { name: 'Méně takových', exact: true })
    if (await ask.or(less).isVisible()) {
      if (await ask.isVisible()) await ask.click()
      // The strip with the choices lies beside the article, not inside it.
      await page.getByRole('button', { name: 'Méně takových', exact: true }).first().click()
      await expect(first.getByText(/Příště méně:/)).toBeVisible()
      // The strip slides shut.
      await page.waitForTimeout(700)
      await page.screenshot({ path: info.outputPath('mene.png'), fullPage: true })
      hasAskedForLess = true
    }
    await first.getByRole('link').click()
    await expect(page.getByText('Kdo o tom píše')).toBeVisible()
    await page.waitForTimeout(700)
    await page.screenshot({ path: info.outputPath('detail.png'), fullPage: true })
  }

  await page.goto('/')
  await expect(page.getByText(/To je vše podstatné|nestalo nic|Všechno přečteno/)).toBeVisible()
  let readTitle: string | undefined
  if (await first.isVisible()) {
    readTitle = (await first.getByRole('heading').textContent())!
    const saved = page.waitForResponse((response) => response.request().method() === 'PUT' && response.url().endsWith('/read'))
    await first.getByRole('button', { name: 'Přečteno' }).click()
    expect((await saved).ok()).toBe(true)
    await expect(page.getByRole('link', { name: readTitle, exact: true })).toBeHidden()
    await page.screenshot({ path: info.outputPath('precteno.png'), fullPage: true })
  }

  await page.getByRole('link', { name: 'Nastavení' }).click()
  await page.getByRole('combobox', { name: 'Sport' }).selectOption('Skrýt')
  await page.getByRole('button', { name: 'Přesunout Sport' }).click()
  await page.getByRole('button', { name: 'Výš', exact: true }).click()
  const order = await rowLabels(page)
  expect(order.indexOf('Sport')).toBe(order.indexOf('Kultura') - 1)
  await page.getByRole('button', { name: 'Uložit nastavení' }).click()
  await expect(page.getByText('Uloženo.')).toBeVisible()
  if (hasAskedForLess) {
    const learned = page.getByRole('group', { name: 'Co se přehled naučil' })
    await expect(learned.getByRole('button', { name: /^Zapomenout (?!vše)/ }).first()).toBeVisible()
  }
  await page.getByRole('button', { name: 'Ukázat odkazy' }).click()
  await page.screenshot({ path: info.outputPath('nastaveni.png'), fullPage: true })
  const link = (await page.getByText(/\/profil#/).textContent())!

  const phone = await (await browser.newContext({ baseURL: info.project.use.baseURL })).newPage()
  await ignoreInstallEvent(phone)
  await phone.goto(link)
  await phone.getByRole('button', { name: 'Otevřít přehled' }).click()
  await expect(phone).toHaveURL('/')
  if (readTitle) {
    const readLink = phone.getByRole('link', { name: readTitle, exact: true })
    await expect(phone.getByText(/To je vše podstatné|Všechno přečteno/)).toBeVisible()
    await expect(readLink).toBeHidden()
    await phone.getByLabel('Zobrazit přečtené').check()
    await expect(readLink).toBeVisible()
  }
  await phone.getByRole('link', { name: 'Nastavení' }).click()
  await expect(phone.getByRole('combobox', { name: 'Sport' })).toHaveValue('0')
  expect(await rowLabels(phone)).toEqual(order)

  const width = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
  expect(width).toBeLessThanOrEqual(0)
  expect(problems).toEqual([])
})
