import { expect, test } from '@playwright/test'

test('opens the application and reaches the real ASP.NET backend through the Vite proxy', async ({
  page,
}) => {
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Genel Bakış', exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'MEGA Maintenance System ana sayfa' })).toBeVisible()
  await expect(page.getByRole('status')).toContainText('Bağlantı başarılı')
  // Read a completed browser fetch rather than a startup response that effect cleanup can abort.
  const health = await page.evaluate(async () => {
    const response = await fetch('/api/health', {
      cache: 'no-store',
      headers: { Accept: 'application/json' },
    })
    return { status: response.status, body: await response.json() }
  })
  expect(health.status).toBe(200)
  expect(health.body).toEqual({ status: 'healthy' })
  await expect(page.getByRole('button', { name: 'Yeniden kontrol et' })).toBeEnabled()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  )
})

test('keeps planned modules inactive on desktop and mobile', async ({ page, isMobile }) => {
  await page.goto('/')
  if (isMobile) await page.getByRole('button', { name: 'Menüyü aç' }).click()
  const navigation = page.getByRole('navigation', { name: 'Ana navigasyon' })
  await expect(navigation.getByRole('link', { name: 'Genel Bakış' })).toHaveAttribute(
    'aria-current',
    'page',
  )
  for (const name of [
    'Terminaller',
    'Fiziksel Envanter',
    'Yazılım Envanteri',
    'Servis Talepleri',
    'İş Emirleri',
    'Bakım Planları',
    'Raporlar',
    'Ayarlar',
  ]) {
    await expect(navigation.getByRole('button', { name })).toBeDisabled()
  }
  if (isMobile) {
    await page.getByRole('link', { name: 'Genel Bakış', exact: true }).click()
    await expect(page.getByRole('dialog')).not.toBeVisible()
  }
  await expect(page).toHaveURL('/')
})

test('retains the selected theme after reload', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' })
  await page.goto('/')
  await page.getByRole('button', { name: 'Koyu temaya geç' }).click()
  await expect(page.locator('html')).toHaveClass('dark')
  await page.reload()
  await expect(page.getByRole('button', { name: 'Açık temaya geç' })).toBeVisible()
  await expect(page.locator('html')).toHaveClass('dark')
})

test('provides a keyboard skip link and a closable mobile menu', async ({ page, isMobile }) => {
  await page.goto('/')
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'İçeriğe geç' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page.getByRole('main')).toBeFocused()

  if (isMobile) {
    const trigger = page.getByRole('button', { name: 'Menüyü aç' })
    await trigger.click()
    await expect(page.getByRole('dialog', { name: 'Çalışma alanı menüsü' })).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(page.getByRole('dialog')).not.toBeVisible()
    await expect(trigger).toBeFocused()
  }
})

test('shows a safe connection error and recovers on retry', async ({ page }) => {
  await page.route('**/api/health', (route) => route.abort('connectionfailed'))
  await page.goto('/')
  await expect(page.getByRole('status')).toContainText("Backend'e ulaşılamıyor")
  await page.unroute('**/api/health')
  await page.getByRole('button', { name: 'Yeniden kontrol et' }).click()
  await expect(page.getByRole('status')).toContainText('Bağlantı başarılı')
})

test('shows an unexpected response safely', async ({ page }) => {
  await page.route('**/api/health', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ detail: 'synthetic internal detail' }),
    }),
  )
  await page.goto('/')
  await expect(page.getByRole('status')).toContainText('Beklenmeyen yanıt')
  await expect(page.getByText('synthetic internal detail')).toHaveCount(0)
})

test('keeps the corporate palette readable in light and dark themes', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light', reducedMotion: 'reduce' })
  await page.goto('/')
  await expect(page.getByRole('status')).toContainText('Bağlantı başarılı')
  await expect(page.getByRole('heading', { name: 'Genel Bakış', exact: true })).toHaveCSS(
    'color',
    'rgb(13, 95, 111)',
  )

  for (const theme of ['light', 'dark']) {
    if (theme === 'dark') {
      await page.getByRole('button', { name: 'Koyu temaya geç' }).click()
      await expect(page.locator('html')).toHaveClass('dark')
      await expect(page.getByRole('button', { name: 'Yeniden kontrol et' }))
        .toHaveCSS('background-color', 'rgb(157, 223, 227)')
      await expect(page.getByRole('button', { name: 'Yeniden kontrol et' }))
        .toHaveCSS('color', 'rgb(11, 53, 64)')
    }
    const pairs = await page.evaluate(() => {
      const heading = getComputedStyle(document.querySelector('h1')!)
      const body = getComputedStyle(document.body)
      const button = getComputedStyle(document.querySelector('button[data-variant="default"]')!)
      const sidebar = getComputedStyle(document.querySelector('.sidebar')!)
      const secondary = getComputedStyle(document.querySelector('.sidebar .text-secondary-text')!)
      const navigation = getComputedStyle(
        document.querySelector('.navigation-link[aria-current="page"]')!,
      )
      return [
        [heading.color, body.backgroundColor],
        [button.color, button.backgroundColor],
        [secondary.color, sidebar.backgroundColor],
        [navigation.color, navigation.backgroundColor],
      ]
    })

    for (const [foreground, background] of pairs) {
      const luminance = (color: string) => {
        const channels = color
          .match(/[\d.]+/g)!
          .slice(0, 3)
          .map(Number)
          .map((value) => {
            const channel = value / 255
            return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4
          })
        return channels[0]! * 0.2126 + channels[1]! * 0.7152 + channels[2]! * 0.0722
      }
      const levels = [luminance(foreground!), luminance(background!)]
      const contrast = (Math.max(...levels) + 0.05) / (Math.min(...levels) + 0.05)
      expect(contrast, `${theme} text contrast`).toBeGreaterThanOrEqual(4.5)
    }
  }
})
