import { expect, test } from '@playwright/test'

test('opens the application and reaches the real ASP.NET backend through the Vite proxy', async ({ page }) => {
  const response = page.waitForResponse((result) => new URL(result.url()).pathname === '/api/health' && result.status() === 200)
  await page.goto('/')
  expect(await (await response).json()).toEqual({ status: 'healthy' })
  await expect(page.getByRole('heading', { name: 'Genel Bakış', exact: true })).toBeVisible()
  await expect(page.getByRole('status')).toContainText('Bağlantı başarılı')
  await expect(page.getByRole('button', { name: 'Yeniden kontrol et' })).toBeEnabled()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
})

test('keeps planned modules inactive on desktop and mobile', async ({ page, isMobile }) => {
  await page.goto('/')
  if (isMobile) await page.getByRole('button', { name: 'Menüyü aç' }).click()
  const navigation = page.getByRole('navigation', { name: 'Ana navigasyon' })
  await expect(navigation.getByRole('link', { name: 'Genel Bakış' })).toHaveAttribute('aria-current', 'page')
  for (const name of ['Terminaller', 'Fiziksel Envanter', 'Yazılım Envanteri', 'Servis Talepleri', 'İş Emirleri', 'Bakım Planları', 'Raporlar', 'Ayarlar']) {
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
  await page.route('**/api/health', (route) => route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify({ detail: 'synthetic internal detail' }),
  }))
  await page.goto('/')
  await expect(page.getByRole('status')).toContainText('Beklenmeyen yanıt')
  await expect(page.getByText('synthetic internal detail')).toHaveCount(0)
})
