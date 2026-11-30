import { expect, test } from '@playwright/test'

test('redirects to demo login, enters Ana Panel, and checks real ASP.NET backend health', async ({
  page,
}) => {
  await page.goto('/')
  await expect(page).toHaveURL('/giris')
  await expect(page.getByRole('heading', { name: 'MEGA Çalışma Alanı Prototipi', exact: true })).toBeVisible()
  await expect(page.getByText(/Gerçek kimlik doğrulaması yapılmaz/)).toBeVisible()

  await page.getByRole('button', { name: 'Demo Oturumu ile Giriş Yap' }).click()
  await expect(page.getByRole('alert')).toContainText('Lütfen örnek bir kullanıcı adı girin')

  await page.getByLabel('Kullanıcı adı (Örnek)').fill('demo.muhendis')
  await page.getByLabel('Demo giriş kodu').fill('ornek-kod')
  await page.getByRole('button', { name: 'Demo Oturumu ile Giriş Yap' }).click()

  await expect(page).toHaveURL('/')
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeVisible()
  await expect(page.getByText('Marmara Dolum Terminali (Örnek)', { exact: true })).toBeVisible()
  await expect(page.getByRole('status')).toContainText('Bağlantı başarılı')
  await expect(page.getByRole('button', { name: 'Yeniden kontrol et' })).toBeEnabled()

  const health = await page.evaluate(async () => {
    const response = await fetch('/api/health', {
      cache: 'no-store',
      headers: { Accept: 'application/json' },
    })
    return { status: response.status, body: await response.json() }
  })
  expect(health.status).toBe(200)
  expect(health.body).toEqual({ status: 'healthy' })
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  )
})

