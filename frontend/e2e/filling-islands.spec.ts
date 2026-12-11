import type { Page, Route } from '@playwright/test'
import { expect, signIn, test } from './session-fixture'

const terminalA = { id: 'df77bea1-47c0-4991-8b89-b4d6b6b8da68', displayName: 'Pilot Terminal A' }
const terminalB = 'ea8b28b8-880e-4ce1-ab59-99e2ee7ec74f'
const islands = [
  { id: 'f4110000-0000-4000-8000-000000000a01', displayName: 'Pilot A Dolum Adası 1' },
  { id: 'f4110000-0000-4000-8000-000000000a02', displayName: 'Pilot A Dolum Adası 2' },
  { id: 'f4110000-0000-4000-8000-000000000a03', displayName: 'Pilot A Dolum Adası 3' },
] as const
const terminalPath = '/terminaller/' + terminalA.id
const islandListPath = terminalPath + '/dolum-adalari'
const islandDetailPath = islandListPath + '/' + islands[0].id
const apiPath = '/api/terminals/' + terminalA.id + '/filling-islands'

test.beforeEach(async ({ page }) => {
  await page.route('**/api/terminals', (route) => route.fulfill({ json: [terminalA] }))
  await page.route(/\/api\/terminals\/[^/]+\/filling-islands(?:\/[^/]+)?$/, (route) => {
    const { pathname } = new URL(route.request().url())
    if (pathname === apiPath) return route.fulfill({ json: { terminal: terminalA, islands } })
    const island = islands.find(({ id }) => pathname === apiPath + '/' + id)
    return island ? route.fulfill({ json: { terminal: terminalA, islands: [island] } }) : route.fulfill({ status: 404 })
  })
})

async function openDashboard(page: Page) {
  await page.goto('/giris')
  await signIn(page)
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeVisible()
}

test('follows the real island route and preserves keyboard focus, history and filters', async ({ page, isMobile }) => {
  await openDashboard(page)
  const filters = '?q=Pilot&durum=unknown'
  await page.goto('/terminaller' + filters)
  await page.getByRole('link', { name: 'Pilot Terminal A', exact: true }).press('Enter')
  await expect(page).toHaveURL(terminalPath + filters)
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'Pilot Terminal A', level: 1 })).toBeFocused()
  await main.getByRole('link', { name: 'Dolum Adaları', exact: true }).press('Enter')
  await expect(page).toHaveURL(islandListPath + filters)
  const listHeading = main.getByRole('heading', { name: 'Dolum Adaları', level: 1 })
  await expect(listHeading).toBeFocused()
  await expect(page).toHaveTitle('Dolum Adaları · Pilot Terminal A | MEGA Maintenance System')

  await page.keyboard.press('Tab')
  const search = main.getByRole('searchbox', { name: 'Dolum adası ara' })
  await expect(search).toBeFocused()
  await search.fill('1')
  const filtered = filters + '&ada=1'
  await expect(page).toHaveURL(islandListPath + filtered)
  await expect(main.getByRole('status')).toHaveText('1 dolum adası')
  await page.keyboard.press('Tab')
  await expect(main.getByRole('button', { name: 'Filtreyi temizle' })).toBeFocused()
  await page.keyboard.press('Tab')
  const firstIsland = main.getByRole('link', { name: islands[0].displayName, exact: true })
  await expect(firstIsland).toBeFocused()
  await page.keyboard.press('Enter')
  const detailHeading = main.getByRole('heading', { name: islands[0].displayName, level: 1 })
  await expect(detailHeading).toBeFocused()
  await expect(page).toHaveURL(islandDetailPath + filtered)
  await expect(page).toHaveTitle('Pilot A Dolum Adası 1 · Pilot Terminal A | MEGA Maintenance System')
  await page.goBack()
  await expect(listHeading).toBeFocused()
  await expect(search).toHaveValue('1')
  await page.goForward()
  await expect(detailHeading).toBeFocused()
  await page.reload()
  await expect(detailHeading).toBeVisible()

  const breadcrumb = page.getByRole('navigation', { name: 'Konum yolu' })
  if (isMobile) {
    await expect(breadcrumb).toHaveCount(0)
    await main.getByRole('link', { name: 'Dolum adalarına dön' }).tap()
  } else {
    await expect(breadcrumb.getByRole('listitem')).toHaveText([
      'Çalışma Alanı', 'Terminaller', 'Pilot Terminal A', 'Dolum Adaları', islands[0].displayName,
    ])
    await expect(breadcrumb.getByRole('link', { name: 'Pilot Terminal A' })).toHaveAttribute('href', terminalPath + filters)
    await breadcrumb.getByRole('link', { name: 'Dolum Adaları', exact: true }).press('Enter')
  }
  await expect(page).toHaveURL(islandListPath + filtered)
  await expect(search).toHaveValue('1')
  await main.getByRole('link', { name: 'Terminal detayına dön' }).click()
  await expect(page).toHaveURL(terminalPath + filters)
  await main.getByRole('link', { name: 'Terminallere dön' }).click()
  await expect(page).toHaveURL('/terminaller' + filters)
  await expect(main.getByRole('searchbox', { name: 'Terminal ara' })).toHaveValue('Pilot')
  await expect(main.getByRole('combobox', { name: 'Durum' })).toHaveValue('unknown')
})

