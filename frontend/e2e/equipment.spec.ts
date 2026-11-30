import { expect, test, type Page } from '@playwright/test'

const terminal = '/terminaller/term-ege'
const island = terminal + '/dolum-adalari/ege-ada-01'
const terminalList = terminal + '/ekipmanlar'
const islandList = island + '/ekipmanlar'
const filters = '?q=BATI&durum=planned-maintenance'

async function signIn(page: Page, displayName?: string) {
  await page.goto('/giris')
  if (displayName) {
    await page.getByLabel('Kullanıcı adı (Örnek)').fill(displayName)
    await page.getByLabel('Demo giriş kodu').fill('ornek-kod')
    await page.getByRole('button', { name: 'Demo Oturumu ile Giriş Yap' }).click()
  } else {
    await page.getByRole('button', { name: /Tek Tıkla Örnek Giriş/ }).click()
  }
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeVisible()
}

test('opens a terminal device with no known location and preserves terminal filters through history and back links', async ({ page, isMobile }) => {
  await signIn(page)
  await page.goto(terminal + filters)
  const main = page.getByRole('main')
  await main.getByRole('link', { name: /Ekipmanlar/ }).press('Enter')
  const list = main.getByRole('heading', { name: 'Ekipmanlar', level: 1 })
  await expect(list).toBeFocused()
  await expect(page).toHaveURL(terminalList + filters)
  await expect(page).toHaveTitle('Ekipmanlar · Ege Dağıtım Terminali (Örnek) | MEGA Maintenance System')
  await expect(main.getByRole('listitem')).toHaveCount(18)
  await page.keyboard.press('Tab')
  await expect(main.getByRole('link', { name: 'Terminal detayına dön' })).toBeFocused({ timeout: 1500 })
  await page.keyboard.press('Tab')
  await expect(main.getByRole('link', { name: /^Örnek Ekipman 023/ })).toBeFocused()
  await main.getByRole('link', { name: /^Örnek Ekipman 040/ }).press('Enter')

  const detail = main.getByRole('heading', { name: 'Örnek Ekipman 040', level: 1 })
  await expect(detail).toBeFocused()
  await expect(main.getByText('Kurulum konumu bilinmiyor', { exact: true })).toBeVisible()
  await page.goBack()
  await expect(list).toBeFocused()
  await page.goForward()
  await expect(detail).toBeFocused()
  await page.reload()
  await expect(detail).toBeVisible()
  await expect(page).toHaveTitle('Örnek Ekipman 040 · Ege Dağıtım Terminali (Örnek) | MEGA Maintenance System')
  await main.getByRole('link', { name: 'Ekipmanlara dön' }).click()
  await expect(page).toHaveURL(terminalList + filters)
  await main.getByRole('link', { name: 'Terminal detayına dön' }).click()
  await expect(page).toHaveURL(terminal + filters)
  if (isMobile) await main.getByRole('link', { name: 'Terminallere dön' }).tap()
  else await page.getByRole('navigation', { name: 'Konum yolu' }).getByRole('link', { name: 'Terminaller' }).click()
  await expect(page).toHaveURL('/terminaller' + filters)
  await expect(main.getByRole('searchbox', { name: 'Terminal ara' })).toHaveValue('BATI')
  await expect(main.getByRole('combobox', { name: 'Durum' })).toHaveValue('planned-maintenance')
})

