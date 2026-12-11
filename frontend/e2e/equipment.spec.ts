import type { Page } from '@playwright/test'
import { expect, signIn, test } from './session-fixture'

const terminalRecord = { id: 'df77bea1-47c0-4991-8b89-b4d6b6b8da68', displayName: 'Pilot Terminal A' }
const terminalB = 'ea8b28b8-880e-4ce1-ab59-99e2ee7ec74f'
const islandRecord = { id: 'f4110000-0000-4000-8000-000000000a01', displayName: 'Pilot A Dolum Adası 1' }
const pump = {
  id: 'e5110000-0000-4000-8000-000000000001', displayName: 'Pilot Pompa', manufacturer: 'Örnek Üretici',
  model: 'P-01', serialNumber: 'TEST-01', location: { ...islandRecord, isFillingIsland: true },
}
const meter = {
  id: 'e5110000-0000-4000-8000-000000000002', displayName: 'Pilot Sayaç', manufacturer: null,
  model: null, serialNumber: null,
  location: { id: 'e5110000-0000-4000-8000-0000000000a1', displayName: 'Bakım Alanı', isFillingIsland: false },
}
const terminal = '/terminaller/' + terminalRecord.id
const island = terminal + '/dolum-adalari/' + islandRecord.id
const terminalList = terminal + '/ekipmanlar'
const islandList = island + '/ekipmanlar'
const parentFilters = '?q=BATI&durum=planned-maintenance'
const equipmentRoute = /\/api\/terminals\/[^/]+(?:\/filling-islands\/[^/]+)?\/equipment(?:\/[^/]+)?$/

test.beforeEach(async ({ page }) => {
  const terminalApi = '/api/terminals/' + terminalRecord.id
  const islandApi = terminalApi + '/filling-islands/' + islandRecord.id
  await page.route('**/api/terminals', (route) => route.fulfill({ json: [terminalRecord] }))
  await page.route('**' + islandApi, (route) =>
    route.fulfill({ json: { terminal: terminalRecord, islands: [islandRecord] } }))
  await page.route(equipmentRoute, async (route) => {
    const path = new URL(route.request().url()).pathname
    const isIsland = path.startsWith(islandApi + '/equipment')
    const list = (isIsland ? islandApi : terminalApi) + '/equipment'
    const visible = isIsland ? [pump] : [pump, meter]
    const records = path === list ? visible : visible.filter(({ id }) => path === list + '/' + id)
    if (!records.length) {
      await route.fulfill({ status: 404 })
      return
    }
    await route.fulfill({ json: { terminal: terminalRecord, island: isIsland ? islandRecord : null, equipment: records } })
  })
})

async function openDashboard(page: Page, displayName?: string) {
  await page.goto('/giris')
  await signIn(page, displayName)
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeVisible()
}

test('keeps keyboard focus, equipment filters, history, and the terminal return path', async ({ page }) => {
  await openDashboard(page)
  await page.goto(terminal + parentFilters)
  const main = page.getByRole('main')
  await main.getByRole('link', { name: 'Ekipmanlar' }).press('Enter')
  const heading = main.getByRole('heading', { name: 'Ekipmanlar', level: 1 })
  await expect(heading).toBeFocused()
  await expect(page).toHaveURL(terminalList + parentFilters)
  await expect(page).toHaveTitle('Ekipmanlar · Pilot Terminal A | MEGA Maintenance System')
  await expect(main.getByRole('listitem')).toHaveCount(2)
  await page.keyboard.press('Tab')
  const query = main.getByRole('searchbox', { name: 'Ekipman ara' })
  await expect(query).toBeFocused()
  await query.fill('TEST-01')
  await main.getByRole('combobox', { name: 'Kurulum konumu' }).selectOption('island')
  const filters = parentFilters + '&ekipman=TEST-01&konum=island'
  await expect(page).toHaveURL(terminalList + filters)
  await expect(main.getByRole('listitem')).toHaveCount(1)
  await main.getByRole('link', { name: pump.displayName }).press('Enter')
  await expect(page).toHaveURL(terminalList + '/' + pump.id + filters)
  const detail = main.getByRole('heading', { name: pump.displayName, level: 1 })
  await expect(detail).toBeFocused()
  await expect(main.getByText(pump.serialNumber, { exact: true })).toBeVisible()
  await page.goBack()
  await expect(heading).toBeFocused()
  await expect(query).toHaveValue('TEST-01')
  await page.goForward()
  await expect(detail).toBeFocused()
  await page.reload()
  await expect(detail).toBeVisible()
  await main.getByRole('link', { name: 'Ekipmanlara dön' }).click()
  await expect(page).toHaveURL(terminalList + filters)
  await main.getByRole('link', { name: 'Terminal detayına dön' }).click()
  await expect(page).toHaveURL(terminal + parentFilters)
  await main.getByRole('link', { name: 'Terminallere dön' }).click()
  await expect(main.getByRole('searchbox', { name: 'Terminal ara' })).toHaveValue('BATI')
  await expect(main.getByRole('combobox', { name: 'Durum' })).toHaveValue('planned-maintenance')
})