test('navigates between Ana Panel and Sistem Durumu, keeps planned modules disabled, and logs out', async ({
  page,
  isMobile,
}) => {
  await page.goto('/')
  await page.getByRole('button', { name: 'Tek Tıkla Örnek Giriş (Demo Operatör)' }).click()
  await expect(page).toHaveURL('/')

  if (isMobile) await page.getByRole('button', { name: 'Menüyü aç' }).click()
  const navigation = page.getByRole('navigation', { name: 'Ana navigasyon' })
  await expect(navigation.getByRole('link', { name: 'Ana Panel' })).toHaveAttribute(
    'aria-current',
    'page',
  )
  await expect(navigation.getByRole('link', { name: 'Terminaller' })).toHaveAttribute('href', '/terminaller')
  for (const name of [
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

  await navigation.getByRole('link', { name: 'Sistem Durumu' }).click()
  if (isMobile) await expect(page.getByRole('dialog')).not.toBeVisible()
  await expect(page).toHaveURL('/sistem-durumu')
  await expect(page.getByRole('heading', { name: 'Sistem Bağlantısı', exact: true })).toBeVisible()
  await expect(page.getByRole('status')).toContainText('Bağlantı başarılı')

  if (isMobile) await page.getByRole('button', { name: 'Menüyü aç' }).click()
  await page.getByRole('button', { name: 'Çıkış Yap (Demo)' }).click()
  await expect(page).toHaveURL('/giris')
})

test('retains the selected theme after reload and handles skip link / mobile menu', async ({
  page,
  isMobile,
}) => {
  await page.emulateMedia({ colorScheme: 'light' })
  await page.goto('/')
  await page.getByRole('button', { name: 'Koyu temaya geç' }).click()
  await expect(page.locator('html')).toHaveClass('dark')
  await page.reload()
  await expect(page.getByRole('button', { name: 'Açık temaya geç' })).toBeVisible()
  await expect(page.locator('html')).toHaveClass('dark')

  await page.getByRole('button', { name: 'Tek Tıkla Örnek Giriş (Demo Operatör)' }).click()
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeVisible()
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeVisible()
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

test.describe('narrow touch viewports', () => {
  test.use({ isMobile: true, hasTouch: true })

  for (const width of [320, 393]) {
    test(`fits login and dashboard at ${width}px with a long display name`, async ({ page }) => {
      await page.setViewportSize({ width, height: 760 })
      await page.goto('/giris')
      await expect(page.getByRole('heading', { name: 'MEGA Çalışma Alanı Prototipi' })).toBeVisible()
      await page.evaluate(() => document.fonts.ready)
      const fitsViewport = () => page.evaluate(() => document.documentElement.scrollWidth)
      expect(await fitsViewport()).toBe(width)

      const name = 'a'.repeat(120)
      await page.getByLabel('Kullanıcı adı (Örnek)').fill(name)
      await page.getByLabel('Demo giriş kodu').fill('ornek-kod')
      await page.getByRole('button', { name: 'Demo Oturumu ile Giriş Yap' }).tap()
      await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeVisible()
      await expect(page.getByRole('main').getByText(name, { exact: true })).toBeVisible()
      expect(await fitsViewport()).toBe(width)
    })
  }
})

test('updates the title and moves focus to the next heading during keyboard navigation', async ({ page, isMobile }) => {
  await page.goto('/giris')
  const login = page.getByRole('heading', { name: 'MEGA Çalışma Alanı Prototipi' })
  await expect(login).toBeVisible()
  await expect.soft(page).toHaveTitle('Giriş | MEGA Maintenance System', { timeout: 1000 })
  await page.getByRole('button', { name: /Tek Tıkla Örnek Giriş/ }).press('Enter')
  await expect.soft(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeFocused({ timeout: 1000 })
  await expect.soft(page).toHaveTitle('Ana Panel | MEGA Maintenance System', { timeout: 1000 })

  await page.goBack()
  await expect(page).toHaveURL('/')
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeFocused()

  if (isMobile) await page.getByRole('button', { name: 'Menüyü aç' }).press('Enter')
  await page.getByRole('link', { name: 'Sistem Durumu', exact: true }).press('Enter')
  await expect.soft(page.getByRole('heading', { name: 'Sistem Bağlantısı', level: 1 })).toBeFocused({ timeout: 1000 })
  await expect.soft(page).toHaveTitle('Sistem Durumu | MEGA Maintenance System', { timeout: 1000 })

  if (isMobile) {
    await page.getByRole('button', { name: 'Menüyü aç' }).press('Enter')
    await expect(page.getByRole('dialog')).toBeVisible()
  }
  await page.goBack()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeFocused()
  await expect(page).toHaveTitle('Ana Panel | MEGA Maintenance System')

  if (isMobile) await page.getByRole('button', { name: 'Menüyü aç' }).press('Enter')
  await page.getByRole('button', { name: 'Çıkış Yap (Demo)' }).press('Enter')
  await expect.soft(login).toBeFocused({ timeout: 1000 })
  await expect(page).toHaveTitle('Giriş | MEGA Maintenance System', { timeout: 1000 })
})

test('preserves browser new-tab and new-window navigation for modified links', async ({ page }) => {
  await page.goto('/giris')
  await page.getByRole('button', { name: /Tek Tıkla Örnek Giriş/ }).click()
  const healthLink = page.getByRole('link', { name: 'Bağlantı Ekranı' })

  for (const modifiers of [['ControlOrMeta'], ['Shift']] as const) {
    const [opened] = await Promise.all([
      page.context().waitForEvent('page', { timeout: 3500 }),
      page.context().waitForEvent('request', {
        predicate: (request) => request.isNavigationRequest() && new URL(request.url()).pathname === '/sistem-durumu',
        timeout: 3500,
      }),
      healthLink.click({ modifiers: [...modifiers] }),
    ])
    await expect(page).toHaveURL('/')
    await opened.close()
  }
})

test('shows a safe connection error, recovers on retry, and hides unexpected response details', async ({
  page,
}) => {
  await page.goto('/')
  await page.getByRole('button', { name: 'Tek Tıkla Örnek Giriş (Demo Operatör)' }).click()
  await page.route('**/api/health', (route) => route.abort('connectionfailed'))
  await page.goto('/sistem-durumu')
  await expect(page.getByRole('status')).toContainText("Backend'e ulaşılamıyor")

  await page.unroute('**/api/health')
  await page.getByRole('button', { name: 'Yeniden kontrol et' }).click()
  await expect(page.getByRole('status')).toContainText('Bağlantı başarılı')

  await page.route('**/api/health', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ detail: 'synthetic internal detail' }),
    }),
  )
  await page.getByRole('button', { name: 'Yeniden kontrol et' }).click()
  await expect(page.getByRole('status')).toContainText('Beklenmeyen yanıt')
  await expect(page.getByText('synthetic internal detail')).toHaveCount(0)
})

test('keeps the corporate palette readable in light and dark themes', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light', reducedMotion: 'reduce' })
  await page.goto('/')
  await page.getByRole('button', { name: 'Tek Tıkla Örnek Giriş (Demo Operatör)' }).click()
  await expect(page.getByRole('status')).toContainText('Bağlantı başarılı')
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toHaveCSS(
    'color',
    'rgb(13, 95, 111)',
  )

  for (const theme of ['light', 'dark']) {
    if (theme === 'dark') {
      await page.getByRole('button', { name: 'Koyu temaya geç' }).click()
      await expect(page.locator('html')).toHaveClass('dark')
      await expect(page.getByRole('link', { name: 'Bağlantı Ekranı' })).toHaveCSS(
        'background-color',
        'rgb(157, 223, 227)',
      )
      await expect(page.getByRole('link', { name: 'Bağlantı Ekranı' })).toHaveCSS(
        'color',
        'rgb(11, 53, 64)',
      )
    }
    const pairs = await page.evaluate(() => {
      const heading = getComputedStyle(document.querySelector('h1')!)
      const body = getComputedStyle(document.body)
      const button = getComputedStyle(document.querySelector('a[data-variant="default"]')!)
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