test('guards direct island URLs and uses the same missing state for wrong parent and unknown island', async ({ page }) => {
  await page.goto(islandDetailPath)
  await expect(page).toHaveURL('/giris')
  await openDashboard(page)
  await page.goto(islandListPath)
  const records = page.getByRole('list', { name: 'Dolum adası kayıtları' }).getByRole('listitem')
  await expect(records).toHaveCount(3)
  await page.reload()
  await expect(records).toHaveCount(3)
  await page.goto(islandDetailPath)
  await expect(page.getByRole('heading', { name: islands[0].displayName, level: 1 })).toBeVisible()
  for (const path of ['/terminaller/' + terminalB + '/dolum-adalari/' + islands[0].id,
    islandListPath + '/f4110000-0000-4000-8000-000000000fff']) {
    await page.goto(path)
    await expect(page.getByRole('heading', { name: 'Dolum adası bulunamadı', level: 1 })).toBeVisible()
    await expect(page.getByText(islands[0].displayName, { exact: true })).toHaveCount(0)
  }
})

test('shows the island API error and retries without sample records', async ({ page }) => {
  await openDashboard(page)
  const failed = (route: Route) => route.fulfill({ status: 503 })
  await page.route('**' + apiPath, failed)
  await page.goto(islandListPath)
  await expect(page.getByRole('alert')).toHaveText('Dolum adaları yüklenemedi.')
  await expect(page.getByRole('list', { name: 'Dolum adası kayıtları' })).toHaveCount(0)
  await page.unroute('**' + apiPath, failed)
  await page.getByRole('button', { name: 'Yeniden dene' }).click()
  await expect(page.getByRole('list', { name: 'Dolum adası kayıtları' }).getByRole('listitem')).toHaveCount(3)
})

test('fits real island navigation in both themes at the desktop breakpoint', async ({ page, isMobile }) => {
  await page.setViewportSize(isMobile ? { width: 393, height: 850 } : { width: 1024, height: 800 })
  await page.emulateMedia({ colorScheme: 'light' })
  await openDashboard(page)
  await page.goto(islandDetailPath)
  await expect(page.getByRole('heading', { name: islands[0].displayName, level: 1 })).toBeVisible()
  await page.evaluate(() => document.fonts.ready)
  const fitsViewport = () => page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)
  expect(await fitsViewport()).toBe(true)
  await page.getByRole('button', { name: 'Koyu temaya geç' }).click()
  await expect(page.locator('html')).toHaveClass('dark')
  expect(await fitsViewport()).toBe(true)
})

test.describe('narrow touch island screens', () => {
  test.use({ isMobile: true, hasTouch: true })

  for (const width of [320, 393]) {
    test('fits the island list and detail in both themes at ' + width + 'px', async ({ page }) => {
      await page.setViewportSize({ width, height: 760 })
      await page.emulateMedia({ colorScheme: 'light' })
      await openDashboard(page)
      await page.goto(islandListPath)
      const firstIsland = page.getByRole('link', { name: islands[0].displayName, exact: true })
      await expect(firstIsland).toBeVisible()
      await page.evaluate(() => document.fonts.ready)
      const contentWidth = () => page.evaluate(() => document.documentElement.scrollWidth)
      expect(await contentWidth()).toBe(width)
      await firstIsland.tap()
      await expect(page.getByRole('heading', { name: islands[0].displayName, level: 1 })).toBeVisible()
      expect(await contentWidth()).toBe(width)
      await page.getByRole('button', { name: 'Koyu temaya geç' }).tap()
      await expect(page.locator('html')).toHaveClass('dark')
      expect(await contentWidth()).toBe(width)
      await page.getByRole('link', { name: 'Dolum adalarına dön' }).tap()
      await expect(firstIsland).toBeVisible()
      expect(await contentWidth()).toBe(width)
    })
  }
})