test('guards direct navigation, restricts the island list, and rejects equipment from another location', async ({ page, isMobile }) => {
  await page.goto(islandList + '/' + pump.id)
  await expect(page).toHaveURL('/giris')
  await openDashboard(page)
  await page.goto(island + parentFilters)
  const main = page.getByRole('main')
  await main.getByRole('link', { name: 'Ekipmanlar' }).press('Enter')
  await expect(page).toHaveURL(islandList + parentFilters)
  await expect(main.getByRole('listitem')).toHaveCount(1)
  await expect(main.getByRole('link', { name: meter.displayName })).toHaveCount(0)
  await main.getByRole('link', { name: pump.displayName }).press('Enter')
  await expect(main.getByRole('heading', { name: pump.displayName, level: 1 })).toBeFocused()
  await expect(main.getByText(islandRecord.displayName, { exact: true })).toBeVisible()

  const breadcrumb = page.getByRole('navigation', { name: 'Konum yolu' })
  if (isMobile) {
    await expect(breadcrumb).toHaveCount(0)
  } else {
    await expect(breadcrumb.getByRole('listitem')).toHaveText([
      'Çalışma Alanı', 'Terminaller', terminalRecord.displayName, 'Dolum Adaları',
      islandRecord.displayName, 'Ekipmanlar', pump.displayName,
    ])
    await expect(breadcrumb.getByRole('link', { name: islandRecord.displayName })).toHaveAttribute('href', island + parentFilters)
  }
  await main.getByRole('link', { name: 'Ekipmanlara dön' }).click()
  await main.getByRole('link', { name: 'Dolum adası detayına dön' }).click()
  await expect(page).toHaveURL(island + parentFilters)

  for (const path of [islandList + '/' + meter.id, '/terminaller/' + terminalB + '/ekipmanlar']) {
    await page.goto(path + parentFilters)
    await expect(main.getByRole('heading', { name: 'Ekipman bulunamadı', level: 1 })).toBeVisible()
    await expect(main.getByRole('list', { name: 'Ekipman kayıtları' })).toHaveCount(0)
  }
})

test('contains the equipment breadcrumb at 1024px in both themes', async ({ page, isMobile }) => {
  await page.setViewportSize(isMobile ? { width: 393, height: 850 } : { width: 1024, height: 800 })
  await page.emulateMedia({ colorScheme: 'light' })
  await openDashboard(page, 'W'.repeat(120))
  await page.goto(islandList + '/' + pump.id)
  await expect(page.getByRole('heading', { name: pump.displayName, level: 1 })).toBeVisible()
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
      await openDashboard(page)
      const contentWidth = () => page.evaluate(() => document.documentElement.scrollWidth)
      for (const dark of [false, true]) {
        if (dark) {
          await page.getByRole('button', { name: 'Koyu temaya geç' }).tap()
          await expect(page.locator('html')).toHaveClass('dark')
        }
        for (const path of [terminalList, islandList]) {
          await page.goto(path)
          await expect(page.getByRole('heading', { name: 'Ekipmanlar', level: 1 })).toBeVisible()
          await page.evaluate(() => document.fonts.ready)
          expect(await contentWidth()).toBe(width)
          const asset = path === terminalList && dark ? meter : pump
          await page.getByRole('link', { name: asset.displayName }).tap()
          await expect(page.getByRole('heading', { name: asset.displayName, level: 1 })).toBeVisible()
          if (asset === meter) await expect(page.getByText('Bilgi yok', { exact: true })).toHaveCount(3)
          expect(await contentWidth()).toBe(width)
          await page.getByRole('link', { name: 'Ekipmanlara dön' }).tap()
          await expect(page).toHaveURL(path)
        }
      }
    })
  }
})