test('lists only the selected island equipment and rejects a device from another location', async ({ page, isMobile }) => {
  await page.goto(islandList + '/eq-023')
  await expect(page).toHaveURL('/giris')
  await signIn(page)
  await page.goto(island + filters)
  const main = page.getByRole('main')
  await main.getByRole('link', { name: /Ekipmanlar/ }).press('Enter')
  await expect(page).toHaveURL(islandList + filters)
  await expect(main.getByRole('listitem')).toHaveCount(4)
  await expect(main.getByRole('link', { name: /^Örnek Ekipman 039/ })).toHaveCount(0)
  await expect(main.getByRole('link', { name: /^Örnek Ekipman 040/ })).toHaveCount(0)
  await main.getByRole('link', { name: /^Örnek Ekipman 023/ }).press('Enter')
  await expect(page).toHaveURL(islandList + '/eq-023' + filters)
  await expect(main.getByRole('heading', { name: 'Örnek Ekipman 023', level: 1 })).toBeFocused()
  await expect(main.getByText('Dolum Adası 1', { exact: true })).toBeVisible()

  const breadcrumb = page.getByRole('navigation', { name: 'Konum yolu' })
  if (isMobile) {
    await expect(breadcrumb).toHaveCount(0)
  } else {
    await expect(breadcrumb.getByRole('listitem')).toHaveText([
      'Çalışma Alanı', 'Terminaller', 'Ege Dağıtım Terminali (Örnek)', 'Dolum Adaları',
      'Dolum Adası 1', 'Ekipmanlar', 'Örnek Ekipman 023',
    ])
    await expect(breadcrumb.getByRole('link', { name: 'Dolum Adası 1' })).toHaveAttribute('href', island + filters)
  }
  await main.getByRole('link', { name: 'Ekipmanlara dön' }).click()
  await main.getByRole('link', { name: 'Dolum adası detayına dön' }).click()
  await expect(page).toHaveURL(island + filters)

  await page.goto(islandList + '/eq-027' + filters)
  await expect(main.getByRole('heading', { name: 'Ekipman bulunamadı', level: 1 })).toBeVisible()
  await main.getByRole('link', { name: 'Ekipmanlara dön' }).click()
  await expect(page).toHaveURL(islandList + filters)
})

test('contains the expanded equipment breadcrumb at 1024px in both themes', async ({ page, isMobile }) => {
  await page.setViewportSize(isMobile ? { width: 393, height: 850 } : { width: 1024, height: 800 })
  await page.emulateMedia({ colorScheme: 'light' })
  await signIn(page, 'W'.repeat(120))
  await page.goto('/terminaller/term-anadolu/dolum-adalari/anadolu-ada-01/ekipmanlar/eq-055')
  await expect(page.getByRole('heading', { name: 'Örnek Ekipman 055', level: 1 })).toBeVisible()
  await page.evaluate(() => document.fonts.ready)
  const fits = () => page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)
  expect(await fits()).toBe(true)
  if (!isMobile) {
    const header = await page.getByRole('banner').boundingBox()
    const breadcrumb = await page.getByRole('navigation', { name: 'Konum yolu' }).boundingBox()
    expect(header).not.toBeNull()
    expect(breadcrumb).not.toBeNull()
    expect(breadcrumb!.y).toBeGreaterThanOrEqual(header!.y)
    expect(breadcrumb!.y + breadcrumb!.height).toBeLessThanOrEqual(header!.y + header!.height)
  }
  await page.getByRole('button', { name: 'Koyu temaya geç' }).click()
  await expect(page.locator('html')).toHaveClass('dark')
  expect(await fits()).toBe(true)
})

test.describe('narrow equipment screens', () => {
  test.use({ isMobile: true, hasTouch: true })
  for (const width of [320, 393]) {
    test(`fits terminal and island equipment lists and details at ${width}px in both themes`, async ({ page }) => {
      await page.setViewportSize({ width, height: 760 })
      await page.emulateMedia({ colorScheme: 'light' })
      await signIn(page)
      const contentWidth = () => page.evaluate(() => document.documentElement.scrollWidth)
      for (const path of [terminalList, islandList]) {
        await page.goto(path)
        await expect(page.getByRole('heading', { name: 'Ekipmanlar', level: 1 })).toBeVisible()
        await page.evaluate(() => document.fonts.ready)
        expect(await contentWidth()).toBe(width)
        await page.getByRole('link', { name: /^Örnek Ekipman 023/ }).tap()
        await expect(page.getByRole('heading', { name: 'Örnek Ekipman 023', level: 1 })).toBeVisible()
        expect(await contentWidth()).toBe(width)
        await page.getByRole('link', { name: 'Ekipmanlara dön' }).tap()
        await expect(page).toHaveURL(path)
      }
      await page.getByRole('button', { name: 'Koyu temaya geç' }).tap()
      await expect(page.locator('html')).toHaveClass('dark')
      await page.goto(terminalList)
      expect(await contentWidth()).toBe(width)
      await page.getByRole('link', { name: /^Örnek Ekipman 040/ }).tap()
      await expect(page.getByRole('heading', { name: 'Örnek Ekipman 040', level: 1 })).toBeVisible()
      expect(await contentWidth()).toBe(width)
      await page.goto(islandList)
      expect(await contentWidth()).toBe(width)
      await page.getByRole('link', { name: /^Örnek Ekipman 023/ }).tap()
      await expect(page.getByRole('heading', { name: 'Örnek Ekipman 023', level: 1 })).toBeVisible()
      expect(await contentWidth()).toBe(width)
    })
  }
})
